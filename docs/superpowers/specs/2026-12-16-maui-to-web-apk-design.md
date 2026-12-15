# MAUI 迁移为 Web + Android APK 设计

- 日期：2026-12-16
- 状态：已确认（2026-12-16）
- 选定方案：A. Vue SPA + Capacitor
- 视觉方向：沿用 `taye-web` 现有暗色 Minecraft 风格
- 目标：同一套 Web 前端同时运行在浏览器和 Android 平板 APK 中，功能覆盖现有 MAUI 并补足其未完成项

## 0. 已确认决策

- **API/HTTPS**：继续使用 `kind-knowledge.top` 域名，新增 HTTPS 反向代理；Web 同源使用 `/api`，APK 使用 `https://kind-knowledge.top/api`（以实际代理路径为准）。
- **平板基线**：Android 10+，Chrome/System WebView 可正常更新。
- **用户模型**：单孩子使用，`userId` 固定为 `Taye`；设置页只展示、不允许随意修改。
- **照片要求**：APK/原生端新增记录必须带照片；桌面浏览器允许不带照片。
- **升级方式**：接受一次性卸载旧 MAUI APK；新应用使用新包名 `fun.taye.web` 和新签名，不要求覆盖升级。

## 1. 背景与目标

### 1.1 为什么迁移

当前客户端是 `Taye.MAUI`：单页双栏布局，负责记录新增、照片拍摄/选择、记录列表、筛选、分页、删除和图片预览。它能在 Android 平板上运行，但存在以下限制：

- UI 与业务逻辑绑定在 MAUI/XAML 中，浏览器无法复用。
- 编辑记录、删除入口等流程不完整（`EditRecord`/`AddRecord` 为空实现）。
- 发布 APK 需要安装 MAUI/Android 工具链，Web 能力无法直接复用。
- 现有 `taye-web` 已经具备更好的 Dashboard 视觉和组件基础，但缺少记录录入与管理能力。

目标是把 `taye-web` 扩展为完整应用，再用 Capacitor 打包为 Android APK。后端 API、数据库和业务规则保持不变。

### 1.2 目标

- **一套代码**：浏览器和 Android APK 共用 Vue 3 前端。
- **功能对齐**：覆盖 MAUI 的统计、记录新增、原因模板、照片、列表、筛选、分页、删除、图片预览。
- **功能更好**：补齐编辑、成就页、统一导航、平板响应式、加载/错误/空状态、图片懒加载、网络状态提示。
- **视觉统一**：沿用 `taye-web` 的暗色 Minecraft 风格，而不是复刻 MAUI 浅色界面。
- **可交付 APK**：可在 Android 平板安装、拍照、上传、访问现有 API。
- **可回归**：后端测试、前端类型检查、Lint、构建和 APK 冒烟验证均有明确命令。

### 1.3 非目标（首版不做）

- 不重写 `Taye.WebAPI`，不改变数据库模型或迁移。
- 不做 iOS 版本。
- 不做完整的离线写入/冲突合并；首版只考虑应用壳和最近数据缓存。
- 不做完整账号体系；继续使用 `userId`（默认 `Taye`），可选增加家庭 PIN。
- 不追求与 MAUI 像素级一致；以 `taye-web` 风格为准。
- 不在首版引入复杂的状态机、微前端或 SSR。

## 2. 现状核对

### 2.1 MAUI 已有能力

- 左侧：余额/消费/可玩分钟统计、提示卡、新增记录表单。
- 表单字段：记录时间、类型（奖励/花费/惩罚）、原因模板、星数（-1000..1000）、备注、照片（拍照或相册）、提交。
- 右侧：记录列表、类型/日期筛选、分页加载、记录卡片、图片预览、删除。
- 客户端固定 `userId = "Taye"`，API 基址硬编码为 `http://kind-knowledge.top:40000`。
- Android 权限：`INTERNET`、`CAMERA`、旧版存储权限、`READ_MEDIA_IMAGES`。

### 2.2 `taye-web` 已有能力

- Dashboard：HeroProfile、每日任务、配方书、星轨日志、成就墙。
- 视觉：Naive UI 暗色主题、Minecraft 风格、动画、响应式断点。
- 已有 API 封装：profile、tasks、activities、crafting、achievements。
- 缺口：
  - 没有记录新增、照片上传、编辑、删除。
  - `/achievements` 是空占位页。
  - 头像 `/avatar/taye_1..9.jpg` 资源缺失。
  - `HeroProfile` 仍用前端硬编码等级，未使用后端 `levelNumber`。
  - `api.ts` 默认地址缺少 `/api`，且存在响应二次解包的类型问题。
  - `package-lock.json` 与 `pnpm-lock.yaml` 并存，需统一。
  - 当前 Node `22.11.0` 低于 Vite 8 要求，`npm run build` 失败；需要升级到 `22.18+` 或 `24 LTS` 并重装依赖。

### 2.3 后端已具备、无需重做

- `/api/StarRecords`：列表、分页、详情、创建、更新、软删除、硬删除、统计、原因模板。
- `/api/Dashboard`：profile、crafting、activities、tasks。
- `/api/Achievement`：成就列表。
- `/api/LevelConfigs`：等级配置。
- 图片静态文件、5MB/文件头/路径校验、UTC+8 业务时间、按用户隔离均已实现。
- 创建/更新/删除记录后会刷新今日任务并重算成就，前端只需重新拉取相关数据。

## 3. 方案选择

### 3.1 选定：Vue SPA + Capacitor

```text
Vue 3 + Vite + TypeScript + Naive UI + Pinia
                │
        ┌───────┴────────┐
        │                │
   浏览器/PWA       Capacitor Android
                         │
            原生相机、相册、状态栏、返回键
                         │
                  内置 dist 静态资源
                         │
                  HTTPS REST API
```

- Web 构建产物是普通静态站点，可部署到现有 WebAPI 的 `wwwroot`。
- Capacitor 把同一份 `dist` 打进 Android WebView，并暴露相机、相册、状态栏、返回键等原生能力。
- 后端继续作为唯一数据源；APK 不依赖线上网页可加载，只依赖 API 可达。

### 3.2 未选方案

| 方案 | 不选原因 |
| --- | --- |
| PWA / TWA | APK 依赖线上 HTTPS 网页和 Digital Asset Links；断网/服务不可用时无法进入应用；相机和文件能力受浏览器限制，达不到“和 MAUI 一致甚至更好”。 |
| Blazor WASM + Capacitor | 需要重写现有 Vue 页面和组件，复用收益低；团队现有前端资产在 Vue。 |
| MAUI Blazor Hybrid | 仍然是 MAUI 应用，不是真正的 Web 应用，无法满足“浏览器 + APK 同一套代码”。 |

## 4. 目标信息架构

### 4.1 路由

| 路由 | 页面 | 说明 |
| --- | --- | --- |
| `/` | Dashboard | 保留现有档案卡、任务、配方书、时间线、成就墙 |
| `/records` | 记录管理 | 新增/编辑/筛选/分页/删除/图片预览 |
| `/achievements` | 成就页 | 完整成就列表、分类、进度、已解锁状态 |
| `/settings` | 设置 | API 地址查看、用户 ID、版本、清缓存；首版可只读展示关键项 |

### 4.2 布局

- **平板横屏（≥ 900px）**：左侧固定导航（Dashboard/记录/成就/设置），右侧内容区；Dashboard 双栏，记录页列表 + 右侧新增/编辑抽屉。
- **平板竖屏/手机**：顶部标题 + 底部导航；记录表单使用全屏模态或底部抽屉。
- **触控优先**：可点击区域至少 44px；避免 hover 才能完成的操作；支持安全区和横竖屏切换。
- **视觉**：沿用 `taye-web` 的深色背景、金色/绿色/红色状态色、圆角卡片和轻动画；新增记录使用同一套卡片语言，不引入第二套设计系统。

## 5. 功能设计

### 5.1 Dashboard

保留现有组件，做以下修正：

- `HeroProfile` 使用后端 `levelNumber`，移除硬编码等级表。
- 新增 `StatsStrip` 统计条，调用 `GET /api/StarRecords/statistics` 展示 MAUI 现有的“余额 / 消费 / 可玩分钟”；放在 Dashboard hero 上方，记录页头部复用精简版（余额）。
- 增加“快速记录”悬浮按钮/主按钮，打开新增抽屉。
- Dashboard 刷新时同时刷新 profile、tasks、activities、achievements、statistics（或通过统一 store 失效缓存）。
- 保留现有暗色视觉和动画；加载时显示骨架屏，API 失败显示可重试错误态。
- 头像资源补齐到 `public/avatar/`，或改为本地生成的占位头像。

### 5.2 记录新增/编辑

字段与 MAUI 对齐：

| 字段 | 规则 |
| --- | --- |
| 时间 | 默认当前时间；发送带时区偏移的 ISO 8601，后端归一化 UTC |
| 类型 | `Gain` / `Spend` / `Punish`，UI 显示奖励/花费/惩罚 |
| 原因 | 从 `/api/StarRecords/templates?type=...` 加载；选择后自动填默认星数，也允许手动输入 |
| 星数 | 默认按模板；UI 输入正数“星数/消耗”，提交时按类型归一化符号：`Gain` 传正数，`Spend`/`Punish` 传负数；范围 1..1000（UI 层） |
| 备注 | 可选，≤ 500 字 |
| 照片 | APK/原生端新增记录必须带照片；桌面浏览器可选；编辑时未重选照片则保留原图 |
| 用户 | 固定 `Taye`，设置页只展示；首版不做鉴权 |

交互：

- 平板：右侧抽屉；手机：全屏模态。
- 照片：拍照或相册选择，显示预览，可清除/重拍；上传前校验类型和 5MB。
- 提交：禁用重复点击，显示进度；成功 toast + 关闭抽屉 + 刷新列表/统计/任务/成就。
- 失败：保留表单内容，显示后端错误信息，可重试。
- 编辑：点击记录进入编辑；提交 PUT；图片未变更时不发送新文件。
- 删除：二次确认；软删除；删除后刷新相关数据。

### 5.3 记录列表

- 筛选：类型（全部/奖励/花费/惩罚）、开始日期、结束日期。
- 分页：首版使用后端 `/paged`，支持“加载更多”或分页器；平板优先无限滚动。
- 卡片：类型色条、原因、时间、备注、星数、类型标签、缩略图。
- 图片：点击打开全屏查看；URL 通过 API origin 解析，避免 Capacitor 本地 origin 拼错。
- 空状态/错误态/加载更多失败重试。

### 5.4 成就页

- 使用 `/api/Achievement`，按分类过滤，展示当前进度、下一里程碑、已解锁状态。
- 隐藏成就不由接口返回；首版不展示，后续可增加“已解锁隐藏成就”展示能力。
- 复用 `AchievementWall` 的卡片样式，避免重复实现。

### 5.5 设置页

首版展示：

- 当前用户 ID（固定 `Taye`，只读展示）。
- API 基址（构建时注入，只读展示）。
- 应用版本、构建时间。
- 清除本地缓存（不影响服务器数据）。

## 6. 前端模块设计

```text
src/
  components/
    app/AppShell.vue
    app/NetworkBanner.vue
    dashboard/StatsStrip.vue
    records/RecordFormDrawer.vue
    records/PhotoInput.vue
    records/RecordList.vue
    records/RecordFilters.vue
    records/RecordCard.vue
    records/ImageViewer.vue
    dashboard/*                 # 复用并微调现有组件
  views/
    DashboardView.vue
    RecordsView.vue
    AchievementsView.vue
    SettingsView.vue
  services/
    api.ts                      # Axios 实例、响应解包、错误标准化
    records.ts                  # 记录 CRUD/模板/统计
    dashboard.ts                # profile/tasks/activities/crafting
    achievements.ts             # 成就
  stores/
    session.ts                  # userId、API 基址、缓存版本
    records.ts                  # 列表筛选、分页、刷新
  platform/
    native.ts                   # Capacitor 能力封装，浏览器 fallback
  utils/
    businessTime.ts             # 固定 UTC+8 展示/日期边界
    imageUrl.ts                 # 相对图片路径 → 完整 URL
  types/
    dashboard.ts
    records.ts
```

### 6.1 API 层

- 统一 Axios 实例：`baseURL = VITE_API_BASE_URL`，Web 默认 `/api`，APK 使用完整 HTTPS 地址。
- 响应拦截器只解一次 `APIResponse<T>`，方法返回 `data`；不再出现 `res.data.data` 式的双重解包。
- 错误统一成 `{ status, message, retryable }`，供 UI toast/重试使用。
- DTO 类型与 `Taye.Shared/DTOs` 手工同步；在 `types/` 中集中维护，接口字段漂移时只改一处。
- 日期发送 ISO 8601（含偏移），不使用无时区的 `yyyy-MM-dd`。

### 6.2 状态与刷新

- `session` store 保存固定 `userId = "Taye"` 和 API 基址；两者构建时固定，设置页只读。
- 记录写操作成功后触发 `dashboard/profile`、`dashboard/tasks`、`dashboard/activities`、`achievement` 刷新。
- 列表筛选/分页状态保存在 `records` store，返回页面时保留。
- 不引入全局事件总线；用 store action 或明确的回调触发刷新。

### 6.3 原生能力封装

`platform/native.ts` 暴露：

```ts
isNative(): boolean
takePhoto(): Promise<PhotoResult | null>
pickPhoto(): Promise<PhotoResult | null>
```

- 原生环境使用 `@capacitor/camera` 的 `getPhoto` / `pickImages`。
- 浏览器环境回退到 `<input type="file" accept="image/*" capture="environment">`。
- 统一返回 `{ webPath, fileName, mimeType }`，表单层不直接依赖 Capacitor 类型。
- Android 上相机通过系统 Camera Intent 完成；需处理 `appRestoredResult`，避免 Activity 被回收后丢失拍照结果。

### 6.4 离线与缓存

首版：

- 缓存应用壳（Service Worker 可选）和最近一次 profile/tasks/records 到 `localStorage`。
- 启动时先展示缓存，再后台刷新；网络失败显示“离线/连接失败”横幅。
- 不做离线新增/编辑队列，避免与后端任务/成就重算产生冲突。

后续可选：离线新增队列 + 重试 + 冲突提示，但需单独设计和测试。

## 7. Capacitor Android 设计

### 7.1 依赖

- `@capacitor/core`、`@capacitor/cli`、`@capacitor/android`
- `@capacitor/camera`、`@capacitor/app`、`@capacitor/status-bar`、`@capacitor/splash-screen`、`@capacitor/network`
- 可选：`@capacitor/preferences`（保存 userId 等轻量配置）

### 7.2 配置

`capacitor.config.ts` 关键项：

```ts
{
  appId: 'fun.taye.web',
  appName: "Taye's craft",
  webDir: 'dist',
  android: {
    backgroundColor: '#0f172a',
    allowMixedContent: false,
  },
}
```

- `webDir` 必须指向 Vite 构建输出。
- 生产禁用混合内容；API 使用 HTTPS。
- 配置状态栏、启动屏、应用图标，复用现有 MAUI 资源或重新导出。
- 包名、版本号、签名策略见 §7.4。

### 7.3 权限与原生行为

- 权限：`INTERNET`、`CAMERA`；按 Capacitor Camera 要求补充媒体读取权限。
- 相机：使用系统相机 Intent；不假设内置预览、缩放或镜头切换。
- 返回键：关闭抽屉/图片查看器；在根页面二次确认退出。
- 安全区：处理刘海/手势条；平板横竖屏切换不丢表单。
- 网络：`@capacitor/network` 监听断网/恢复，显示横幅并触发重试。
- 图片：上传使用 `FormData`；显示时用 API origin 拼接 `imagePath`。
- 生产 API 固定走 HTTPS：`kind-knowledge.top` 增加反向代理和证书，APK 使用 `https://kind-knowledge.top/api`；不在 APK 中开启全局明文流量。

### 7.4 包名、签名与升级

- 现有 MAUI 包名：`fun.taye.maui`；新 Web APK 使用 `fun.taye.web`，应用名仍为 `Taye's craft`。
- 接受一次性卸载旧 APK 后安装新 APK；不要求从 MAUI 覆盖升级。
- 新 APK 使用独立的新 keystore 和签名；后续 Web APK 版本之间必须保持同一 keystore，才能覆盖升级。
- keystore、密码、`keystore.properties` 不提交仓库；CI 通过 secrets 注入。
- 版本号沿用语义化版本；每次构建递增 `versionCode`。

### 7.5 构建流程

```bash
# 1. 构建 Web
npm run type-check
npm run build

# 2. 同步到 Android 工程
npx cap sync android

# 3. 构建 APK/AAB（本地或 Android Studio）
npx cap build android
# 或
cd android && ./gradlew assembleDebug
```

- 首次需要 `npx cap add android` 生成原生工程。
- 是否提交 `android/` 工程：建议提交生成后的工程以保证可复现；不提交 keystore、构建产物和本地配置。
- 产物：Debug APK 用于平板冒烟；Release APK/AAB 用于正式安装。

## 8. 部署与 CI

### 8.1 Web

- 继续使用 `.github/workflows/deploy-web.yml`：构建 `dist` 后发布到 WebAPI 的 `wwwroot`。
- 升级 CI Node 到 `22.18+` 或 `24.12+`，与 `package.json` engines 对齐。
- 使用 `npm ci`；统一保留 `package-lock.json`，删除或不再维护 `pnpm-lock.yaml`（需团队确认）。
- `VITE_API_BASE_URL`：Web 同源部署时设为 `/api`，避免跨域和图片路径问题。
- `kind-knowledge.top` 增加 HTTPS 反向代理：Web 静态站点和 `/api` 走同一域名；证书、代理配置和 CORS 允许来源纳入部署任务。
- 保留 SPA fallback；确认刷新 `/records` 等深层路由不会 404。

### 8.2 APK

- 本地构建：开发者机器安装 Android SDK、JDK、Gradle；已有环境已验证 Android 构建可用。
- CI 可选：GitHub Actions 构建 Release APK，签名 secrets 注入，产物上传 artifact。
- API 地址在构建时通过 `VITE_API_BASE_URL=https://kind-knowledge.top/api` 注入；不要让用户在 APK 内手动输入长 URL。
- 发布前检查：HTTPS 证书、CORS、图片静态路径、API 可达性。

## 9. 测试与验收

### 9.1 自动化

- 后端：现有 `dotnet test Taye.WebAPI.Tests/Taye.WebAPI.Tests.csproj`，保持 12/12。
- 前端：新增 Vitest + Vue Test Utils，覆盖 API 解包、日期/图片 URL、表单校验、筛选 store。
- E2E：Playwright 覆盖 Dashboard 加载、记录新增、编辑、删除、筛选、成就页。
- 构建门禁：`npm run type-check`、`npm run build`、`npm run lint`、APK `assembleDebug`。

### 9.2 Android 平板冒烟清单

- 目标平板为 Android 10+ 且 System WebView 可更新；冷启动、横屏/竖屏切换、返回键。
- 拍照、相册选择、预览、清除、重拍。
- 上传成功、5MB 超限拒绝、非图片文件拒绝。
- 记录新增/编辑/删除后，Dashboard、任务、成就同步刷新。
- 筛选、分页/加载更多、图片查看。
- 断网/恢复、API 超时、重复提交。
- 覆盖安装/升级（签名一致时）。
- 大字体/触控目标/安全区。

### 9.3 功能对齐验收

| MAUI 能力 | Web/APK 验收 |
| --- | --- |
| 统计 | 显示余额、消费、可玩分钟，数值与 API 一致 |
| 新增记录 | 时间/类型/模板/星数/备注/照片，提交成功 |
| 照片 | 拍照和相册都可用，预览/清除/上传 |
| 列表 | 类型/日期筛选、分页、空状态 |
| 删除 | 二次确认，删除后列表/统计/成就刷新 |
| 图片预览 | 点击缩略图全屏查看 |
| 编辑 | Web 新增能力，PUT 后数据正确 |
| 成就 | 完整成就页，进度/分类正确 |

## 10. 实施阶段

### 阶段 0：工具链与基线

- 升级 Node，清理 `node_modules`，修复 `rolldown` 原生依赖。
- 让 `npm run type-check`、`npm run build`、`npm run lint` 通过。
- 统一包管理器锁文件。

### 阶段 1：Web 功能对齐

- 重构 API 层和类型。
- 新增记录表单/照片组件/列表/编辑/删除。
- 完成成就页、设置页、导航和响应式布局。
- 修正头像、等级、图片 URL、日期时区。

### 阶段 2：Capacitor 原生壳

- 生成 Android 工程，配置应用信息、权限、启动屏、状态栏。
- 接入 Camera/App/StatusBar/Network 插件。
- 处理返回键、安全区、`appRestoredResult`。
- 产出可安装 Debug APK，在平板上完成首轮冒烟。

### 阶段 3：加固与发布

- HTTPS、CORS、API 地址、图片路径。
- 可选家庭 PIN/访问控制。
- CI 构建 APK、签名管理、版本号。
- 完成自动化测试和文档更新。

### 阶段 4：切换与回退

- 与 MAUI 并行验证一个版本；保留 MAUI 代码和旧 APK 作为回退。
- 功能对齐、平板验收通过后停止维护 MAUI。
- 若出现阻塞问题，回退到 MAUI APK；后端数据不受影响。

## 11. 风险与待确认项

| 风险/决策 | 影响 | 默认处理 |
| --- | --- | --- |
| 新 APK 与旧 MAUI 包名/签名不同 | 不能覆盖升级 | 已确认接受卸载旧 APK；新包名 `fun.taye.web` |
| API 目前为 HTTP | Android 9+ 默认阻止明文请求 | 为 `kind-knowledge.top` 配置 HTTPS 反向代理；APK 只走 HTTPS |
| 无鉴权、CORS 全开放 | 公网暴露可被任意写入 | 家庭内使用；公网前加 PIN/token |
| Node/Vite 构建失败 | 阻塞 Web 和 APK | 升级到 Node 22.18+ 或 24.12+ 并重装依赖 |
| 老平板 WebView 过旧 | SPA 可能白屏 | 基线为 Android 10+ 且 WebView 可更新；实施前在目标平板核对 Chrome/WebView 版本 |
| 相机 Activity 被回收 | 拍照结果可能丢失 | 监听 `appRestoredResult`，恢复表单 |
| DTO 手工同步 | 字段漂移 | 集中类型 + 接口契约测试 |
| 离线写入复杂度 | 任务/成就重算冲突 | 首版只读缓存，不做离线写入 |
| 视觉改造范围 | 可能膨胀 | 以 `taye-web` 现有风格为准，不重做设计系统 |

## 12. 交付物

- 本文档：迁移设计。
- 后续实施计划：按阶段拆分的任务清单和验收标准。
- 前端代码：`taye-web` 扩展。
- Android 工程：Capacitor 生成并配置。
- 构建脚本/CI：Web + APK。
- 文档更新：`AGENTS.md`、`docs/ARCHITECTURE.md`、`docs/DEVELOPMENT.md`、`docs/API.md`（如接口调用方式变化）。
