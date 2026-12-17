# Taye CI/CD

## 平时合并：按线上状态决定发布范围

[Taye CI/CD](../.github/workflows/ci.yml) 在 main/master 的 PR 或推送上运行。PR（以及 master 推送）只验证，不调用服务器。完成部署初始化并开启开关后，推送到 main 按**线上 Web/API 各自的源提交**与本次提交比较：

| 变动 | 发布 |
| --- | --- |
| Web 源码、静态资源、前端依赖或构建配置 | 测试并发布 Web；不重启 API |
| API、共享代码、.NET 构建配置 | 测试并发布 API；不替换 Web |
| 两边都变 | 分别构建和校验，按 API → Web 顺序上线 |
| 只有文档、测试、APK 原生工程 | 不发布 Web/API；测试和原生改动按各自需要验证 |

主分支发布串行，已开始的发布不会被下一次推送取消。待运行任务可能被更新版本取代，因此不用本次推送的前一提交来猜测线上版本。某一部分失败时，下一次重新比较两个实际部署 SHA；线上状态不明会停止。每次传包前再次确认候选仍是 main HEAD。Web/API 来回不一定总能同时上线，新 API 仍需与上一版 Web 兼容。

## CI 范围

| 检查 | 工具链 | 验证边界 |
| --- | --- | --- |
| API | .NET SDK 9.0.318 | Release 构建、xUnit/SQLite 内存业务回归；不是 PostgreSQL 迁移验收 |
| Web | Node 24.24.0、npm 锁文件、Playwright Chromium | 同源 /api 构建；真正发布的版本化静态入口使用同一 dist 跑回归，不连接生产 |
| Android | 同一 Node、JDK 21、Gradle Wrapper、Android SDK 37 | Capacitor 同步、JVM 测试和隔离调试构建；不使用生产签名、不上传此包 |

初次启用应一次提交当前 Web/API/Android 源码、npm 锁文件、Gradle Wrapper JAR 和工作流。不要提交生成 APK、复制后的 Android assets、本地缓存或签名文件。已启用按需检查后，不应把可能跳过的分组件检查当作默认分支的唯一门禁；PR 会执行完整验证。GitHub 上还未执行本地改出的工作流。

## 一次性启用

1. 保护 main，只允许受信代码进入；建立仅可从 main 部署的 GitHub Environment production，并安装[发布手册](TAYE_RELEASE_RUNBOOK.md)里的 Linux 专用受限账号和脚本。环境只持有指定主机和部署身份，不提供通用 shell、数据库登录或 Android 签名。
2. 令仓库变量 TAYE_AUTO_DEPLOY_ENABLED=true。未开启时不联网生产。按发布手册审查 PostgreSQL 迁移并准备服务端批准指纹；未批准的 schema 变化停在 API 上线之前。
3. 首次从经过审核的 main HEAD 手动运行 Taye CI/CD，选择 release=full，验证并建立 Web 和 API 各自的状态。正常推送不需再次手动操作；失败后在 main 选择 release=auto 或重跑，按真实线上状态补齐。没有状态或分支历史被重写时，不自动猜测。
4. Android 签名和 APK 更新继续走原流程，不由本工作流发布。

## 本机复现

PowerShell 在仓库根目录执行：

```powershell
dotnet restore Taye.WebAPI.Tests/Taye.WebAPI.Tests.csproj
dotnet build Taye.WebAPI/Taye.WebAPI.csproj -c Release --no-restore
dotnet test Taye.WebAPI.Tests/Taye.WebAPI.Tests.csproj -c Release --no-restore

Set-Location taye-web
npm ci
$env:VITE_API_BASE_URL = '/api'
npm run build
# 测试默认使用已安装的 Edge；与 CI 对齐时，用下面两行：
npx --no-install playwright install chromium
$env:TAYE_BROWSER_CHANNEL = 'chromium'
npm test

# 已配置 JDK 21 和 Android SDK；这里验证的是隔离构建，不是发布签名。
$env:VITE_API_BASE_URL = 'https://taye-ci.invalid/api'
npm run android:sync
Set-Location android
.\gradlew.bat :app:assembleDebug :app:testDebugUnitTest
```

可为这些命令开一个独立终端，避免把测试 API 地址带入日常构建。运行 Web 浏览器回归前应重新生成同源 /api 的 dist；仅安装依赖不会生成此目录。生产数据库迁移、家用设备实际更新、照片上传和登录不能由上述 CI 替代。
