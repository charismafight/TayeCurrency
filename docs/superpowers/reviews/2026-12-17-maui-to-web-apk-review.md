# Taye’s Craft｜MAUI 迁移至 Web 与 Android APK 方案评审

2026-12-17　·　评审基线 `97f848a`　·　[已确认设计](../specs/2026-12-16-maui-to-web-apk-design.md)　·　[16 项实施计划](../plans/2026-12-16-maui-to-web-apk.md)

**建议保留 Vue 3 + Capacitor，调整交付顺序。** 首个里程碑定为在目标平板上完成一次真实记账。打开记录页，选到奖励模板，拍照，上传，看到余额和照片，断网后能核对是否已保存。把这条流程安排到成就页、设置页和缓存之前。

沿用已确认的单孩子、固定 `Taye`、APK 新增必带照片、桌面 Web 照片可选、新包名和独立签名。首版建议维持已有后端接口。以下单独标明需要扩大后端范围的选项。

## 一、先处理四个会影响记账和发布的问题

### 1. 防止失败提示导致重复记账　·　任务 2、7、13

[创建记录](../../../Taye.WebAPI/Controllers/StarRecordsController.cs#L263)先保存流水，再刷新任务、重算成就。后两步抛异常时接口会返回 500。用项目的 SQLite 内存库直接调用控制器，在任务刷新处模拟抛异常，第一次返回 500，数据库已有 1 条记录。再次提交相同内容返回 201，数据库有 2 条。禁用重复点击只能挡住连点。

- 首版在网络恢复时**只自动重试读取请求**。新增遇到超时、断连或 5xx 时保留表单并显示“保存结果待确认”，按填写的业务日期查询相近流水，支持打开详情核对。补录不能只查今天。允许用户核对后再决定是否重提，避免仅凭相同原因、星数就合并两次真实行为。刷新数据失败与保存失败分别提示。
- **如果要保证同一次提交只记一笔**，单独评估服务端幂等键、唯一约束和事务。每次新操作产生独立请求 ID，重试复用原 ID。一起设计任务、成就失败后的补偿，以及数据库回滚时的图片清理。这超出当前前端迁移范围。单靠前端不能保证恰好写入一次。

### 2. 拆开模板、手工流水和系统奖励　·　任务 2、5、7、8、9

| 场景 | 当前代码和内存库实测 | 建议写入验收条件 |
| --- | --- | --- |
| 奖励模板 | `templates?type=Gain` 返回 0 条，`Reward` 返回 14 条 | 选“奖励”查询 `Reward` 或 `templates/reward`，提交记录时发送 `Gain` |
| 花费和惩罚 | 4 个花费模板、6 个惩罚模板，默认星数为负数 | 回填和编辑时显示绝对值，提交时按类型恢复符号。校验整数和范围，超限提示，避免静默改值 |
| 系统发奖 | 每日任务、成就产生 `Reward`。写入 DTO 只接受 `Gain / Spend / Punish` | 读模型包含 `Reward`。建议单列“系统奖励”并设为只读，避免误删已经发放的奖励 |
| 筛选 | 各有 1 条 `Gain` 和 `Reward` 时，分页按任一类型查到 1 条，动态的 `reward` 查到 2 条 | 记录管理分“手动奖励”和“系统奖励”，动态保留“全部奖励”。如需合并分页，单独扩展服务端筛选 |
| 统计 | 同周样本为手动 +20、花费 −5、惩罚 −2、系统 +1。余额 14，可玩 70 分钟。统计接口的总扣减和周扣减都为 7，资料卡的周花费为 5、周惩罚为 2 | `totalSpend` 标“累计扣减（含惩罚）”，`weeklySpent` 标“本周花费”。不要从余额重复扣除惩罚 |

核对依据见[模板查询](../../../Taye.WebAPI/Services/ReasonTemplateService.cs#L55)、[模板种子](../../../Taye.WebAPI/Data/AppDbContext.cs#L103)、[写入 DTO](../../../Taye.Shared/DTOs/CreateUpdateStarRecordDto.cs#L17)、[全勤奖励](../../../Taye.WebAPI/Services/TaskService.cs#L145)、[成就奖励](../../../Taye.WebAPI/Services/AchievementService.cs#L136)、[分页精确筛选](../../../Taye.WebAPI/Controllers/StarRecordsController.cs#L124)、[累计扣减](../../../Taye.WebAPI/Controllers/StarRecordsController.cs#L484)和[资料卡周统计](../../../Taye.WebAPI/Controllers/DashboardController.cs#L79)。

任务、成就根据原因文字匹配。平板快速录入可以展示常用模板短标题，提交时保留模板原文。先用“吃饭光盘”连续记录两次，验收任务从 0/2 到 2/2，同时验证重复记账保护不会拦住正常的第二次记录。

### 3. Web 与 APK 分别构建，先验证安卓工程　·　任务 1、12、14

| 临时环境试验 | 结果和建议 |
| --- | --- |
| 原工作区 Node 22.11.0 | `npm run type-check` 通过，`npm run build` 报 Node 版本过低、缺少 Windows Rolldown 绑定 |
| Node 24.24.0、npm 11.21.3 干净副本 | 直接 `npm ci` 失败，锁文件缺少两个 `@vueuse` 依赖等。仅在副本执行 `npm install --package-lock-only`，之后 `npm ci` 和 Web 构建通过。将干净安装加入任务 1，保留原锁文件做增量修正 |
| Capacitor CLI 9.2.0 | 按任务 12 的顺序先执行 `cap add android` 报缺少 `appId`。先写 `capacitor.config.ts` 或执行 `cap init`，再添加平台即可。生成工程使用 Java 21、compileSdk 37，当前 SDK 目录最高为 36，当前终端未找到 `java` |
| 两种构建 | 当前生产环境文件指向 HTTP。任务 12 和 14 的 APK 命令均未显式选择安卓地址。Web 改成相对 `/api` 后，沿用这份产物也会让 APK 请求本地 WebView。需要单独配置 Android 模式 |

建议项目与 CI 统一使用测试通过的 Node 24 补丁版本。Capacitor 9 要求 Node 24+，方案中的 jsdom 31.3.0 在 Node 24 系列要求至少 24.15.0。参见 [Capacitor 9 环境](https://capacitorjs.com/docs/updating/9-0)、[jsdom 包声明](https://raw.githubusercontent.com/jsdom/jsdom/main/package.json)和 [npm ci](https://docs.npmjs.com/cli/v11/commands/npm-ci/)。

建议在 `package.json` 增加独立脚本，Debug 和 Release 复用它。

```json
{
  "build:android": "npm run type-check && vite build --mode android"
}
```

Web 使用同源 `/api`。安卓模式只接受带 `/api` 的完整 HTTPS 地址，缺失、相对路径或 HTTP 在构建时直接失败。再执行 `npx cap sync android` 和对应的 Gradle 任务。检查 CI 环境变量是否覆盖模式文件。参见 [Vite 环境变量优先级](https://vite.dev/guide/env-and-mode)和 [Capacitor 初始化流程](https://capacitorjs.com/docs/getting-started)。

实测用当前 `run-p` 包装的 `npm run build -- --mode android` 会把 `android` 当入口目录。上面的独立脚本构建通过，使用无效测试域名验证了同步后安卓资源内含预期地址，入口 HTML 哈希一致。此验证未执行 Gradle 或真机安装。

### 4. 把访问控制和已部署版本核对提前到试用前　·　任务 12、14、16

- 评审基线 `97f848a` 与合并前的远端版本 `5c4c215` 在 `levelNumber`、图片路径和新增记录日期的处理上存在差异。Git 提交记录无法证明生产环境已更新。试用前核对部署提交、[已有迁移](../../DEVELOPMENT.md#L80)、历史照片和跨日补录结果。生产流程不会自动应用 `FixMultiUserTaskCompletionIndex`。如果尚未应用，先备份并检查时间列转换和历史用户回填。
- [服务启动配置](../../../Taye.WebAPI/Program.cs#L9)允许所有来源，照片由静态文件中间件提供。[详情](../../../Taye.WebAPI/Controllers/StarRecordsController.cs#L180)、[更新](../../../Taye.WebAPI/Controllers/StarRecordsController.cs#L307)和[删除](../../../Taye.WebAPI/Controllers/StarRecordsController.cs#L394)按 ID 查找，更新还会写入请求中的用户 ID。固定 `Taye`、隐藏按钮、前端 PIN 均不能提供服务端访问控制。参见 [Microsoft CORS 说明](https://learn.microsoft.com/en-us/aspnet/core/security/cors)和 [OWASP REST 访问控制建议](https://cheatsheetseries.owasp.org/cheatsheets/REST_Security_Cheat_Sheet.html#access-control)。
- **家庭试用**建议只通过受控私网或 VPN 访问。需要公网使用时，先在网关或服务端鉴权，同时覆盖 `/api/`、`/star-images/` 和源站直连端口。避免在 Web 包或 APK 内写入共享密钥。只允许所需来源，按实际配置验证安卓来源、预检、读图、上传、编辑和删除。Capacitor 的默认安卓来源为 [`https://localhost`](https://capacitorjs.com/docs/config)。如用请求头鉴权，单独设计图片加载方式，普通 `<img>` 不经过 Axios 拦截器。
- Web 和 API 的工作流共用远端临时目录，[Web 部署](../../../.github/workflows/deploy-web.yml#L62)会清理整个目录，[API 部署](../../../.github/workflows/deploy-api.yml#L55)可能正在解包。用各自的工作流名和运行 ID 隔离临时目录，串行切换服务。前端发布要保留 `wwwroot/star-images`，别将上传照片随静态资源一起清理。

## 二、让平板录入可靠　·　任务 6、7、13

1. **拍照和选图建议改用 `takePhoto` 和 `chooseFromGallery`。** 计划里的 `getPhoto` 仍可用，插件已将其标记为弃用。相册只接受单张图片，分别处理 `webPath` 与 `results[0]`。系统相机且不开启保存到相册时，按插件要求最小化权限。浏览器的拍照入口可以使用 `capture`，相册入口去掉它。参见 [Camera API](https://capacitorjs.com/docs/apis/camera)。
2. **调用相机前保存草稿，防止系统回收进程后丢失输入。** 短暂保存草稿 ID、创建或编辑模式、记录 ID、时间和表单内容。应用启动时统一监听 [`appRestoredResult`](https://capacitorjs.com/docs/apis/app)，校验插件、方法、成功状态和待恢复草稿，恢复到原页面后再绑定照片。只在抽屉打开时注册监听无法覆盖冷启动。保存、放弃或过期后清理草稿，避免长期保存儿童照片和备注。
3. **APK 应能编辑桌面端创建的无图记录。** 任务 7 现有条件会阻止这种编辑。校验条件改为 `native && mode === 'create' && !photo`。编辑时保留原图，无新图时省略 `ImageFile`。表单记录 ID 和模式独立于图片状态。
4. **前端、反向代理和 API 需要一起验证上传限制。** [后端](../../../Taye.WebAPI/Services/FileUploadService.cs#L15)按扩展名、文件头和 5 MiB 上限校验。仅用 `image/*` 会放行 WebP、HEIC 等不受支持的格式。能解码的超大照片可先缩小转 JPEG，校正方向并清除定位信息，再检查实际大小。不能转换时提示改选。Nginx [默认请求体上限为 1 MiB](https://nginx.org/en/docs/http/ngx_http_core_module.html#client_max_body_size)，建议上传路由设为 6 MiB 给 multipart 留余量，后端继续限制单文件 5 MiB。图片路径独立于 SPA 回退，缺图返回 404。
5. **返回键优先关闭当前浮层。** 按预览、弹窗、抽屉、页面历史、根页退出确认的顺序处理。有未保存内容先确认。任务 13 直接后退或退出会丢失输入。验收还应覆盖旋转、软键盘遮挡、拍照取消和冷启动时已经离线。

## 三、减少返工和首屏开销

| 优先级 | 补充到原计划 | 验收方式 |
| --- | --- | --- |
| 高 | 任务 2 拆分 API 时同步改动四个 `dashboardApi` 导入方并补齐 `levelNumber` 初始状态。任务 4 增加路由时同步提供可编译的页面 | 每次提交都可独立完成类型检查和构建。错误处理兼容业务响应、[ASP.NET Core 字段校验错误](https://learn.microsoft.com/en-us/aspnet/core/web-api/#automatic-http-400-responses)、网关 413 和非 JSON 响应 |
| 高 | 任务 8、9、10 统一管理写入后的刷新。当前[首页](../../../taye-web/src/views/DashboardView.vue#L87)只主动加载资料和任务，时间线、成就墙、合成台各自加载 | 保存、编辑、删除后刷新当前可见数据，其他模块标记过期，下次展示时加载。消费后合成台可兑换状态也要更新，避免重复请求。补一个跨 UTC+8 零点恢复前台的用例 |
| 中 | 任务 5 筛选变更时丢弃旧请求结果。只在成功时推进页码，按 `hasNextPage` 判断后续页 | 快速从奖励切到惩罚，迟到的旧响应不能覆盖结果。翻页失败后重试同一页，不重复追加 |
| 中 | 任务 11 把最近记录持久化降为可选。首版优先保留拍照中的短期草稿。缓存键按应用、环境和用户分组 | 清缓存只清理应用自己的键，避免 `localStorage.clear()`。离线时提示最后同步时间，不显示误导性的零余额 |
| 中 | 任务 4 配合路由懒加载，改为按需注册 Naive UI | 基于[现有入口](../../../taye-web/src/main.ts#L4)和相同页面，临时副本只更换为实际使用的 7 个组件，入口 JS 从 **1,470.39 kB 降到 378.81 kB**，gzip 从 406.76 kB 降到 120.59 kB。构建通过，尚未测真机启动耗时。后续新增表单、弹窗组件要同步注册 |

工具链可以简化。固定用户、基址和版本可用只读配置，不必专门建一个可变会话仓库。保留 Pinia 管理记录和刷新状态。APK 已内置页面，首版可以暂缓 Service Worker、离线写入队列和完整历史缓存。

## 四、建议调整的交付顺序

| 阶段 | 对应任务 | 完成标志 |
| --- | --- | --- |
| A　能装、能连 | 1，提前做 12 和 14 的构建、HTTPS 部分 | 干净安装依赖成功，Web 正常，Debug APK 能在目标平板冷启动，能访问受控测试 API 和历史图片 |
| B　能可靠记一笔 | 2、3，4 至 8 的必要部分，提前做 13 的相机恢复 | 桌面无图新增、APK 拍照新增、无图旧记录编辑和失败核对都通过 |
| C　完整替代日常操作 | 补齐 4 至 9、13，穿插 15 | 筛选、分页、预览、软删除、余额、任务、合成台和成就刷新通过。平板横竖屏可用 |
| D　发布与回退 | 10、11、14 至 16 | 正式签名、同签升级、受控访问和回退均在目标设备验证，再结束 MAUI 并行期 |

### 测试样例需同步修正

- 任务 4 的独立 Vitest 配置要共享 `__APP_VERSION__`。任务 5 在 `vi.mock` 中引用外部变量时按 [Vitest 的提升规则](https://vitest.dev/api/vi#vi-mock)使用 `vi.hoisted`。分页样例可改成每页 1 条、总数 3，第二页后仍有下一页。原样例每页 20 条、总数 3，第一页后已经没有下一页。
- 任务 6 模拟照片时也要模拟读取文件的步骤，统一 `.jpg` 和 `.jpeg` 命名预期。任务 7、8 补齐实际组件测试、编辑入口和保存后刷新断言。
- 任务 15 除固定 mock 外，至少有一条使用隔离测试后端和可写测试数据的流程，覆盖 multipart 新增、回读、编辑、删除、图片预览、模板查询和统计。固定响应无法证明写入成功。现有 [DashboardAndAchievementTests](../../../Taye.WebAPI.Tests/DashboardAndAchievementTests.cs#L15)验证了惩罚筛选，未直接断言 `weeklySpent`。补上“花费 5、惩罚 2”的断言。
- Web 和 APK 发布共用只检查、不自动修复的 lint、单元测试、类型检查和构建步骤。当前 `npm run lint` 会修改文件。端到端冒烟应在发布前运行。

### 签名、验收和回退清单

- [ ] Debug 可用 `.debug` 后缀，正式包保持 `fun.taye.web`，与 `fun.taye.maui` 并装验证。使用可辨别的名称或图标。参见 [Android 构建变体](https://developer.android.com/build/build-variants)。
- [ ] 正式环境缺少签名材料时直接停止。忽略 `*.jks`、`*.keystore` 和本地签名配置，安全备份签名私钥。仅发布通过 [`apksigner verify --verbose --print-certs`](https://developer.android.com/tools/apksigner) 且证书指纹与预期一致的 APK。
- [ ] 正式包采用相同签名，`versionCode` 递增，`versionName` 与应用展示版本一致。真机从第一版正式包覆盖到第二版。参见 [Android 签名](https://developer.android.com/studio/publish/app-signing)和[版本号](https://developer.android.com/studio/publish/versioning)。
- [ ] 通过实际反代上传 2 MiB、接近 5 MiB 的合法图片，确认超限和不支持的格式提示明确。未授权访问 API 和照片均受限，缺图不返回网页。
- [ ] 在真机上启动相机后模拟应用进程被系统回收，验证重新启动后能恢复草稿，选图取消后仍可录入，弱网超时不自动重提。确认编辑不换图时原图仍在，软删除后列表和余额同步。
- [ ] 回退方案要覆盖服务地址。旧 [MAUI 客户端](../../../Taye.MAUI/App.xaml.cs#L7)写死了旧 HTTP 端口，关闭此端口后，保留安装包也可能无法连通。先验证受控网络下可用的旧客户端，或准备可用的 HTTPS Web 记录页作为备用入口。切勿为回退重新向公网开放明文端口。

## 验证范围

本次运行了仓库原有后端测试，12/12 通过。补充试验使用隔离的 SQLite 内存库和临时前端工程，验证了模板、筛选、统计、提交后异常、依赖安装、构建体积、Capacitor 建工程和资源同步。试验期间未修改仓库中的应用代码，未访问生产数据、签名发布或执行真机验收。线上版本、证书、反代和设备兼容性仍需在部署环境确认。
