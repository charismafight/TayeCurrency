# 开发指南（DEVELOPMENT）

本文覆盖本地环境准备、配置、数据库迁移、运行与构建、部署和排障。命令默认在仓库根目录 `C:\Users\Lee\source\repos\TayeCurrency` 执行（PowerShell 示例）。

## 1. 环境准备

| 工具 | 要求/实测版本 | 说明 |
| --- | --- | --- |
| .NET SDK | 9.x（实测 `9.0.124`） | 运行 WebAPI/MAUI 构建。 |
| PostgreSQL | 兼容 Npgsql 的版本（通常是 14+） | WebAPI 依赖；需准备数据库及连接串。 |
| `dotnet-ef` | 实测全局 `10.0.5` | 数据库迁移；建议与 EF Core 9 包版本保持兼容。若报版本不匹配，可安装 9.x 工具或使用 `dotnet ef` 局部工具。 |
| Node.js / npm | 实测 Node `22.11.0`、npm `10.9.0`；`package.json` engines：`^22.18.0 \|\| >=24.12.0`；CI 使用 Node 20 | 建议使用 Node 22 LTS。 |
| MAUI workload | .NET 9 MAUI（Android；Windows 需 Windows 10 19041+ SDK） | 仅修改移动端时需要；`dotnet workload install maui`。 |

后端有自动化回归测试 `Taye.WebAPI.Tests`（xUnit + SQLite in-memory，12 项基线测试，无需 PostgreSQL）；前端暂无自动化测试。验证以测试 + 编译 + 接口冒烟 + 前端类型检查/构建为主。

## 2. 配置项

### 2.1 WebAPI

- 连接串：`ConnectionStrings:DefaultConnection`，位于 `Taye.WebAPI/appsettings.json` 与 `appsettings.Development.json`。**这些文件包含环境相关配置，不要把值复制到文档、issue 或提交记录中。** 本地可用环境变量覆盖：

```powershell
$env:ConnectionStrings__DefaultConnection = "Host=localhost;Port=5432;Database=taye;Username=postgres;Password=***"
```

- 启动配置：`Taye.WebAPI/Properties/launchSettings.json`
  - `http` profile：`http://localhost:5257`，`ASPNETCORE_ENVIRONMENT=Development`。
  - `https` profile：`https://localhost:7180;http://localhost:5257`。
- Development 专用行为：`/openapi/v1.json`、`/scalar/v1`、启动时自动 `Database.Migrate()`（`Program.cs`）、EF 敏感数据日志。已移除 `EnsureCreated()`；若本机保留旧 EnsureCreated 创建且无迁移历史表的开发库，请删除后由迁移重建。
- 没有 `appsettings.Production.json` 约定或健康检查端点；生产环境依赖环境变量/服务器配置。

### 2.2 Web 前端

- `.env.example`：`VITE_API_BASE_URL=https://localhost:5001/api`（**必须带 `/api`**）。
- 本地开发复制为 `.env.local`（不要提交密钥类配置）：

```dotenv
VITE_API_BASE_URL=http://localhost:5257/api
```

- `taye-web/.env.production` 当前仅配置 `VITE_API_BASE_URL`（由构建/部署覆盖时注意保留 `/api`）。
- `src/services/api.ts` 的兜底地址是 `https://localhost:5001`（缺少 `/api`，未设置环境变量时会失败）。

### 2.3 MAUI

- API 基地址硬编码在 `Taye.MAUI/App.xaml.cs`：`http://kind-knowledge.top:40000`。真机/模拟器调试时按本机局域网或模拟器地址修改（Android 模拟器访问宿主机通常用 `10.0.2.2`）。
- Android 清单权限：`INTERNET`、`CAMERA`、`READ/WRITE_EXTERNAL_STORAGE`（maxSdk 32）、`READ_MEDIA_IMAGES`。

## 3. 后端：还原、构建、运行

```powershell
# 还原 + 构建（现有基线：0 errors，约 500+ 条 StyleCop/分析器 warning）
dotnet restore TayeCurrency.sln
dotnet build Taye.WebAPI/Taye.WebAPI.csproj

# 运行后端测试（12 项；SQLite 内存库，不依赖 PostgreSQL）
dotnet test Taye.WebAPI.Tests/Taye.WebAPI.Tests.csproj

# 如只需快速验证且已还原
dotnet build Taye.WebAPI/Taye.WebAPI.csproj --no-restore

# 运行 API（默认 http profile）
dotnet run --project Taye.WebAPI/Taye.WebAPI.csproj --launch-profile http

# 或使用自定义连接串
$env:ConnectionStrings__DefaultConnection = "Host=localhost;Port=5432;Database=taye;Username=postgres;Password=***"
dotnet run --project Taye.WebAPI/Taye.WebAPI.csproj --launch-profile http
```

启动后：

- API：`http://localhost:5257/api/...`
- Scalar UI：`http://localhost:5257/scalar/v1`（Development）
- OpenAPI JSON：`http://localhost:5257/openapi/v1.json`（Development）
- 静态文件：`http://localhost:5257/star-images/...`（若存在上传文件）

## 4. 数据库与 EF Core 迁移

数据库架构统一由 `Migrations/` 管理：`InitialCreate`、`taskcompletion`、`AddAchievementSystem`、`FixMultiUserTaskCompletionIndex`。项目已移除全部 `EnsureCreated()` 调用；Development 启动时自动执行 `Database.Migrate()`，生产环境仍需人工应用迁移。

- 修改实体/`AppDbContext` 后的正式流程：

```powershell
# 在仓库根目录；若 WebAPI 不是启动项目可加 --startup-project
dotnet ef migrations add <迁移名> --project Taye.WebAPI/Taye.WebAPI.csproj

# 应用迁移到配置的数据库
dotnet ef database update --project Taye.WebAPI/Taye.WebAPI.csproj

# 生成幂等 SQL 脚本（部署用）
dotnet ef migrations script --idempotent --project Taye.WebAPI/Taye.WebAPI.csproj -o migrate.sql
```

- `Taye.WebAPI/ef_update.ps1` 中也有常用命令的注释示例。
- 不要手工编辑 `Migrations/*.Designer.cs` / `*ModelSnapshot.cs`；新增迁移后检查种子数据（负 ID 模板、等级、成就）是否被意外修改。
- 最新迁移 `FixMultiUserTaskCompletionIndex` 除了把 `TaskCompletions` 唯一索引改为 `(TaskId, PeriodKey, UserId)`，还会把历史时间列同步为 `timestamptz`、更新部分模板种子文案，并把 `StarRecords`/`TaskCompletions`/`PlayerAchievements` 中的空 `UserId` 回填为 `Taye`。应用到生产前请先备份并审核生成的 SQL。
- 旧的 Development EnsureCreated 开发库没有 `__EFMigrationsHistory` 且表结构相同；启动 `Migrate()` 会因表已存在失败，删除本地开发库后按迁移重建即可（不要对生产库这样做）。
- 测试项目使用 SQLite in-memory；`AppDbContext.OnModelCreating` 仅在 SQLite Provider 下把 `DateTimeOffset` 映射为 UTC ticks（`long`）以支持比较/排序/聚合，生产 PostgreSQL 不受影响。

## 5. 接口冒烟测试

无健康检查端点，使用只读接口验证连通性：

```powershell
curl.exe -s http://localhost:5257/api/Dashboard/profile
curl.exe -s http://localhost:5257/api/Achievement
curl.exe -s "http://localhost:5257/api/StarRecords/statistics?userId=Taye"
```

- `Taye.WebAPI/test/test.http` 提供创建记录（触发任务/成就）的完整样例，可在 VS Code REST Client 或 Rider/VS HTTP Client 中运行。
- 注意 `POST`/`PUT`/`DELETE /api/StarRecords` 会写入数据并可能产生任务/成就奖励流水；`GET /api/Dashboard/tasks` 为只读。不要在共享/生产环境随意执行写请求。
- 表单创建示例见 `docs/API.md` §6。

## 6. Web 前端（`taye-web`）

```powershell
cd taye-web

# 包管理：CI 使用 npm + package-lock.json；仓库同时存在 pnpm-lock.yaml。
# 默认使用 npm，避免无意改动/分叉锁文件。
npm install

# 本地开发（默认 Vite 端口 5173；需配置 .env.local 的 VITE_API_BASE_URL）
npm run dev

# 类型检查 + 生产构建（scripts/build 使用 run-p 并行）
npm run build

# 仅类型检查
npm run type-check

# Lint（oxlint --fix + eslint --fix）
npm run lint

# 格式化（Prettier 写入 src/）
npm run format
```

- 本地 Node 需满足 engines 要求或使用 `nvm`/`fnm` 切换；CI 用 Node 20，若本地出现引擎警告可忽略或与 CI 对齐后验证构建。
- 代码风格：无分号、单引号、`printWidth: 100`（见 `.prettierrc`），oxlint/eslint 配置位于 `taye-web/` 根。
- 前端类型 `src/types/dashboard.ts` 需与 `Taye.Shared/DTOs` 手动保持一致。

## 7. MAUI 构建与发布

项目目标框架为 `net9.0-android`，Windows 下另有 `net9.0-windows10.0.19041.0`（见 `Taye.MAUI/Taye.MAUI.csproj`）。

```powershell
# 还原/构建 Android
dotnet build Taye.MAUI/Taye.MAUI.csproj -f net9.0-android

# Windows 本机调试构建（如已安装 Windows workload）
dotnet build Taye.MAUI/Taye.MAUI.csproj -f net9.0-windows10.0.19041.0

# 发布 Android（Windows 上可参考 Taye.MAUI/publish.bat，其中同样是 dotnet publish -f net9.0-android）
dotnet publish Taye.MAUI/Taye.MAUI.csproj -f net9.0-android -c Release
```

- 应用图标/资源、Android 清单在 `Taye.MAUI/Platforms/Android/`；包名 `fun.taye`、ApplicationId `fun.taye.maui`。
- 调试前确认 `App.xaml.cs` 中的 `ApiBaseUrl` 可从设备访问，且 Android 9+ 默认禁止明文 HTTP（当前硬编码 `http://`，若真机请求失败请检查 `usesCleartextTraffic`/network security 配置或改用 HTTPS）。
- `SaveRecord` 目前强制要求照片；`EditRecord`/`AddRecord` 为空实现。

## 8. 部署与 CI

`.github/workflows/deploy-api.yml`：

- 触发：push 到 `main`/`master` 且改动 `Taye.WebAPI/**`、`Taye.Shared/**`；支持 `workflow_dispatch`。
- 运行于 ubuntu：.NET 9 restore/build/publish（Release）→ 打包 `api-publish.tar.gz` → SCP 到 `/tmp/taye-deploy/` → SSH 停 `taye.service`、解压到 `/var/www/taye/`、清理临时包、启动 `taye.service`。
- `dotnet publish` 也可本地复现：`dotnet publish Taye.WebAPI/Taye.WebAPI.csproj -c Release -o ./taye`。

`.github/workflows/deploy-web.yml`：

- 触发：push 到 `main`/`master` 且改动 `taye-web/**`（支持 `workflow_dispatch`）。
- Node 20：`npm install`、`npm run build` → 打包 `dist.tar.gz` → SCP → SSH 解压并把构建产物复制到 `/var/www/taye/wwwroot/`、清理临时包、重启 `taye.service`。

所需仓库 Secrets：`DEPLOY_HOST`、`DEPLOY_USER`、`SSH_PRIVATE_KEY`、`DEPLOY_PORT`。不要在日志/文档中暴露其值。

部署注意事项：

- 生产数据库迁移不在 workflow 中自动执行；新增迁移后需单独运行 `dotnet ef database update` 或执行幂等 SQL 脚本。
- API 发布目录覆盖 `/var/www/taye/` 时注意保留运行所需的 `wwwroot/star-images/`（上传图片）以及 web 构建产物目录（workflow 设计为将 Web 产物放同一 `wwwroot` 下，发布前确认不会互相覆盖/清空上传图片）。
- 生产环境应通过环境变量/服务配置提供 `ConnectionStrings__DefaultConnection` 与 `ASPNETCORE_ENVIRONMENT`。
- 当前应用无鉴权、CORS 全开，仅适合受控家庭网络；不要直接公开暴露。

## 9. 验证清单（提交前）

1. `dotnet build Taye.WebAPI/Taye.WebAPI.csproj` 无新增错误；与既有 warning 基线（约 500+ 条 StyleCop）对比不要明显变差；`dotnet test Taye.WebAPI.Tests/Taye.WebAPI.Tests.csproj` 全部通过（当前 12/12）。
2. 若改动数据模型：新增迁移并确认 `dotnet ef database update` 可成功应用；检查种子数据与生产迁移脚本。
3. 手工验证受影响接口（参考 `test.http` / `docs/API.md`）；注意写记录接口的任务/成就奖励副作用。
4. 若改动前端：`npm run type-check`、`npm run build`、按需 `npm run lint`。
5. 若改动 MAUI：至少完成对应目标框架构建；必要时真机/模拟器验证照片选择与上传。
6. 若改动 API 契约：同步 `Taye.Shared/DTOs`、`taye-web/src/types/dashboard.ts`、MAUI DTO/Refit 接口与 `docs/API.md`。
7. 更新受影响文档（`AGENTS.md` 坑点清单、`docs/ARCHITECTURE.md`、`docs/API.md`、本文件）。

## 10. 排障

| 现象 | 可能原因与处理 |
| --- | --- |
| 启动报数据库连接错误/超时 | PostgreSQL 未启动、连接串缺失或覆盖错误；检查 `ConnectionStrings:DefaultConnection` / 环境变量 `ConnectionStrings__DefaultConnection`。不要打印连接串排查时泄露密码。 |
| 启动后表不存在 | 数据库未应用迁移（生产不会自动迁移；Development 启动会自动 `Migrate()`，需有数据库连接权限且无旧 EnsureCreated 冲突）；运行 `dotnet ef database update` 检查 `Migrations/`。 |
| `dotnet ef` 报版本不兼容 | 全局工具为 10.x 而项目 EF Core 为 9.x；安装匹配的 9.x 工具或使用 `dotnet tool update --global dotnet-ef --version 9.*`。 |
| 前端请求 404 或地址错误 | `VITE_API_BASE_URL` 未设置（兜底缺 `/api`）或缺少 `/api` 后缀；检查 `.env.local` 并重启 Vite。 |
| 前端能启动但页面无数据 | 后端未启动/端口不对；查看浏览器 Network 与后端日志；注意部分组件各自在 `onMounted` 请求，单个接口失败只影响对应组件。 |
| 头像 404 | `taye-web/public/avatar/taye_*.jpg` 未随仓库提供，需要在部署环境补充资源或修改组件引用。 |
| 记录图片打不开 | 图片地址应为 `/{imagePath}`（`imageUrl` 已返回该路径），确认文件实际位于 `Taye.WebAPI/wwwroot/star-images/`；本地 Vite 独立端口开发时相对路径会指向 Vite，需要配置代理或拼 API 源。 |
| POST 记录日期不对 | 服务端按传入 `Date` 归一化为 UTC 保存；客户端应传带明确时区偏移的 ISO 8601（如 `2026-07-01T08:30:00+08:00`），不要只传不带时区的日期。 |
| 每日任务全部完成但无奖励 | 奖励只在写记录后由 `RefreshTodayTasksAsync` 发放（GET 只读）；确认所有任务完成、当天该用户未领奖、且记录日期在 UTC+8 当天；`brush_teeth` 基础 2 次，受“忘记洗脸/刷牙”惩罚扣减。 |
| 成就进度/隐藏成就不对 | 每次写/改/删记录会全量重算；隐藏 `early_bird` 要求连续 3 个 UTC+8 业务日，`self_discipline` 只看当前业务周，未来周次不计。 |
| `npm install` 引擎警告/失败 | 本地 Node 版本不满足 `engines`（需 ^22.18 或 >=24.12）或 CI 用 Node 20 存在差异；切换 Node 版本或检查 npm 配置。 |
| MAUI Android 构建失败 | 未安装 .NET 9 MAUI workload 或 Android SDK；执行 `dotnet workload restore` / 检查 Android SDK 路径。 |
| MAUI 真机连不上 API | `App.ApiBaseUrl` 硬编码为远程地址或明文 HTTP 被拦截；修改为可达地址并检查 Android cleartext 配置。 |
| 本地旧库启动迁移报“表已存在” | 旧版 Development 曾用 `EnsureCreated()` 建库（无迁移历史表）；删除本地开发库后让 `Migrate()`/`dotnet ef database update` 重建。 |

## 11. 文档维护

- 本文档描述的是**当前实现**而非目标规划；代码行为变化时请同步更新 `AGENTS.md`、`docs/ARCHITECTURE.md`、`docs/API.md` 和本文件的相关段落。
- 日常开发、测试、提交粒度和提交前检查清单见 `docs/DEVELOPMENT_RULES.md`。
- 新发现的坑或不一致请加入 `AGENTS.md` 第 5 节，避免后续接手者重复踩坑。
- 部署步骤或测试覆盖变化（新增测试项目/迁移策略/图片存储）时，请同步更新验证清单与部署章节。
