# AGENTS.md — TayeCurrency 接手指南

本文件是 agent 接手本仓库的第一入口。开始修改前请先读本文件，再按需阅读 `docs/` 下的详细文档。

> 项目界面、注释、种子数据主要为中文；请保持现有语言和风格。

## 1. 项目是什么

Taye's Craft 是一个 Minecraft 风格的儿童行为激励系统：把日常表现记录成“星星”（代码中历史文案也叫 emerald / 绿宝石，现已统一为 star / 星币），用星星余额、等级、每日任务和成就激励孩子。

实际代码由四部分组成：

| 目录 | 技术栈 | 职责 |
| --- | --- | --- |
| `Taye.Shared/` | .NET 9 类库 | 共享实体（`Entities/`）、DTO（`DTOs/`）、常量（`Constants.cs`）、业务时区工具（`BusinessTime.cs`） |
| `Taye.WebAPI/` | ASP.NET Core 9、EF Core 9、Npgsql/PostgreSQL、Scalar/OpenAPI | REST API、统计、任务/成就计算、图片上传、托管 Web 静态文件 |
| `Taye.WebAPI.Tests/` | xUnit + SQLite in-memory | 后端回归测试（多用户隔离、时区/日期、任务、成就、仪表盘筛选、上传校验） |
| `Taye.MAUI/` | .NET MAUI 9（Android + Windows）、Refit、CommunityToolkit.Mvvm、UraniumUI | 平板/手机端行为记录 App |
| `taye-web/` | Vue 3 + Vite 8 + TypeScript 6 + Naive UI + Pinia + Vue Router + Axios | Minecraft 风格 Web Dashboard |

其他文件：

- `Taye.WebAPI/test/test.http`：手工 API 冒烟测试样例（默认 `http://localhost:5257`）。
- `Tutorial/EntityFramework.md`：EF Core 操作入门笔记。
- `.github/workflows/deploy-api.yml`、`deploy-web.yml`：推送到 `main`/`master` 时自动部署到 Linux 服务器。
- `Taye.WebAPI/Migrations/`：EF Core 迁移（InitialCreate、taskcompletion、AddAchievementSystem、FixMultiUserTaskCompletionIndex）。

## 2. README 与现状的差异（重要）

`README.md` 是早期产品构想，不能作为实现依据：

- README 仍写 “Taye.Web (Planned) / Blazor / React”；实际 Web 已存在于 `taye-web/`，技术栈是 Vue 3 + Vite。
- README 仍大量使用 “emerald / 绿宝石”；代码中已改为 “star / 星星 / 星币”（实体 `StarRecord`，字段 `StarCount`）。
- README 的评分表不是当前默认配置；默认原因模板、等级、成就全部在 `Taye.WebAPI/Data/AppDbContext.cs` 的 `OnModelCreating` → `HasData` 中。
- README 提到的“生存挑战、兑换申请、愿望清单、成就解锁动画”等并未完整实现。以代码为准，详见 `docs/ARCHITECTURE.md` 的“已实现 / 未实现”清单。

## 3. 快速命令与验证基线

后端已有自动化回归测试（`Taye.WebAPI.Tests`，xUnit + SQLite in-memory），前端暂无自动化测试。

```powershell
# 后端编译（当前已验证：0 errors，约 500+ 条 StyleCop/分析器 warning 属既有基线）
dotnet build Taye.WebAPI/Taye.WebAPI.csproj

# 后端测试（当前基线：12/12 通过；SQLite 内存库，无需 PostgreSQL）
dotnet test Taye.WebAPI.Tests/Taye.WebAPI.Tests.csproj

# 完整解决方案构建会尝试编译 MAUI Android；缺少 Android SDK/aapt 时失败属环境问题
dotnet build TayeCurrency.sln

# 运行 API（需要可用 PostgreSQL 与连接串）
dotnet run --project Taye.WebAPI/Taye.WebAPI.csproj --launch-profile http
# http 地址：http://localhost:5257 （https profile：https://localhost:7180;http://localhost:5257）
# OpenAPI（仅 Development）：/openapi/v1.json，Scalar UI：/scalar/v1

# Web 前端（CI 使用 npm + package-lock；仓库同时存在 pnpm-lock.yaml，默认跟 CI 用 npm）
cd taye-web
npm install
npm run dev
npm run build        # 并行执行 type-check + vite build
npm run lint         # oxlint --fix + eslint --fix
npm run format       # prettier 写 src/

# MAUI（仅定义了 Android；在 Windows 上额外有 net9.0-windows10.0.19041.0）
dotnet build Taye.MAUI/Taye.MAUI.csproj -f net9.0-android
dotnet publish -f net9.0-android   # 亦可参考 Taye.MAUI/publish.bat

# 前端无自动化测试；用类型检查和构建验证
cd taye-web; npm run type-check; npm run build
```

环境事实（初始化文档时实测）：.NET SDK `9.0.124`、Node `v22.11.0`、npm `10.9.0`、全局 `dotnet-ef 10.0.5`。`taye-web/package.json` 的 `engines` 要求 `node ^22.18.0 || >=24.12.0`，但 CI 使用 Node 20，注意版本差异。

不要打印、复制或提交真实连接串/部署密钥；仓库中的 `appsettings.json`、`appsettings.Development.json` 含 `ConnectionStrings:DefaultConnection`，请用环境变量或 user secrets 覆盖。

完整环境、运行、迁移和部署步骤见 `docs/DEVELOPMENT.md`。

## 4. 核心业务与架构速记

- 一条记录 = 一条 `StarRecord`：`StarCount` 正数为获得、负数为花费/惩罚；`Type` 在记录 DTO 校验中只允许 `Gain | Spend | Punish`。
- 原因模板 `ReasonTemplate` 的 `Type` 使用另一套值：`Reward | Spend | Punish`（注意 `Reward` ≠ 记录的 `Gain`）。
- 业务日期统一使用 `Taye.Shared/BusinessTime`（UTC+8）：数据库存 UTC，任务/统计/仪表盘/成就的“日/周/月”边界都先换算到 UTC+8；`POST /api/StarRecords` 接受并保存请求中的 `Date`（归一化为 UTC）。
- 每日任务定义硬编码在 `Taye.WebAPI/Services/TaskService.cs`（5 个任务，按当前用户当天的记录统计；`brush_teeth` 默认完成 2 次并按惩罚关键词扣减）。`GET` 任务只读；写记录后通过 `RefreshTodayTasksAsync` 幂等发放一次全勤奖励。
- 成就定义在 `AppDbContext.HasData`，可见成就按 `Reason.Contains(MatchReason)` 统计；创建/更新/软删/硬删记录后统一调用 `AchievementService.RecalculateAchievementsAsync` 全量重算（幂等、不重复发奖），隐藏成就按 4 个硬编码规则在重算末尾评估。
- 所有接口/服务通过 `Constants.NormalizeUserId` 归一化用户：空白/省略 → `"Taye"`，记录、任务完成、成就进度都按 `UserId` 隔离。
- Web 请求链路：`taye-web/src/services/api.ts`（Axios，统一响应解包）→ `Taye.WebAPI/Controllers/*` → `Services/*` → `AppDbContext` → PostgreSQL。
- MAUI 请求链路：`ViewModels/StarRecordViewModel` → `Services/ApiService`（包装 Refit `IStarRecordApi`）→ WebAPI。
- API 统一用 `APIResponse<T> { success, message, data }`；JSON 使用 camelCase 且缩进输出。前端通过 `axios` 响应拦截器先取 `response.data`，随后 `get()` 又取一次 `.data`，这是当前运行正确的“双重解包”写法。
- 用户体系：`Constants.DefaultUserName = "Taye"`，没有登录/鉴权，`userId` 仍是调用方自报参数，不是安全边界。

## 5. 改动前必读的坑与现状（已修复项 + 仍需注意项）

以下记录当前真实行为；已修复的回归点有 `Taye.WebAPI.Tests` 覆盖，修改相关逻辑时请先跑测试。

1. **`userId` 归一化与隔离（已统一，但无鉴权）**
   - 所有接口/服务用 `Constants.NormalizeUserId`：空白或省略 → `"Taye"`。`StarRecord.UserId`、`TaskCompletion.UserId`、`PlayerAchievement.UserId`、任务统计、成就统计、仪表盘/统计/活动查询都按该归一化用户过滤。
   - `TaskCompletion` 唯一索引为 `(TaskId, PeriodKey, UserId)`；迁移 `FixMultiUserTaskCompletionIndex` 会把历史 `NULL/空白` 用户回填为 `"Taye"`。
   - 这仍不是认证/授权边界：客户端可自报任意 `userId`；`PlayerConfig` 未接入 `DbContext`。
2. **日期/时区（已统一到 UTC+8 业务日）**
   - `BusinessTime` 定义业务偏移 `UTC+8`：`GetDayRangeUtc`、`GetWeekStartUtc`（周一）、`GetMonthStartUtc`、`GetTodayLocal`、`GetPeriodKey`。数据库仍存 UTC `DateTimeOffset`。
   - `POST /api/StarRecords` 使用请求 `Date` 并归一化为 UTC（缺省用当前 UTC）；`PUT` 同样归一化。统计、任务、仪表盘、成就隐藏规则全部按业务日（UTC+8）计算，周起点统一为周一。
   - `StarRecordDto.LocalDate`/`DisplayDate` 仍使用 UTC+8；前端/MAUI 展示层会再做本地时区格式化，跨时区访问需留意。
3. **每日任务（已修复）**
   - `brush_teeth` 使用 `DefaultCount=2`，并按 `PunishMatches`（`忘记洗脸`、`忘记刷牙`）扣减；其他任务按当前用户当天匹配 `ReasonMatches` 的正数记录计数。
   - `GET /api/Dashboard/tasks` 只读，不写奖励；`RefreshTodayTasksAsync(userId)` 在创建/更新/删除记录后调用，若全部完成且当天该用户尚未领奖，才插入 `+1` 之星奖励和 `TaskCompletion(TaskId=daily_all, BonusEarned=true)`，同一用户同一天最多一次。
   - 任务刷新只针对“今天”（UTC+8）；补录历史记录不会重算历史每日任务奖励，但会重算成就。
4. **成就（已修复为全量重算）**
   - 创建/更新/软删除/硬删除记录后统一调用 `AchievementService.RecalculateAchievementsAsync(userId)`：按当前未删除正数记录重算可见成就 `CurrentCount`，只推进尚未解锁的里程碑并补发奖励（`LastMilestoneIndex` 单调不回退，避免重复发奖）；奖励流水 `Type="Reward"`。
   - 隐藏成就在同一次重算末尾评估（不读取 `TriggerConfig`，按 `achievementId` 硬编码分支）：
     - `early_bird`：最近 3 个业务日（含今天）每天都有含 `21:30前` 的正数记录（严格连续）；
     - `bookworm`：含 `雇佣爸爸读书` 的记录 ≥ 5；
     - `self_discipline`：本周一至周日该用户 `TaskId=daily_all` 且已完成的 `TaskCompletion` ≥ 5 天（未来周次不计入）；
     - `all_around`：已解锁的其他 `PlayerAchievement` ≥ 3。
   - 隐藏成就仍不在 `GET /api/Achievement` 返回；解锁时写入奖励记录。
5. **图片与静态文件（已修复路径与上传校验）**
   - 上传要求扩展名在 `.jpg/.jpeg/.png/.gif/.bmp` 内、大小 ≤ 5MB，并用文件头签名校验真实格式；保存目录做路径包含校验，防止 `../` 越界；文件名时间戳+GUID。
   - `StarRecordDto.ImageUrl` 现为静态路径 `/{ImagePath}`（如 `/star-images/xxx.jpg`），与 `UseStaticFiles()` 一致；MAUI 拼 `${App.ApiBaseUrl}/${ImagePath}`，Web 以同源相对路径打开（生产 Web 构建放在 API 的 `wwwroot` 下）。本地 Vite 独立端口开发时图片相对路径可能指向 Vite，需要按 API 源拼绝对地址或代理。
   - PUT 替换图片先保存新文件、数据库成功后再删旧图；软删除保留图片，硬删除删除文件。仅做文件头校验，无病毒/内容扫描。
6. **API/数据库启动（已移除 EnsureCreated）**
   - `AppDbContext` 构造函数不再调用 `EnsureCreated`；Development 下 `Program.cs` 启动时执行 `Database.Migrate()` 自动应用迁移（旧的本机 EnsureCreated 开发库需删除后重建，见 `docs/DEVELOPMENT.md`）。
   - 生产部署 workflow 仍不自动迁移；新增迁移后需手动 `dotnet ef database update` 或执行幂等 SQL。
   - 最新迁移 `FixMultiUserTaskCompletionIndex` 除重建任务唯一索引外，还会把实体中已改为 `DateTimeOffset` 的时间列同步为 `timestamptz`、同步部分种子文案并回填空 `UserId`，上线前请审核/备份。
   - 仍无鉴权，CORS 全开（AllowAnyOrigin/Header/Method）；不要把服务直接暴露在不可信网络。
7. **Web 前端**
   - `VITE_API_BASE_URL` 必须包含 `/api` 后缀（如 `http://localhost:5257/api`），但 `api.ts` 兜底值 `https://localhost:5001` 没有 `/api`。
   - `DashboardView.vue` 只加载 profile/tasks；`RecipeBook.vue`、`ActivityTimeline.vue`、`AchievementWall.vue` 自己在 `onMounted` 里调用 API。`AchievementsView.vue`（路由 `/achievements`）目前是空占位页。
   - `HeroProfile.vue` 引用 `/avatar/taye_1.jpg` ~ `/avatar/taye_9.jpg`，但 `taye-web/public/` 只有 `favicon.ico`，这些头像需要部署环境提供，否则 404。
   - `ActivityTimeline.vue` 的“惩罚”筛选传 `type=punish`，后端已按 `Type == "Punish"` 过滤；`spend` 按 `Type == "Spend"`，`reward` 按 `StarCount > 0`。
   - 包管理锁文件同时有 `package-lock.json` 与 `pnpm-lock.yaml`；CI 用 `npm` 和 `package-lock.json`。除非明确要求，不要引入 pnpm 改动导致锁文件分叉。
8. **MAUI**
   - API 基地址硬编码在 `Taye.MAUI/App.xaml.cs`：`http://kind-knowledge.top:40000`。
   - `SaveRecord` 仍强制要求选择/拍摄照片（后端其实可选）；`EditRecord`、`AddRecord` 仍是空实现。
   - `MainPage.xaml` 使用两栏平板布局；`App.xaml.cs` 通过代码设置 `MainPage = new NavigationPage(mainPage)`，`AppShell.xaml` 当前未使用。
   - `Taye.MAUI/Converters/TypeColorConverter.cs` 里集中放了 5 个 converter；`MauiProgram.cs` 只注册了其中 4 个，`TypeIconConverter` 在 `MainPage.xaml` 资源中直接声明。
9. **测试数据库差异**
   - `Taye.WebAPI.Tests` 使用 SQLite in-memory；`AppDbContext.OnModelCreating` 仅在检测到 SQLite Provider 时把 `DateTimeOffset` 以 UTC ticks 存储，使范围比较/排序可翻译；生产 PostgreSQL 仍使用原生 `timestamptz`，不要把 SQLite 特有写法带入业务查询。
10. **文档/功能完成度**
    - 不要依据 README 的 Roadmap 认为 Phase 3/4 已完整实现。当前有 Dashboard 的 5 个展示模块、每日任务、成就和等级；合成台是只读配方展示，没有兑换请求/审批流程，也没有生存挑战模块。

## 6. 常见修改该去哪里

| 任务 | 入口文件 |
| --- | --- |
| 新增/修改 API 端点 | `Taye.WebAPI/Controllers/*Controller.cs`，返回 `APIResponse<T>` |
| 新增共享契约 | `Taye.Shared/DTOs/`；实体放 `Taye.Shared/Entities/`，并在 `AppDbContext` 建 `DbSet`/配置/种子 |
| 修改默认原因/等级/成就 | `Taye.WebAPI/Data/AppDbContext.cs` 的 `HasData` + 新建 EF 迁移 |
| 修改业务计算 | `Taye.WebAPI/Services/`（TaskService、AchievementService、LevelConfigService、ReasonTemplateService、FileUploadService） |
| 修改 Dashboard UI | `taye-web/src/components/dashboard/` 或 `taye-web/src/views/`；API 封装在 `src/services/api.ts`，类型在 `src/types/dashboard.ts` |
| 修改 API 地址/代理 | `taye-web/src/services/api.ts`、`taye-web/.env*`（不要提交敏感值） |
| 修改移动端记录流程 | `Taye.MAUI/ViewModels/StarRecordViewModel.cs`、`Taye.MAUI/Services/IStarRecordApi.cs`、`ApiService.cs`、`MainPage.xaml` |
| 修改服务端图片存储 | `Taye.WebAPI/Services/FileUploadService.cs` |
| 修改业务日期/时区边界 | `Taye.Shared/BusinessTime.cs`，并同步检查任务/统计/成就/仪表盘 |
| 增加或修改回归测试 | `Taye.WebAPI.Tests/`（`TestDb` + 各主题 `*Tests.cs`） |
| 修改部署 | `.github/workflows/deploy-api.yml`、`deploy-web.yml` |

API 与 DTO 变更需同步检查 `Taye.Shared/DTOs`、`taye-web/src/types/dashboard.ts`、MAUI 侧 DTO/Refit 接口（C# 与 TS 之间没有自动代码生成）。

## 7. 文档索引

- `docs/ARCHITECTURE.md`：系统结构、数据模型、核心业务流程、实现现状与已知缺口。
- `docs/API.md`：接口清单、请求/响应格式、DTO、副作用与注意事项。
- `docs/DEVELOPMENT.md`：环境准备、配置、数据库迁移、本地运行、MAUI 构建、部署与排障。
- `docs/DEVELOPMENT_RULES.md`：本地开发规则、测试要求、提交粒度与提交前检查清单。
