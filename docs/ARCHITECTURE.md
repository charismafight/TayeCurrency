# 架构说明（ARCHITECTURE）

本文描述 TayeCurrency 当前代码的实际结构、数据模型与业务规则。产品愿景见根目录 `README.md`，但其中多处已过时；与本文冲突时以代码和本文为准。

## 1. 系统概览

Taye's Craft 是一个 Minecraft 风格的儿童行为激励系统：家长/孩子在 MAUI App 中记录表现（奖励、花费、惩罚），后端把记录折算成“星星”余额，并提供等级、每日任务、成就与 Web Dashboard 展示。

```
┌────────────────────┐        HTTPS/HTTP (JSON, multipart)       ┌──────────────────────────┐
│ Taye.MAUI          │ ───────────────────────────────────────▶ │ Taye.WebAPI              │
│ Android / Windows  │ ◀─────────────────────────────────────── │ ASP.NET Core 9           │
│ Refit + MVVM       │                                          │ Controllers / Services   │
└────────────────────┘                                          │ EF Core 9                │
                                                                └───────────┬──────────────┘
┌────────────────────┐        /api/* (JSON)                       │           │
│ taye-web (Vue 3)   │ ───────────────────────────────────────────┘           │ Npgsql
│ Naive UI + ECharts │ ◀──────────────────────────────────────────           ▼
└────────────────────┘   静态文件由 WebAPI 托管 wwwroot/index.html    ┌──────────────────┐
                                                                     │ PostgreSQL       │
                                                                     │ (EF Migrations)  │
                                                                     └──────────────────┘
```

- 没有独立网关、消息队列、缓存、认证服务或后台任务。所有业务在同步 HTTP 请求内完成。
- Web 前端通过 `UseStaticFiles()` + `MapFallbackToFile("index.html")` 由 WebAPI 托管（部署时前端构建产物复制到 `/var/www/taye/wwwroot/`）。
- 图片保存在 WebAPI 本机 `wwwroot/star-images/`，没有对象存储。

## 2. 仓库模块

| 模块 | 目标框架/技术 | 说明 |
| --- | --- | --- |
| `Taye.Shared` | `net9.0` | 无外部依赖（除 `Microsoft.AspNetCore.Http` 的 `IFormFile` 引用）。包含实体、DTO、`Constants`、`BusinessTime`。WebAPI 与 MAUI 共同引用。 |
| `Taye.WebAPI` | `net9.0`，ASP.NET Core 9 | REST API、EF Core 9 + Npgsql、Scalar 2.13.13、StyleCop 分析器（大量 warning 属基线）。 |
| `Taye.WebAPI.Tests` | `net9.0`，xUnit 2.9、SQLite in-memory | 后端回归测试；使用 `FrameworkReference Microsoft.AspNetCore.App` 直接实例化控制器/服务。 |
| `Taye.MAUI` | `net9.0-android`；Windows 上还含 `net9.0-windows10.0.19041.0` | .NET MAUI 9 App，Refit 调用 API，CommunityToolkit.Mvvm，UraniumUI。 |
| `taye-web` | Vue 3.5、Vite 8、TypeScript 6、Naive UI、Pinia、Vue Router 5、Axios、ECharts、GSAP | 玩家 Dashboard。 |

解决方案文件 `TayeCurrency.sln` 包含 .NET 项目；`taye-web` 独立由 npm 管理。

## 3. 后端启动与依赖注入

入口：`Taye.WebAPI/Program.cs`。

1. 注册 Controller，JSON 序列化设置为 camelCase、缩进输出、字典 key 保持 camelCase。
2. 注册 `AppDbContext`：`UseNpgsql(configuration.GetConnectionString("DefaultConnection"))`；Development 启用敏感数据日志。
3. 注册业务服务：`TaskService`、`AchievementService`、`LevelConfigService`、`ReasonTemplateService`、`FileUploadService` 及其接口。
4. Development 环境额外：`MapOpenApi()`（`/openapi/v1.json`），启动末尾通过 DI 获取 `AppDbContext` 并调用 `Database.Migrate()` 自动应用迁移。
5. 中间件管线：`UseHttpsRedirection` → `UseStaticFiles` → `MapScalarApiReference`（`/scalar/v1`）→ `UseCors`（AllowAnyOrigin/Header/Method）→ `UseAuthorization`（未配置认证/策略）→ `MapControllers` → `MapFallbackToFile("index.html")`。

数据库初始化注意：已移除全部 `EnsureCreated()` 调用；模型演进一律通过 EF Core 迁移。Development 启动会自动 `Migrate()`，生产部署仍由人工执行迁移/脚本。详见 `docs/DEVELOPMENT.md`。

## 4. 数据模型（`Taye.Shared/Entities` + `Taye.WebAPI/Data/AppDbContext.cs`）

所有日期使用 `DateTimeOffset`，数据库统一存 UTC；业务“日/周/月”（UTC+8）边界由 `Taye.Shared/BusinessTime` 计算。多用户字段通过 `Constants.NormalizeUserId` 归一化（空白/缺省 → `"Taye"`）。

### 4.1 实体

| 实体 | 用途 | 关键字段/约束 |
| --- | --- | --- |
| `StarRecord` | 星星流水（核心表） | `Id`、`Date`、`StarCount`、`Reason`（≤100）、`Type`（≤10）、`Notes`（≤500）、`ImagePath`、`ImageFileName`、`UserId`（≤50）、`CreatedAt`、`UpdatedAt`、`IsDeleted`。全局查询过滤器 `!IsDeleted`。索引：`Date`、`Type`、`UserId`、`(Date, UserId)`。 |
| `ReasonTemplate` | 预设原因及默认星数 | `Type`（`Reward`/`Spend`/`Punish`）、`Reason`、`StarCount`、`Icon`、`SortOrder`、`IsActive`。种子数据 ID 为负数。 |
| `LevelConfig` | 等级配置 | `LevelNumber`、`LevelName`、`LevelIcon`、`RequiredStars`、`IsActive`。种子 1–12 级。 |
| `TaskCompletion` | 每日任务完成标记 | `TaskId`、`PeriodType`、`PeriodKey`、`UserId`、`IsCompleted`、`BonusEarned`、`CompletedAt`。唯一索引 `(TaskId, PeriodKey, UserId)`（按用户隔离）。 |
| `AchievementDefinition` | 成就定义及里程碑 | `AchievementId`（唯一）、`Name`、`Icon`、`Category`、`MatchReason`、`Milestones`（JSON）、`IsHidden`、`TriggerConfig`（JSON，实际未用于判断）、`IsActive`、`SortOrder`。 |
| `PlayerAchievement` | 玩家成就进度 | `AchievementId`+`UserId` 唯一；`CurrentCount`、`UnlockedMilestoneIndex`、`IsUnlocked`、`UnlockedAt`、`UpdatedAt`。 |
| `PlayerConfig` | 预留的玩家配置 | **未加入 `AppDbContext`，当前代码未使用。** |

### 4.2 种子数据（`AppDbContext.OnModelCreating` → `HasData`）

- 原因模板（负 ID 避免与自增冲突）：
  - Reward：`-1` 到 `-14`；
  - Spend：`-100` 到 `-103`；
  - Punish：`-201` 到 `-206`。
- 等级配置：12 级，`RequiredStars` 依次为 `0, 50, 120, 210, 320, 450, 600, 780, 990, 1230, 1500, 1800`。
- 成就定义：11 个可见（`perfect_score`、`dictation`、`recite`、`homework`、`praise`、`khan`、`write`、`bedtime`、`clean_plate`、`tidy_table`、`homework_pro`）+ 4 个隐藏（`early_bird`、`bookworm`、`self_discipline`、`all_around`）。

具体名称、图标和里程碑值以 `AppDbContext.cs` 为准。

### 4.3 迁移

`Taye.WebAPI/Migrations/`：`InitialCreate`、`taskcompletion`、`AddAchievementSystem`、`FixMultiUserTaskCompletionIndex`。模型变更后必须新增迁移。

- `FixMultiUserTaskCompletionIndex` 将 `TaskCompletion` 唯一索引升级为 `(TaskId, PeriodKey, UserId)`，把历史 `NULL/空白` 的 `UserId` 回填为 `"Taye"`；同时把此前快照中为 `timestamp without time zone`/`DateTime` 的时间列同步为当前实体模型的 `timestamptz`/`DateTimeOffset`，并同步部分 ReasonTemplate 种子文案。生产应用前需审核脚本并备份。
- 测试环境（SQLite）在 `OnModelCreating` 中仅当 `Database.ProviderName` 含 `Sqlite` 时，将所有 `DateTimeOffset` 属性转换为 UTC ticks（`long`），以便范围查询/排序/聚合可翻译；生产 PostgreSQL 保持原生 `timestamptz`。

## 5. 核心业务规则

### 5.1 星星流水

- 记录类型：`Gain`（获得，正数）、`Spend`（消费，负数）、`Punish`（惩罚，负数）；请求校验只允许这三个值。内部奖励记录有时写 `Type="Reward"`（直接入库的成就/任务奖励），与模板类型 `Reward` 含义不同。
- 原因模板的 `Type` 是 `Reward | Spend | Punish`（注意 `Reward` 对应记录侧的 `Gain`）。
- 统计口径：
  - 余额 `CurrentBalance = TotalGain - TotalSpend`；`TotalGain`/`TotalSpend` 的符号处理以 `StarRecordsController.GetStatistics` 为准。
  - `GameMinutes = CurrentBalance * 5`。
  - 今日/本周（周一起）/本月按 **UTC+8 业务日边界**换算为 UTC 区间查询；`recentDays` 返回最近 7 个业务日的 `Gain/Spend/Net`（日期带 +08:00 偏移）。
  - 所有统计均按归一化 `userId` 过滤（缺省 `Taye`）。
- 创建/更新记录：`Date` 缺省取当前 UTC，显式传入则 `ToUniversalTime()` 归一化为 UTC 后保存；`UserId` 归一化后保存。
- `StarRecordDto` 提供计算属性 `LocalDate`、`DisplayDate`（固定 UTC+8）、`DisplayStar`、`DisplayType`、`ImageUrl`；`ImageUrl` 返回静态文件路径 `/{ImagePath}`（例如 `/star-images/xxx.jpg`）。

### 5.2 每日任务（`Services/TaskService.cs`）

- 5 个任务硬编码在服务内：

| TaskId | 名称 | 目标 | 匹配关键词/规则 |
| --- | --- | --- | --- |
| `bedtime` | 睡前准备 | 1 | `晚上21:30前收好书包，洗漱完毕，换好睡衣，上自己的床` |
| `clean_plate` | 吃饭光盘 | 2 | `吃饭光盘` |
| `homework` | 完成作业 | 1 | `主动完成常规作业` |
| `tidy_table` | 清理桌面 | 1 | `吃完饭清理桌面并收碗` |
| `brush_teeth` | 洗脸刷牙 | 2 | `ReasonMatches` 为空；基础次数 `DefaultCount=2`，按 `PunishMatches`（`忘记洗脸`、`忘记刷牙`）扣减 |

- `GetTodayTasksAsync(userId)`：按当前用户、当天（UTC+8 业务日）统计匹配记录，读取 `TaskCompletion`；**纯只读，不发放奖励**。
- `RefreshTodayTasksAsync(userId)`：按今天重新计算并发放每日全勤奖励，在创建/更新/软删/硬删星星记录后由 `StarRecordsController` 调用；仅当全部完成且当天该用户未领取时插入一条 `BonusStars=1` 的 `StarRecord`（`Type="Reward"`，原因 `🎉 完成全部每日任务`）并写入/更新 `TaskCompletion(TaskId="daily_all", BonusEarned=true)`（唯一索引含 `UserId`，重复调用幂等）。
- 所有任务统计与完成记录均按 `Constants.NormalizeUserId(userId)` 过滤，`userId` 缺省与 `"Taye"` 等价。
- 任务刷新只针对“今天”；补录/修改历史日期的记录不会补发历史每日任务奖励。

### 5.3 成就（`Services/AchievementService.cs`）

- `GetPlayerAchievements(userId)`：返回 `IsActive && !IsHidden` 的成就，并合并玩家进度，计算 `CurrentCount`、`UnlockedMilestoneIndex`、`IsUnlocked`、下一里程碑；用户缺省归一化为 `"Taye"`。
- `RecalculateAchievementsAsync(userId)`：创建、更新、软删除、硬删除星星记录后统一调用（全量、幂等）：
  - 读取该用户所有未删除的 `StarCount > 0` 记录，按 `Reason.Contains(MatchReason)` 统计 `CurrentCount`（记录被修改/删除后计数会回落到 0 等新值）。
  - 只对已存在或计数 > 0 的可见成就创建/更新 `PlayerAchievement`；`CurrentCount` 同步下降，但 `LastMilestoneIndex` 单调不回退。
  - 从未解锁的下一个里程碑开始，只要计数达到阈值就继续推进（可一次跨多个里程碑）；每次解锁插入奖励 `StarRecord`（`Type="Reward"`，原因 `🎉 解锁成就: {name} - {title}`），不会重复发奖。
  - 可见成就保存后评估隐藏成就；`CheckAndUnlockAchievementsAsync`/`CheckHiddenAchievementsAsync` 为兼容旧调用，均委托到全量重算。
- 隐藏成就规则硬编码在 `AchievementService.RecalculateHiddenAchievementsAsync`，不读取 `TriggerConfig`：
  - `early_bird`：最近 3 个 UTC+8 业务日（含今天）**连续**每天都有含 `21:30前` 的正数记录；
  - `bookworm`：含 `雇佣爸爸读书` 的未删除记录 ≥ 5；
  - `self_discipline`：本业务周（周一至周日）该用户 `TaskId="daily_all"`、`PeriodType="Daily"`、`IsCompleted=true` 的 `TaskCompletion` ≥ 5，未来周次不计入；
  - `all_around`：该用户其他已解锁（`LastMilestoneIndex >= 0`）的 `PlayerAchievements` ≥ 3。
- 隐藏成就不出现在查询接口中，解锁时写入奖励 `StarRecord`（`Type="Reward"`，原因 `🎉 解锁隐藏成就: {name}`）且无专门 API 通知。
- 历史数据迁移后未自动重算成就；只有后续写记录触发对应用户的重算。

### 5.4 等级（`Services/LevelConfigService.cs`）

- 取 `IsActive` 的等级按 `RequiredStars` 升序。
- `CalculateLevelAsync(totalStars)` 找到当前等级、下一等级和 `ExpPercent`；累计星星口径为历史正数记录之和（Dashboard 中 `TotalStars`）。
- 满级时返回下一等级 `🏆 满级`、进度 `100%`；无配置时有兜底等级表。

### 5.5 Dashboard 聚合（`DashboardController`）

| 接口 | 计算要点 |
| --- | --- |
| `GET /api/Dashboard/profile?userId` | 玩家名为归一化后的 `userId`（缺省 `Taye`）；余额=全部未删除记录汇总；`YesterdayBalance`=今日 UTC+8 00:00 前记录汇总；本周获得/消费/惩罚按周一（UTC+8）至下周一区间统计，`WeeklySpent` 仅统计 `Type="Spend"`、`WeeklyPunished` 仅统计 `Type="Punish"`（不重复扣除）；`Rank`/`NextRank`/`ExpPercent`/`LevelNumber` 来自 `LevelConfigService`。 |
| `GET /api/Dashboard/crafting?userId` | 读取 Spend 模板，按中文关键词猜图标；`cost=abs(StarCount)`；`available` 对比该用户余额；`status` 为 `craftable` 或 `insufficient`。只读展示，不产生兑换。 |
| `GET /api/Dashboard/activities?type&userId&page&pageSize` | 分页活动流，按归一化 `userId` 过滤；`type=reward` → `StarCount > 0`，`type=spend` → `Type == "Spend"`，`type=punish` → `Type == "Punish"`，未知值不过滤；分页上限 50。 |
| `GET /api/Dashboard/tasks?userId` | 调用 `TaskService.GetTodayTasksAsync(userId)`，只读，不产生奖励。 |

### 5.6 图片上传（`Services/FileUploadService.cs`）

- 允许扩展名：`.jpg/.jpeg/.png/.gif/.bmp`；最大 5MB；除扩展名外还读取文件头签名校验真实图片格式（JPEG/PNG/GIF/BMP）。
- 文件名：`yyyyMMddHHmmssfff_<guid><ext>`；保存到 `wwwroot/{subFolder}`（记录图片用 `star-images`），返回相对路径 `star-images/<file>`。
- 上传目录、保存/删除路径都做 `Path.GetFullPath` + 根目录包含校验，拒绝 `../` 等越界路径或绝对路径。
- PUT 替换图片时先保存新图，数据库保存成功后再删除旧图；软删除记录保留图片；硬删除记录时调用 `DeleteImage` 删除磁盘文件（同样限制在 wwwroot 内）。
- 文件通过 `UseStaticFiles()` 在 `/{relativePath}` 直接访问；`StarRecordDto.ImageUrl` 与该路径一致。

## 6. API 层

- Controllers：`StarRecordsController`、`DashboardController`、`AchievementController`、`LevelConfigsController`。
- 统一响应：`APIResponse<T> { success, message, data }`（camelCase）。异常通常转为 HTTP 500 + `success=false`；校验失败返回 400；查询不存在返回 404。
- 接口细节、DTO 字段和注意事项见 `docs/API.md`。

## 7. Web 前端（`taye-web`）

- 入口 `src/main.ts`，路由：`/` → `DashboardView.vue`，`/achievements` → `AchievementsView.vue`（空占位页）。
- `src/services/api.ts`：Axios 实例，`baseURL = import.meta.env.VITE_API_BASE_URL || 'https://localhost:5001'`（需带 `/api`）；响应拦截器返回 `response.data`；封装 `get<T>()` 再取 `.data`，形成当前可用的双重解包。
- `dashboardApi` 方法：`getProfile`、`getTasks`、`getActivities`、`getCraftingItems`、`getAchievements`。
- Dashboard 视图组成：`HeroProfile`、`DailyTasks`、`RecipeBook`、`ActivityTimeline`、`AchievementWall`。`DashboardView` 仅加载 profile + tasks；其余组件各自在 `onMounted` 发请求。
- 类型定义在 `src/types/dashboard.ts`；**与后端 DTO 没有自动同步**。
- 样式/交互：Naive UI、ECharts、GSAP；Minecraft 视觉风格。
- 已知问题/注意：头像 `/avatar/taye_1..9.jpg` 在仓库 `public/` 中不存在；`HeroProfile` 的 `currentLevel` 仍为硬编码计算而未使用后端新增的 `levelNumber`；活动流“惩罚”筛选后端已支持；活动图片以相对路径 `window.open(imagePath)` 打开，生产与 API 同源托管时正常，本地 Vite 独立端口需代理或拼 API 源；`AchievementsView` 未实现；`VITE_API_BASE_URL` 必须有 `/api` 后缀；仓库同时有 `package-lock.json` 与 `pnpm-lock.yaml`，CI 使用 npm。

## 8. MAUI 客户端（`Taye.MAUI`）

- 平台：`net9.0-android`；Windows 构建时额外 `net9.0-windows10.0.19041.0`。
- 启动：`MauiProgram` 注册页面、ViewModel、Refit 客户端（`IStarRecordApi`）及转换器；`App.xaml.cs` 用 `NavigationPage(new MainPage(...))`（`AppShell` 未使用），并硬编码 `ApiBaseUrl = "http://kind-knowledge.top:40000"`。
- 主要文件：
  - `Services/IStarRecordApi.cs`：Refit 接口（记录列表/分页/统计/模板/新增/更新/删除）。
  - `Services/ApiService.cs`：包装 Refit 并做响应解包。
  - `ViewModels/StarRecordViewModel.cs`：记录/筛选/新增/模板/图片选择；中文 `奖励/花费/惩罚` 映射为 `Gain/Spend/Punish`；创建时格式化日期 `yyyy-MM-dd`（服务端 POST 现已保存传入日期并归一化为 UTC，建议客户端改传带时区的 ISO 8601）；`SaveRecord` 强制要求已选择照片且 `StarCount` 限制在 `-1000..1000`；`SelectedRecordImage = ${App.ApiBaseUrl}/${ImagePath}`；`EditRecord`、`AddRecord` 当前为空实现。
  - `MainPage.xaml`：双栏平板布局。
  - `Converters/TypeColorConverter.cs`：`TypeColor`、`StarColor`、`InverseBool`、`IsNotNull`、`TypeIcon` 五个转换器；前四个在 `MauiProgram` 注册，`TypeIconConverter` 在 XAML 中声明。
- Android 权限：`INTERNET`、`CAMERA`、`READ/WRITE_EXTERNAL_STORAGE`（maxSdk 32）、`READ_MEDIA_IMAGES`；包名 `fun.taye`，ApplicationId `fun.taye.maui`。

## 9. 部署拓扑

GitHub Actions（push 到 `main`/`master`，或手动触发）：

- `deploy-api.yml`（路径 `Taye.WebAPI/**`、`Taye.Shared/**`）：ubuntu 上 .NET 9 restore/build/publish Release → `api-publish.tar.gz` → SCP 到服务器 `/tmp/taye-deploy/` → SSH 停止 `taye.service`、解压到 `/var/www/taye/`、重启服务。
- `deploy-web.yml`（路径 `taye-web/**`）：Node 20 `npm install` + `npm run build` → `dist.tar.gz` → SCP → SSH 解压并把 `dist` 复制到 `/var/www/taye/wwwroot/`，重启 `taye.service`。
- 所需 Secrets：`DEPLOY_HOST`、`DEPLOY_USER`、`SSH_PRIVATE_KEY`、`DEPLOY_PORT`。
- 服务器上的 systemd 服务名 `taye.service`；远程目录 `/var/www/taye/`。

## 10. 已实现 / 未实现（对照 README）

已实现：

- 星星流水 CRUD（表单提交、可选图片、软/硬删除）、统计、原因模板查询、等级配置 CRUD；按用户归一化隔离、业务时区统一、创建时保存传入日期、图片路径/上传校验。
- 每日任务（只读 GET、幂等全勤奖励、`brush_teeth` 默认次数与惩罚扣减）、可见/隐藏成就全量重算与里程碑奖励、等级计算。
- Web Dashboard 的档案卡、每日任务、合成台展示、活动时间线、成就墙组件（活动惩罚筛选生效）。
- MAUI 记录查看/筛选/新增（带强制照片）基础流程。
- API/Web 自动部署 workflow。
- `Taye.WebAPI.Tests` 回归测试（12 项）。

未实现或仅占位：

- 登录、鉴权、可信多用户隔离（`userId` 仅调用方自报，`PlayerConfig` 未接入）。
- 兑换/合成请求与审批流程（合成台只读）、愿望清单、生存挑战。
- 成就解锁动画、通知；隐藏成就展示。
- Web `/achievements` 页面内容、缺失头像资源；前端自动化测试。
- MAUI 编辑/删除 UI 流程。

## 11. 已知技术债与改动风险

1. 无鉴权且 CORS 全开放；`userId` 参数可自报，不能作为安全边界。
2. 时区展示仍有三层：存储 UTC、业务统计 UTC+8、浏览器/MAUI 本地格式化；跨时区访问或直接使用 UTC 日期字符串时需留意。
3. 每日任务刷新只针对“今天”，历史补录不补发任务奖励；成就重算只对触发写入的用户执行，迁移后需等待写入或手工重算。
4. 生产迁移需人工执行；最新迁移包含时间列类型/种子同步与空用户回填，应用前审核备份。Development 启动自动 `Migrate()`，旧 EnsureCreated 本地库需重建。
5. 文件上传已做扩展名+文件头+大小+路径校验，但仍无病毒扫描/鉴权访问控制。
6. 前后端 DTO 手工同步，容易出现字段漂移（例如后端新增 `levelNumber` 前端尚未使用）；`api.ts` 的双重解包和默认 baseURL 容易踩坑；本地 Vite 独立源下记录图片相对路径需代理。
7. 测试用 SQLite 的 `DateTimeOffset` UTC ticks 转换是 Provider 条件逻辑，改动 `OnModelCreating` 时不要影响生产 PostgreSQL 模型。
8. README 严重过时，改动前请以代码/本套文档为准，并在完成功能后更新文档。

## 12. 相关文档

- `AGENTS.md`：接手指南、快速命令、坑点清单。
- `docs/API.md`：接口与 DTO 参考。
- `docs/DEVELOPMENT.md`：环境、运行、迁移、构建、部署、排障。
