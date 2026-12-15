# MAUI 迁移为 Web + Android APK 实施计划

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 把 `taye-web` 扩展为功能完整的 Vue SPA，并用 Capacitor 打包成可安装到 Android 平板的 APK，覆盖并改进现有 MAUI 的记录、照片、任务、成就和 Dashboard 能力。

**Architecture:** 单一 Vue 3 + Vite 前端同时服务浏览器与 Capacitor Android WebView；后端 `Taye.WebAPI` 保持不变，Web 走同源 `/api`，APK 走 `https://kind-knowledge.top/api`。前端按 `services`（API）、`stores`（会话/记录状态）、`platform`（原生能力）、`components`（展示与表单）分层。

**Tech Stack:** Vue 3.5, TypeScript 6, Vite 8, Naive UI 2.44, Pinia 3, Axios 1.18, Vitest 5, Vue Test Utils 2, Playwright 1.66, Capacitor 9.2。

**Spec:** `docs/superpowers/specs/2026-12-16-maui-to-web-apk-design.md`

## Global Constraints

- 只改 `taye-web/` 与必要的部署/文档文件；不改 `Taye.WebAPI`、`Taye.Shared`、数据库模型或迁移。
- 视觉沿用 `taye-web` 现有暗色 Minecraft 风格；不引入第二套设计系统，不重做现有 Dashboard 视觉。
- 用户固定为 `Taye`（`USER_ID = 'Taye'`）；设置页只读展示，不做账号切换。
- 记录类型只允许 `Gain` / `Spend` / `Punish`；UI 输入正数，提交时 `Gain` 为正、`Spend`/`Punish` 为负。
- APK/原生端新增记录必须带照片；桌面浏览器允许不带照片；编辑时未重选照片保留原图。
- Web API 基址 `/api`；APK API 基址 `https://kind-knowledge.top/api`；生产不允许全局明文 HTTP。
- Android 基线为 Android 10+，System WebView 可更新；新包名 `fun.taye.web`，接受卸载旧 `fun.taye.maui` 后安装。
- Node 使用 24 LTS（最低满足 `^22.18.0 || >=24.12.0`）；包管理器统一为 npm，保留 `package-lock.json`，删除 `pnpm-lock.yaml`。
- 以下 npm 命令默认在 `taye-web/` 目录执行；提交前必须通过 `npm run type-check`、`npm run lint`、`npm test`、`npm run build`。
- 不提交 `node_modules/`、`dist/`、keystore、`keystore.properties`、`android/local.properties`、Gradle 构建产物。
- 每个任务完成即提交；不要把多个任务的改动混进一个提交。

## Review Focus

以下是最容易被实现者忽略、但会直接影响用户的行为；每个都由对应任务的测试固定：

1. **星数符号**：用户输入“消费 50”时，后端必须收到 `-50`，列表显示 `-50`，统计的消费为 `50`。
2. **照片强制规则**：原生端新增无照片必须被阻止；桌面 Web 新增无照片必须成功；编辑保留原图时不能被判为缺照片。
3. **APK 图片地址**：`/star-images/...` 在 APK 中必须解析到 API 域名，不能落到 Capacitor 本地 origin。
4. **业务日期边界**：UTC `16:30` 的记录在 UTC+8 属于次日，筛选和展示都必须按 UTC+8 计算。
5. **消费/惩罚区分**：`Punish` 不能计入 `weeklySpent`，筛选“惩罚”不能返回普通消费；前端筛选映射和显示由 Task 8/9 覆盖，后端区分由现有 `DashboardAndAchievementTests` 保持覆盖。

---

## 文件结构

```text
taye-web/
  capacitor.config.ts
  playwright.config.ts
  vitest.config.ts
  .nvmrc
  src/
    config.ts
    types/api.ts
    types/records.ts
    types/dashboard.ts
    services/api.ts
    services/records.ts
    services/dashboard.ts
    services/achievements.ts
    stores/session.ts
    stores/records.ts
    utils/businessTime.ts
    utils/imageUrl.ts
    platform/native.ts
    components/app/AppShell.vue
    components/app/NetworkBanner.vue
    components/dashboard/StatsStrip.vue
    components/dashboard/AchievementCard.vue
    components/dashboard/AchievementGrid.vue
    components/records/PhotoInput.vue
    components/records/RecordFormDrawer.vue
    components/records/RecordFilters.vue
    components/records/RecordCard.vue
    components/records/ImageViewer.vue
    components/records/recordForm.ts
    views/DashboardView.vue
    views/RecordsView.vue
    views/AchievementsView.vue
    views/SettingsView.vue
  src/**/__tests__/*.spec.ts
  e2e/*.spec.ts
  public/avatar/taye.svg
  android/                         # 由 Capacitor 生成并提交
```

---

### Task 1: 工具链与测试基线

**Files:**
- Create: `taye-web/.nvmrc`, `taye-web/vitest.config.ts`, `taye-web/src/test/smoke.spec.ts`
- Modify: `taye-web/package.json`, `taye-web/package-lock.json`, `taye-web/tsconfig.app.json`
- Delete: `taye-web/pnpm-lock.yaml`

**Interfaces:**
- Produces: `npm test`、`npm run test:watch`、`npm run type-check`、`npm run build` 可用；Vitest 使用 `jsdom`。

- [ ] **Step 1: 确认 Node 版本**

Run: `node -v`
Expected: `v24.12.0` 或更高。若低于要求，先安装 Node 24 LTS；不要用 Node 22.11 继续。

- [ ] **Step 2: 清理旧锁文件和依赖**

Run:
```bash
rm -f pnpm-lock.yaml
rm -rf node_modules
npm install
```
Expected: 生成/更新 `package-lock.json`，`node_modules` 中存在 `@rolldown/binding-win32-x64-msvc`。

- [ ] **Step 3: 写失败的测试**

Create `src/test/smoke.spec.ts`:
```ts
import { describe, expect, it } from 'vitest'

describe('test harness', () => {
  it('runs in jsdom', () => {
    expect(typeof window).toBe('object')
  })
})
```

- [ ] **Step 4: 运行测试，确认基线失败**

Run: `npm test`
Expected: FAIL，提示 `vitest` 未安装或脚本不存在。

- [ ] **Step 5: 安装并配置 Vitest**

Run:
```bash
npm install -D vitest@5.1.2 @vue/test-utils@2.6.0 jsdom@31.3.0
```
Modify `package.json` scripts:
```json
"test": "vitest run",
"test:watch": "vitest"
```
Create `vitest.config.ts`:
```ts
import { fileURLToPath, URL } from 'node:url'
import { defineConfig } from 'vitest/config'
import vue from '@vitejs/plugin-vue'

export default defineConfig({
  plugins: [vue()],
  resolve: {
    alias: { '@': fileURLToPath(new URL('./src', import.meta.url)) },
  },
  test: {
    environment: 'jsdom',
    include: ['src/**/*.spec.ts'],
  },
})
```
Create `.nvmrc` 内容 `24`；把 `tsconfig.app.json` 的 `exclude` 改为 `[]`，让测试文件参与类型检查。

- [ ] **Step 6: 运行测试与构建**

Run:
```bash
npm test
npm run type-check
npm run build
```
Expected: 1 个测试通过；type-check 和 build 均退出码 0。

- [ ] **Step 7: 提交**

```bash
git add taye-web/.nvmrc taye-web/package.json taye-web/package-lock.json taye-web/vitest.config.ts taye-web/tsconfig.app.json taye-web/src/test/smoke.spec.ts
git commit -m "chore(web): upgrade toolchain and add vitest baseline"
```

---

### Task 2: API 客户端与类型化服务

**Files:**
- Create: `taye-web/src/config.ts`, `taye-web/src/types/api.ts`, `taye-web/src/types/records.ts`, `taye-web/src/services/api.ts`, `taye-web/src/services/records.ts`, `taye-web/src/services/dashboard.ts`, `taye-web/src/services/achievements.ts`, `taye-web/src/services/__tests__/api.spec.ts`, `taye-web/src/services/__tests__/records.spec.ts`
- Modify: `taye-web/src/types/dashboard.ts`

**Interfaces:**
- Produces:
  - `USER_ID = 'Taye'`
  - `API_BASE_URL: string`
  - `ApiError { status: number; retryable: boolean }`
  - `http.get<T>(url, config?): Promise<T>`
  - `http.post<T>(url, data?, config?): Promise<T>`
  - `http.put<T>(url, data?, config?): Promise<T>`
  - `http.delete<T>(url, config?): Promise<T>`
  - `normalizeStarCount(type: RecordType, value: number): number`
  - `buildRecordFormData(input: RecordFormInput, userId?: string): FormData`
  - `recordsApi.getPaged(query): Promise<PagedResult<StarRecordDto>>`
  - `recordsApi.getTemplates(type?): Promise<Record<string, number>>`
  - `recordsApi.getStatistics(userId?): Promise<StarStatistics>`
  - `recordsApi.create(input): Promise<StarRecordDto>`
  - `recordsApi.update(id, input): Promise<StarRecordDto>`
  - `recordsApi.remove(id): Promise<boolean>`
  - `dashboardApi.getProfile/getTasks/getActivities/getCraftingItems`
  - `achievementsApi.list(): Promise<Achievement[]>`

- [ ] **Step 1: 写失败的测试**

Create `src/services/__tests__/records.spec.ts`:
```ts
import { describe, expect, it } from 'vitest'
import { buildRecordFormData, normalizeStarCount } from '@/services/records'

describe('normalizeStarCount', () => {
  it('keeps Gain positive', () => {
    expect(normalizeStarCount('Gain', 5)).toBe(5)
  })
  it('turns Spend and Punish into negative values', () => {
    expect(normalizeStarCount('Spend', 50)).toBe(-50)
    expect(normalizeStarCount('Punish', 3)).toBe(-3)
  })
  it('does not double-negate signed input', () => {
    expect(normalizeStarCount('Spend', -50)).toBe(-50)
  })
})

describe('buildRecordFormData', () => {
  it('sends signed star count and fixed user', () => {
    const form = buildRecordFormData({
      date: '2026-12-16T20:00:00+08:00',
      type: 'Spend',
      reason: '零食',
      starCount: 50,
      notes: null,
      photo: null,
    })
    expect(form.get('StarCount')).toBe('-50')
    expect(form.get('UserId')).toBe('Taye')
    expect(form.get('ImageFile')).toBeNull()
  })

  it('appends the photo when present', () => {
    const file = new File(['x'], 'photo.jpg', { type: 'image/jpeg' })
    const form = buildRecordFormData({
      date: '2026-12-16T20:00:00+08:00',
      type: 'Gain',
      reason: '阅读',
      starCount: 2,
      photo: file,
    })
    expect(form.get('ImageFile')).toBe(file)
  })
})
```

Create `src/services/__tests__/api.spec.ts`:
```ts
import { describe, expect, it } from 'vitest'
import { ApiError, unwrapApiResponse } from '@/services/api'

describe('unwrapApiResponse', () => {
  it('returns data from a successful envelope', () => {
    expect(unwrapApiResponse({ success: true, message: null, data: { id: 1 } })).toEqual({ id: 1 })
  })
  it('throws ApiError for a failed envelope', () => {
    expect(() => unwrapApiResponse({ success: false, message: '坏请求', data: null }))
      .toThrowError(ApiError)
  })
})
```

- [ ] **Step 2: 运行测试，确认失败**

Run: `npm test -- src/services/__tests__/api.spec.ts src/services/__tests__/records.spec.ts`
Expected: FAIL，模块不存在。

- [ ] **Step 3: 实现常量、类型和 API 客户端**

`src/config.ts`:
```ts
export const USER_ID = 'Taye'
export const DEFAULT_API_BASE_URL = '/api'
export const API_BASE_URL = (import.meta.env.VITE_API_BASE_URL || DEFAULT_API_BASE_URL).replace(/\/+$/, '')
```
`src/types/api.ts` 定义 `APIResponse<T>`、`PagedResult<T>`。
`src/types/records.ts` 定义 `RecordType`、`StarRecordDto`、`RecordFormInput`、`RecordFilters`、`StarStatistics`；`RecordFormInput` 的 `photo` 类型是 `File | null`。
`src/types/dashboard.ts` 给 `HeroProfileData` 增加 `levelNumber: number`。
`src/services/api.ts`：
```ts
import axios, { type AxiosRequestConfig } from 'axios'
import type { APIResponse } from '@/types/api'
import { API_BASE_URL } from '@/config'

export class ApiError extends Error {
  constructor(message: string, public status: number, public retryable: boolean) {
    super(message)
    this.name = 'ApiError'
  }
}

export function unwrapApiResponse<T>(body: APIResponse<T>, status = 200): T {
  if (!body.success) throw new ApiError(body.message ?? '请求失败', status, status >= 500)
  return body.data
}

const apiClient = axios.create({ baseURL: API_BASE_URL, timeout: 15000 })
apiClient.interceptors.response.use(
  (response) => unwrapApiResponse(response.data, response.status),
  (error) => {
    const status = error.response?.status ?? 0
    const message = error.response?.data?.message ?? error.message ?? '网络错误'
    return Promise.reject(new ApiError(message, status, status === 0 || status >= 500))
  },
)

export const http = {
  get: <T>(url: string, config?: AxiosRequestConfig) => apiClient.get(url, config) as Promise<T>,
  post: <T>(url: string, data?: unknown, config?: AxiosRequestConfig) => apiClient.post(url, data, config) as Promise<T>,
  put: <T>(url: string, data?: unknown, config?: AxiosRequestConfig) => apiClient.put(url, data, config) as Promise<T>,
  delete: <T>(url: string, config?: AxiosRequestConfig) => apiClient.delete(url, config) as Promise<T>,
}
```
`src/services/records.ts` 实现 `normalizeStarCount`、`buildRecordFormData`、`recordsApi`。`normalizeStarCount` 先取绝对值，限制在 1..1000，再按类型加符号。`buildRecordFormData` 依次 append `Date`、`StarCount`、`Reason`、`Type`、`Notes`（有值才加）、`UserId`、`ImageFile`（有值才加）。
`src/services/dashboard.ts` 用 `http` 封装现有四个 Dashboard 接口和成就接口；路径保持 `/dashboard/...`、`/achievement`。
`src/services/achievements.ts` 导出 `list()`，内部调用 `/achievement`。

- [ ] **Step 4: 运行测试，确认通过**

Run: `npm test -- src/services/__tests__/api.spec.ts src/services/__tests__/records.spec.ts`
Expected: PASS。

- [ ] **Step 5: 提交**

```bash
git add taye-web/src/config.ts taye-web/src/types taye-web/src/services
git commit -m "feat(web): add typed api client and record services"
```

---

### Task 3: 业务时间与图片地址工具

**Files:**
- Create: `taye-web/src/utils/businessTime.ts`, `taye-web/src/utils/imageUrl.ts`, `taye-web/src/utils/__tests__/businessTime.spec.ts`, `taye-web/src/utils/__tests__/imageUrl.spec.ts`

**Interfaces:**
- Produces:
  - `formatBusinessDateTime(iso: string | Date): string`
  - `businessDateKey(iso: string | Date): string`
  - `toBusinessDayStartIso(date: string): string`
  - `toBusinessDayEndIso(date: string): string`
  - `resolveImageUrl(path: string | null | undefined): string | null`

- [ ] **Step 1: 写失败的测试**

```ts
import { describe, expect, it } from 'vitest'
import { businessDateKey, formatBusinessDateTime, toBusinessDayEndIso, toBusinessDayStartIso } from '@/utils/businessTime'

describe('businessTime', () => {
  it('formats UTC in UTC+8', () => {
    expect(formatBusinessDateTime('2026-06-27T15:30:00Z')).toBe('2026-06-27 23:30:00')
  })
  it('changes date at UTC+8 midnight', () => {
    expect(businessDateKey('2026-06-27T16:30:00Z')).toBe('2026-06-28')
  })
  it('converts a local date to exact day bounds', () => {
    expect(toBusinessDayStartIso('2026-06-28')).toBe('2026-06-27T16:00:00.000Z')
    expect(toBusinessDayEndIso('2026-06-28')).toBe('2026-06-28T15:59:59.999Z')
  })
})
```
```ts
import { describe, expect, it } from 'vitest'
import { resolveImageUrl } from '@/utils/imageUrl'

describe('resolveImageUrl', () => {
  it('keeps same-origin image paths for web', () => {
    expect(resolveImageUrl('/star-images/a.jpg')).toBe('/star-images/a.jpg')
  })
  it('uses the API origin for absolute bases', () => {
    expect(resolveImageUrl('/star-images/a.jpg', 'https://kind-knowledge.top/api'))
      .toBe('https://kind-knowledge.top/star-images/a.jpg')
  })
  it('passes through absolute image URLs', () => {
    expect(resolveImageUrl('https://cdn.example/a.jpg')).toBe('https://cdn.example/a.jpg')
  })
})
```

- [ ] **Step 2: 运行测试，确认失败**

Run: `npm test -- src/utils/__tests__`
Expected: FAIL，模块不存在。

- [ ] **Step 3: 实现工具**

`businessTime.ts` 固定使用 UTC+8（`+08:00`），不要依赖浏览器本地时区。`formatBusinessDateTime` 通过加 8 小时后用 UTC getter 格式化；`businessDateKey` 同理；日期边界用 `new Date(`${date}T00:00:00+08:00`)` 和次日减 1ms。
`imageUrl.ts` 的第二个参数默认 `API_BASE_URL`；相对 base 返回 `/${normalized}`，绝对 base 返回 `new URL(API_BASE_URL).origin + '/' + normalized`；已是 `http(s)` 的输入原样返回。统一把反斜杠替换成 `/` 并去掉前导 `/`。

- [ ] **Step 4: 运行测试，确认通过**

Run: `npm test -- src/utils/__tests__`
Expected: PASS。

- [ ] **Step 5: 提交**

```bash
git add taye-web/src/utils
git commit -m "feat(web): add UTC+8 time and image url helpers"
```

---

### Task 4: 应用壳、路由与 Session Store

**Files:**
- Create: `taye-web/src/stores/session.ts`, `taye-web/src/components/app/AppShell.vue`, `taye-web/src/components/app/NetworkBanner.vue`, `taye-web/src/stores/__tests__/session.spec.ts`, `taye-web/src/components/app/__tests__/AppShell.spec.ts`
- Modify: `taye-web/src/App.vue`, `taye-web/src/router/index.ts`, `taye-web/vite.config.ts`, `taye-web/env.d.ts`

**Interfaces:**
- Produces:
  - `useSessionStore()` 返回 `userId: 'Taye'`、`apiBaseUrl`、`appVersion`
  - 路由 `/`、`/records`、`/achievements`、`/settings`
  - `AppShell` 包含桌面侧栏和移动端底部导航
  - `NetworkBanner` 显示离线状态

- [ ] **Step 1: 写失败的测试**

```ts
import { describe, expect, it } from 'vitest'
import { createPinia, setActivePinia } from 'pinia'
import { useSessionStore } from '@/stores/session'

describe('session store', () => {
  it('exposes fixed user and api base', () => {
    setActivePinia(createPinia())
    const session = useSessionStore()
    expect(session.userId).toBe('Taye')
    expect(session.apiBaseUrl).toMatch(/\/api$/)
  })
})
```
`AppShell.spec.ts` 用 `createRouter({ history: createMemoryHistory(), routes })` 挂载，断言出现 `Dashboard`、`记录`、`成就`、`设置` 四个导航项。

- [ ] **Step 2: 运行测试，确认失败**

Run: `npm test -- src/stores/__tests__/session.spec.ts src/components/app/__tests__/AppShell.spec.ts`
Expected: FAIL，模块/组件不存在。

- [ ] **Step 3: 实现 session、版本注入和导航**

`vite.config.ts` 从 `package.json` 读取版本并 `define: { __APP_VERSION__: JSON.stringify(pkg.version) }`；`env.d.ts` 声明 `declare const __APP_VERSION__: string`。
`src/stores/session.ts` 使用 `USER_ID`、`API_BASE_URL`、`__APP_VERSION__`，不把用户 ID 做成可写状态。
`router/index.ts` 增加 `/records` 和 `/settings`，组件使用懒加载。
`AppShell.vue`：桌面 `min-width: 900px` 显示左侧固定导航，移动端显示底部导航；`<router-view />` 放内容区；挂载 `NetworkBanner`。
`App.vue` 改为：
```vue
<template>
  <n-config-provider :theme="darkTheme">
    <n-message-provider>
      <n-dialog-provider>
        <AppShell />
      </n-dialog-provider>
    </n-message-provider>
  </n-config-provider>
</template>
```
`NetworkBanner.vue` 先用 `navigator.onLine` 和 `online`/`offline` 事件，后续任务再接 Capacitor Network。

- [ ] **Step 4: 运行测试，确认通过**

Run: `npm test -- src/stores/__tests__/session.spec.ts src/components/app/__tests__/AppShell.spec.ts`
Expected: PASS。

- [ ] **Step 5: 提交**

```bash
git add taye-web/src/App.vue taye-web/src/router taye-web/src/stores/session.ts taye-web/src/stores/__tests__/session.spec.ts taye-web/src/components/app taye-web/vite.config.ts taye-web/env.d.ts
git commit -m "feat(web): add app shell navigation and session state"
```

---

### Task 5: 记录列表 Store

**Files:**
- Create: `taye-web/src/stores/records.ts`, `taye-web/src/stores/__tests__/records.spec.ts`

**Interfaces:**
- Produces:
  - `useRecordsStore()` 返回 `items`、`filters`、`page`、`pageSize`、`totalCount`、`loading`、`error`、`hasMore`
  - `load(reset?: boolean): Promise<void>`
  - `loadMore(): Promise<void>`
  - `setFilters(next: Partial<RecordFilters>): void`
  - `reset(): void`

- [ ] **Step 1: 写失败的测试**

```ts
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { createPinia, setActivePinia } from 'pinia'
import { useRecordsStore } from '@/stores/records'

const getPaged = vi.fn()
vi.mock('@/services/records', () => ({ recordsApi: { getPaged } }))

const page = (items: unknown[], pageNumber: number, totalCount: number) => ({
  items, totalCount, page: pageNumber, pageSize: 20, totalPages: Math.ceil(totalCount / 20),
  hasNextPage: pageNumber * 20 < totalCount, hasPreviousPage: pageNumber > 1,
})

describe('records store', () => {
  beforeEach(() => {
    setActivePinia(createPinia())
    getPaged.mockReset()
  })

  it('replaces items on first load and appends on loadMore', async () => {
    getPaged
      .mockResolvedValueOnce(page([{ id: 1 }], 1, 3))
      .mockResolvedValueOnce(page([{ id: 2 }], 2, 3))
    const store = useRecordsStore()
    await store.load(true)
    await store.loadMore()
    expect(store.items.map((x) => x.id)).toEqual([1, 2])
    expect(store.page).toBe(2)
    expect(store.hasMore).toBe(true)
  })
})
```

- [ ] **Step 2: 运行测试，确认失败**

Run: `npm test -- src/stores/__tests__/records.spec.ts`
Expected: FAIL，store 不存在。

- [ ] **Step 3: 实现 store**

`filters` 默认 `{ type: 'all', startDate: null, endDate: null }`。`load(true)` 重置 `page=1`；`loadMore` 只有在 `hasMore && !loading` 时请求下一页。把 `type === 'all'` 转成 `undefined`，日期通过 `toBusinessDayStartIso` / `toBusinessDayEndIso` 转成 ISO。请求失败写入 `error`，保留已有 items。

- [ ] **Step 4: 运行测试，确认通过**

Run: `npm test -- src/stores/__tests__/records.spec.ts`
Expected: PASS。

- [ ] **Step 5: 提交**

```bash
git add taye-web/src/stores/records.ts taye-web/src/stores/__tests__
git commit -m "feat(web): add paginated records store"
```

---

### Task 6: 照片/相机封装与 PhotoInput

**Files:**
- Create: `taye-web/src/platform/native.ts`, `taye-web/src/components/records/PhotoInput.vue`, `taye-web/src/platform/__tests__/native.spec.ts`, `taye-web/src/components/records/__tests__/PhotoInput.spec.ts`
- Modify: `taye-web/package.json`, `taye-web/package-lock.json`

**Interfaces:**
- Produces:
  - `PhotoResult { previewUrl: string; fileName: string; mimeType: string; file: File }`
  - `isNative(): boolean`
  - `takePhoto(): Promise<PhotoResult | null>`
  - `pickPhoto(): Promise<PhotoResult | null>`
  - `PhotoInput` props `modelValue: PhotoResult | null`、`required?: boolean`，emit `update:modelValue`

- [ ] **Step 1: 写失败的测试**

```ts
import { describe, expect, it, vi } from 'vitest'
import { isNative, takePhoto } from '@/platform/native'

vi.mock('@capacitor/core', () => ({ Capacitor: { isNativePlatform: () => true } }))
vi.mock('@capacitor/camera', () => ({
  Camera: { getPhoto: vi.fn().mockResolvedValue({ webPath: 'file:///photo.jpg', format: 'jpeg' }) },
  CameraResultType: { Uri: 'uri' },
  CameraSource: { Camera: 'camera', Photos: 'photos' },
}))

describe('native photo bridge', () => {
  it('reports native and returns an uploadable file', async () => {
    expect(isNative()).toBe(true)
    const result = await takePhoto()
    expect(result?.fileName).toBe('photo.jpg')
    expect(result?.file).toBeInstanceOf(File)
  })
})
```
`PhotoInput.spec.ts` mock `takePhoto` 返回固定 `PhotoResult`，点击“拍照”后断言 emit 了 `update:modelValue`。

- [ ] **Step 2: 运行测试，确认失败**

Run: `npm test -- src/platform/__tests__/native.spec.ts src/components/records/__tests__/PhotoInput.spec.ts`
Expected: FAIL，模块/组件不存在。

- [ ] **Step 3: 安装 Capacitor 相机依赖并实现**

Run:
```bash
npm install @capacitor/core@9.2.0 @capacitor/camera@9.0.1
```
`native.ts`：
- `isNative()` 返回 `Capacitor.isNativePlatform()`。
- `takePhoto()` / `pickPhoto()` 在原生环境调用 `Camera.getPhoto({ resultType: CameraResultType.Uri, source: CameraSource.Camera | Photos, quality: 85 })`；用 `fetch(photo.webPath)` 取 blob，返回 `{ previewUrl: photo.webPath!, fileName: 'photo.' + (photo.format ?? 'jpg'), mimeType: blob.type, file: new File([blob], fileName, { type: blob.type }) }`。
- 浏览器 fallback 创建隐藏 `<input type="file" accept="image/*" capture="environment">`，返回同样结构；取消时返回 `null`。
- 上传前在 `PhotoInput` 校验 `file.type.startsWith('image/')` 和 `file.size <= 5 * 1024 * 1024`，不合法设置错误文本。

`PhotoInput.vue` 显示预览、文件名、清除按钮；没有照片时显示“拍照”“相册”两个按钮。`required` 只用于提示，不在这里阻止提交。

- [ ] **Step 4: 运行测试，确认通过**

Run: `npm test -- src/platform/__tests__/native.spec.ts src/components/records/__tests__/PhotoInput.spec.ts`
Expected: PASS。

- [ ] **Step 5: 提交**

```bash
git add taye-web/package.json taye-web/package-lock.json taye-web/src/platform taye-web/src/components/records/PhotoInput.vue taye-web/src/components/records/__tests__
git commit -m "feat(web): add photo input and native camera bridge"
```

---

### Task 7: 新增/编辑记录表单

**Files:**
- Create: `taye-web/src/components/records/recordForm.ts`, `taye-web/src/components/records/RecordFormDrawer.vue`, `taye-web/src/components/records/__tests__/recordForm.spec.ts`, `taye-web/src/components/records/__tests__/RecordFormDrawer.spec.ts`
- Modify: `taye-web/src/types/records.ts`（如需要补充表单状态）

**Interfaces:**
- Produces:
  - `RecordFormState { date: string; type: RecordType; reason: string; starCount: number; notes: string; photo: PhotoResult | null; existingImageUrl: string | null }`
  - `validateRecordForm(state: RecordFormState, native: boolean): string | null`
  - `RecordFormDrawer` props `open: boolean`、`record?: StarRecordDto | null`；emit `update:open`、`saved`

- [ ] **Step 1: 写失败的测试**

```ts
import { describe, expect, it } from 'vitest'
import { validateRecordForm } from '@/components/records/recordForm'

const base = {
  date: '2026-12-16T20:00:00+08:00',
  type: 'Gain' as const,
  reason: '阅读',
  starCount: 2,
  notes: '',
  photo: null,
  existingImageUrl: null,
}

describe('validateRecordForm', () => {
  it('requires a photo for native create', () => {
    expect(validateRecordForm(base, true)).toContain('照片')
  })
  it('allows desktop create without photo', () => {
    expect(validateRecordForm(base, false)).toBeNull()
  })
  it('allows native edit with existing image', () => {
    expect(validateRecordForm({ ...base, existingImageUrl: '/star-images/a.jpg' }, true)).toBeNull()
  })
  it('rejects empty reason and zero stars', () => {
    expect(validateRecordForm({ ...base, reason: '' }, false)).toContain('原因')
    expect(validateRecordForm({ ...base, starCount: 0 }, false)).toContain('星数')
  })
})
```

- [ ] **Step 2: 运行测试，确认失败**

Run: `npm test -- src/components/records/__tests__/recordForm.spec.ts`
Expected: FAIL，模块不存在。

- [ ] **Step 3: 实现校验和抽屉**

`recordForm.ts` 只做纯校验：`reason.trim()` 非空且 ≤100 字；`starCount` 为 1..1000；`date` 可解析；`native && !photo && !existingImageUrl` 返回照片错误；`notes.length <= 500`。
`RecordFormDrawer.vue`：
- 用 `n-drawer`（桌面右侧、移动端全屏可用 CSS 控制），字段用 Naive UI。
- 类型切换时调用 `recordsApi.getTemplates(type)`，选择模板自动填 `reason` 和 `starCount`。
- 打开新建时默认当前时间、`Gain`、空照片；打开编辑时回填字段，已有图片用 `resolveImageUrl(record.imageUrl)` 展示。
- 提交时构造 `RecordFormInput`，`recordsApi.create` 或 `recordsApi.update`；成功后 emit `saved`，失败用 `n-message` 显示 `ApiError.message`。
- 提交中禁用按钮，避免重复提交。

- [ ] **Step 4: 运行测试，确认通过**

Run: `npm test -- src/components/records/__tests__/recordForm.spec.ts src/components/records/__tests__/RecordFormDrawer.spec.ts`
Expected: PASS。

- [ ] **Step 5: 提交**

```bash
git add taye-web/src/components/records/recordForm.ts taye-web/src/components/records/RecordFormDrawer.vue taye-web/src/components/records/__tests__
git commit -m "feat(web): add record create and edit form"
```

---

### Task 8: 记录列表、筛选与图片查看

**Files:**
- Create: `taye-web/src/components/records/RecordFilters.vue`, `taye-web/src/components/records/RecordCard.vue`, `taye-web/src/components/records/ImageViewer.vue`, `taye-web/src/views/RecordsView.vue`, `taye-web/src/components/records/__tests__/RecordCard.spec.ts`, `taye-web/src/components/records/__tests__/RecordFilters.spec.ts`, `taye-web/src/views/__tests__/RecordsView.spec.ts`
- Modify: `taye-web/src/router/index.ts`（若 Task 4 未加完整路由）

**Interfaces:**
- Consumes: `useRecordsStore`、`RecordFormDrawer`、`resolveImageUrl`、`businessDateKey`/`formatBusinessDateTime`
- Produces: `/records` 页面；支持 `?new=1` 自动打开新建抽屉

- [ ] **Step 1: 写失败的测试**

`RecordCard.spec.ts`：
```ts
import { mount } from '@vue/test-utils'
import { describe, expect, it } from 'vitest'
import RecordCard from '@/components/records/RecordCard.vue'

it('shows signed stars and reason', () => {
  const wrapper = mount(RecordCard, {
    props: { record: { id: 1, date: '2026-12-16T20:00:00+08:00', starCount: -3, reason: '零食', type: 'Spend', notes: null, imagePath: null, imageFileName: null } },
    global: { stubs: { 'n-card': true, 'n-tag': true, 'n-button': true } },
  })
  expect(wrapper.text()).toContain('零食')
  expect(wrapper.text()).toContain('-3')
})
```
`RecordFilters.spec.ts`：选择类型/日期后断言 emit `change`，值为 `{ type: 'Spend', startDate: '2026-12-01', endDate: null }`。

- [ ] **Step 2: 运行测试，确认失败**

Run: `npm test -- src/components/records/__tests__/RecordCard.spec.ts src/components/records/__tests__/RecordFilters.spec.ts`
Expected: FAIL，组件不存在。

- [ ] **Step 3: 实现列表页**

`RecordFilters.vue`：类型按钮（全部/奖励/花费/惩罚）、开始/结束 `<n-date-picker type="date">`；值变化 emit `change`。
`RecordCard.vue`：显示类型色条、原因、`formatBusinessDateTime(record.date)`、备注、带符号星数、缩略图；点击缩略图 emit `view-image`。
`ImageViewer.vue`：`n-modal` + `<img>`，支持关闭；URL 通过 `resolveImageUrl`。
`RecordsView.vue`：
- 顶部标题、余额精简条、筛选区、记录列表、加载更多。
- 挂载时 `store.load(true)`；筛选变化 `store.setFilters` + `load(true)`。
- 点击“新增”打开抽屉；读取 route query `new === '1'` 自动打开并清理 query。
- 删除用 `useDialog().warning` 二次确认，成功后 `store.load(true)` 并刷新统计。
- `saved` 后关闭抽屉、`store.load(true)`。

- [ ] **Step 4: 运行测试，确认通过**

Run: `npm test -- src/components/records/__tests__/RecordCard.spec.ts src/components/records/__tests__/RecordFilters.spec.ts src/views/__tests__/RecordsView.spec.ts`
Expected: PASS。

- [ ] **Step 5: 提交**

```bash
git add taye-web/src/components/records taye-web/src/views/RecordsView.vue taye-web/src/views/__tests__/RecordsView.spec.ts taye-web/src/router
git commit -m "feat(web): add records list filtering and image viewer"
```

---

### Task 9: Dashboard 统计条与等级/头像修正

**Files:**
- Create: `taye-web/src/components/dashboard/StatsStrip.vue`, `taye-web/src/components/dashboard/__tests__/StatsStrip.spec.ts`, `taye-web/public/avatar/taye.svg`
- Modify: `taye-web/src/components/dashboard/HeroProfile.vue`, `taye-web/src/views/DashboardView.vue`, `taye-web/src/components/dashboard/ActivityTimeline.vue`, `taye-web/src/types/dashboard.ts`

**Interfaces:**
- Consumes: `recordsApi.getStatistics()`、`HeroProfileData.levelNumber`
- Produces: Dashboard 顶部“余额 / 消费 / 可玩分钟”；快速记录按钮导航到 `/records?new=1`

- [ ] **Step 1: 写失败的测试**

```ts
import { mount } from '@vue/test-utils'
import { describe, expect, it } from 'vitest'
import StatsStrip from '@/components/dashboard/StatsStrip.vue'

it('shows balance, spend and game minutes', () => {
  const wrapper = mount(StatsStrip, {
    props: { statistics: { currentBalance: 120, totalSpend: 30, gameMinutes: 600 } },
    global: { stubs: { 'n-card': true } },
  })
  expect(wrapper.text()).toContain('120')
  expect(wrapper.text()).toContain('30')
  expect(wrapper.text()).toContain('600')
})
```
`HeroProfile` 测试：传入 `levelNumber: 7, totalStars: 1000`，断言显示 `7`，不再使用 `totalStars` 阈值计算。

- [ ] **Step 2: 运行测试，确认失败**

Run: `npm test -- src/components/dashboard/__tests__`
Expected: FAIL，组件不存在或等级断言失败。

- [ ] **Step 3: 实现**

`StatsStrip.vue` 接收 `Pick<StarStatistics, 'currentBalance' | 'totalSpend' | 'gameMinutes'>`，用现有暗色卡片样式展示三项。
`HeroProfile.vue` 用 `props.data.levelNumber` 替换 `currentLevel` computed；头像列表改为 `['/avatar/taye.svg']`，`AvatarCarousel` 的 fallback 也指向该文件。
`DashboardView.vue` 增加 `statistics` ref 和 `loadStatistics()`；页面挂载时与 profile/tasks 一起加载；快速记录按钮 `router.push('/records?new=1')`；`handleRefresh` 改为重新调用加载函数，不整页 reload。
`ActivityTimeline.vue` 使用 `resolveImageUrl(item.imagePath)` 和 `formatBusinessDateTime`，不再 `window.open` 本地相对路径。

- [ ] **Step 4: 运行测试，确认通过**

Run: `npm test -- src/components/dashboard/__tests__`
Expected: PASS。

- [ ] **Step 5: 提交**

```bash
git add taye-web/public/avatar taye-web/src/components/dashboard taye-web/src/views/DashboardView.vue taye-web/src/types/dashboard.ts
git commit -m "feat(web): add dashboard stats and fix level avatar"
```

---

### Task 10: 成就卡片抽取与成就页

**Files:**
- Create: `taye-web/src/components/dashboard/AchievementCard.vue`, `taye-web/src/components/dashboard/AchievementGrid.vue`, `taye-web/src/components/dashboard/__tests__/AchievementCard.spec.ts`, `taye-web/src/components/dashboard/__tests__/AchievementGrid.spec.ts`
- Modify: `taye-web/src/components/dashboard/AchievementWall.vue`, `taye-web/src/views/AchievementsView.vue`

**Interfaces:**
- Produces:
  - `AchievementCard` props `achievement: Achievement`
  - `AchievementGrid` props `items: Achievement[]`、`limit?: number`
  - `AchievementsView` 分类筛选和完整网格

- [ ] **Step 1: 写失败的测试**

```ts
import { mount } from '@vue/test-utils'
import { describe, expect, it } from 'vitest'
import AchievementCard from '@/components/dashboard/AchievementCard.vue'

it('shows title and progress', () => {
  const wrapper = mount(AchievementCard, {
    props: { achievement: { id: 'a', name: '阅读', icon: '📚', category: '学业', currentCount: 3, milestones: [{ count: 5, title: '书虫', bonus: 1 }], unlockedMilestoneIndex: -1, isUnlocked: false, isHidden: false, nextMilestoneTitle: '书虫', nextMilestoneCount: 5 } },
  })
  expect(wrapper.text()).toContain('阅读')
  expect(wrapper.text()).toContain('3 / 5')
  expect(wrapper.text()).toContain('书虫')
})
```
`AchievementGrid.spec.ts`：传 3 个成就、`limit: 2`，断言只渲染 2 个卡片。

- [ ] **Step 2: 运行测试，确认失败**

Run: `npm test -- src/components/dashboard/__tests__/AchievementCard.spec.ts src/components/dashboard/__tests__/AchievementGrid.spec.ts`
Expected: FAIL，组件不存在。

- [ ] **Step 3: 抽取并实现成就页**

把 `AchievementWall` 的单卡片模板/CSS 抽到 `AchievementCard.vue`；`AchievementGrid` 负责 grid 和 `limit`。`AchievementWall` 保留自取数据和分类 tab，改用 `AchievementGrid`，最多显示 6 个并加“查看全部”链接。
`AchievementsView.vue` 改为完整页面：标题、分类按钮、`AchievementGrid`，加载/错误/空状态；数据来自 `achievementsApi.list()`。隐藏成就不展示。

- [ ] **Step 4: 运行测试，确认通过**

Run: `npm test -- src/components/dashboard/__tests__`
Expected: PASS。

- [ ] **Step 5: 提交**

```bash
git add taye-web/src/components/dashboard taye-web/src/views/AchievementsView.vue
git commit -m "feat(web): add achievement cards and full achievements page"
```

---

### Task 11: 设置页

**Files:**
- Create: `taye-web/src/views/SettingsView.vue`, `taye-web/src/views/__tests__/SettingsView.spec.ts`
- Modify: `taye-web/src/router/index.ts`

**Interfaces:**
- Consumes: `useSessionStore`、`__APP_VERSION__`
- Produces: `/settings` 只读展示用户、API 基址、版本，支持清本地缓存

- [ ] **Step 1: 写失败的测试**

```ts
import { mount } from '@vue/test-utils'
import { createPinia } from 'pinia'
import { describe, expect, it } from 'vitest'
import SettingsView from '@/views/SettingsView.vue'

it('shows fixed user and version', () => {
  const wrapper = mount(SettingsView, { global: { plugins: [createPinia()], stubs: { 'n-card': true, 'n-button': true } } })
  expect(wrapper.text()).toContain('Taye')
  expect(wrapper.text()).toContain(__APP_VERSION__)
})
```

- [ ] **Step 2: 运行测试，确认失败**

Run: `npm test -- src/views/__tests__/SettingsView.spec.ts`
Expected: FAIL，页面不存在。

- [ ] **Step 3: 实现设置页**

展示 `session.userId`、`session.apiBaseUrl`、`session.appVersion`；用户 ID 和 API 地址只读。清缓存按钮调用 `localStorage.clear()` 后显示成功提示，不删除服务器数据。

- [ ] **Step 4: 运行测试，确认通过**

Run: `npm test -- src/views/__tests__/SettingsView.spec.ts`
Expected: PASS。

- [ ] **Step 5: 提交**

```bash
git add taye-web/src/views/SettingsView.vue taye-web/src/views/__tests__/SettingsView.spec.ts taye-web/src/router
git commit -m "feat(web): add read-only settings page"
```

---

### Task 12: Capacitor Android 工程与 Debug APK

**Files:**
- Create: `taye-web/capacitor.config.ts`, `taye-web/android/`（由 Capacitor 生成）
- Modify: `taye-web/package.json`, `taye-web/package-lock.json`, `taye-web/.gitignore`, `taye-web/android/app/build.gradle`, `taye-web/android/app/src/main/AndroidManifest.xml`

**Interfaces:**
- Produces: `npm run apk:debug`；包名 `fun.taye.web`；Debug APK 可安装。

- [ ] **Step 1: 验证当前 Web 构建**

Run:
```bash
npm run type-check
npm run build
```
Expected: 均退出码 0。

- [ ] **Step 2: 安装 Capacitor 并生成 Android 工程**

Run:
```bash
npm install @capacitor/core@9.2.0 @capacitor/cli@9.2.0 @capacitor/android@9.2.0
npx cap add android
```
Expected: 生成 `android/`；`npx cap sync android` 成功。

- [ ] **Step 3: 写 `capacitor.config.ts`**

```ts
import type { CapacitorConfig } from '@capacitor/cli'

const config: CapacitorConfig = {
  appId: 'fun.taye.web',
  appName: "Taye's craft",
  webDir: 'dist',
  android: {
    backgroundColor: '#0f172a',
    allowMixedContent: false,
  },
}

export default config
```

- [ ] **Step 4: 配置 Android**

- `android/app/build.gradle`：`namespace "fun.taye.web"`、`applicationId "fun.taye.web"`、`versionCode 1`、`versionName "1.0.0"`。
- `AndroidManifest.xml` 确保包含 `INTERNET`、`CAMERA`；不要开启全局 `usesCleartextTraffic`。
- `.gitignore` 加入 `android/local.properties`、`android/.gradle/`、`android/app/build/`、`*.keystore`、`keystore.properties`。
- 在 `package.json` 增加：
```json
"cap:sync": "cap sync android",
"apk:debug": "npm run build && cap sync android && cd android && gradlew.bat assembleDebug"
```
Linux/macOS 用 `./gradlew assembleDebug`；CI 单独写。

- [ ] **Step 5: 构建并安装 Debug APK**

Run:
```bash
npm run apk:debug
adb install -r android/app/build/outputs/apk/debug/app-debug.apk
```
Expected: 构建成功；平板出现 `Taye's craft`，能打开应用并加载 Dashboard。

- [ ] **Step 6: 提交**

```bash
git add taye-web/capacitor.config.ts taye-web/android taye-web/package.json taye-web/package-lock.json taye-web/.gitignore
git commit -m "feat(android): add capacitor shell and debug apk build"
```

---

### Task 13: 原生相机、状态栏、返回键与网络状态

**Files:**
- Modify: `taye-web/src/platform/native.ts`, `taye-web/src/components/app/NetworkBanner.vue`, `taye-web/src/components/app/AppShell.vue`, `taye-web/src/components/records/RecordFormDrawer.vue`, `taye-web/src/platform/__tests__/native.spec.ts`
- Create: `taye-web/src/components/app/__tests__/NetworkBanner.spec.ts`

**Interfaces:**
- Produces:
  - `initNativeApp(options: { onBack: () => void }): Promise<void>`
  - `onCameraRestored(handler: (photo: PhotoResult) => void): Promise<() => void>`
  - `initNetworkListener(handler: (online: boolean) => void): Promise<() => void>`

- [ ] **Step 1: 写失败的测试**

```ts
import { describe, expect, it, vi } from 'vitest'
import { initNetworkListener } from '@/platform/native'

vi.mock('@capacitor/network', () => ({
  Network: {
    addListener: vi.fn((_event, cb) => { cb({ connected: false }); return Promise.resolve({ remove: vi.fn() }) }),
  },
}))

it('notifies network changes', async () => {
  const handler = vi.fn()
  const dispose = await initNetworkListener(handler)
  expect(handler).toHaveBeenCalledWith(false)
  await dispose()
})
```
`NetworkBanner.spec.ts` 挂载后触发离线回调，断言出现“离线”文本。

- [ ] **Step 2: 运行测试，确认失败**

Run: `npm test -- src/platform/__tests__/native.spec.ts src/components/app/__tests__/NetworkBanner.spec.ts`
Expected: FAIL，接口不存在。

- [ ] **Step 3: 实现原生生命周期**

安装：
```bash
npm install @capacitor/app@9.0.2 @capacitor/status-bar@9.0.2 @capacitor/splash-screen@9.0.2 @capacitor/network@9.0.2
```
`native.ts`：
- `initNativeApp` 在原生环境设置状态栏样式/背景色、隐藏 Splash、监听 `App.addListener('backButton')` 并调用 `onBack`。
- `onCameraRestored` 监听 `App.addListener('appRestoredResult', ...)`，当 `pluginId === 'Camera'` 且有 `data.webPath` 时构造 `PhotoResult` 并回调。
- `initNetworkListener` 使用 `Network.addListener('networkStatusChange', ...)`，返回取消函数；非原生环境用 `online`/`offline` 事件。
`AppShell.vue` 挂载时调用 `initNativeApp`：有历史则 `router.back()`，根页面调用 `App.exitApp()`。
`NetworkBanner.vue` 改为使用 `initNetworkListener`，离线显示横幅，恢复后自动隐藏并触发 `retry` 事件。
`RecordFormDrawer.vue` 在打开时注册 `onCameraRestored`，把恢复的照片写入表单；关闭时取消监听。

- [ ] **Step 4: 运行测试，确认通过**

Run: `npm test -- src/platform/__tests__/native.spec.ts src/components/app/__tests__/NetworkBanner.spec.ts`
Expected: PASS。

- [ ] **Step 5: 重新构建 APK 并在平板验证**

Run:
```bash
npm run apk:debug
```
Expected: 拍照后 Activity 被回收再恢复时，表单能恢复照片；返回键先关抽屉/图片查看器，再退出。

- [ ] **Step 6: 提交**

```bash
git add taye-web/package.json taye-web/package-lock.json taye-web/src/platform taye-web/src/components/app taye-web/src/components/records/RecordFormDrawer.vue
git commit -m "feat(android): handle camera restore back button and network"
```

---

### Task 14: 部署与 CI

**Files:**
- Modify: `.github/workflows/deploy-web.yml`, `taye-web/.env.example`, `taye-web/.env.production`（用 EnvSitter 修改，不要打印值）
- Create: `.github/workflows/build-apk.yml`, `docs/DEPLOYMENT.md`

**Interfaces:**
- Produces: Web 部署使用 Node 24 + `npm ci` + `/api`；APK Release workflow 产出可下载 artifact；HTTPS 反代 runbook。

- [ ] **Step 1: 更新 Web 部署工作流**

`deploy-web.yml`：
- `node-version: "24"`
- `npm ci` 代替 `npm install`
- build 步骤设置 `VITE_API_BASE_URL: /api`（或确认 `.env.production` 已是 `/api`）
- 增加 `npm test`，失败则不部署
- 保留现有 SCP/解压/重启 `taye.service` 逻辑

- [ ] **Step 2: 写 APK CI**

`build-apk.yml`：
- 触发 `workflow_dispatch`
- `actions/setup-node@v4` Node 24、`actions/setup-java@v4` Temurin 21、`android-actions/setup-android@v3`
- `npm ci`、`npm run build`、`npx cap sync android`
- 从 secrets 恢复 keystore（`KEYSTORE_BASE64`、`KEYSTORE_PASSWORD`、`KEY_ALIAS`、`KEY_PASSWORD`）
- `cd android && ./gradlew assembleRelease`
- `actions/upload-artifact@v4` 上传 `android/app/build/outputs/apk/release/*.apk`

- [ ] **Step 3: 配置 Gradle 签名**

在 `android/app/build.gradle` 增加 release signingConfig，读取 `keystore.properties` 或 CI 注入的环境变量；本地无 `keystore.properties` 时只构建 Debug，不阻塞开发。

- [ ] **Step 4: 写 HTTPS 反代 runbook**

`docs/DEPLOYMENT.md` 给出 Nginx 示例：`/api/` 代理到 `http://127.0.0.1:40000/api/`，其余路径 `try_files $uri $uri/ /index.html`；说明证书、CORS、静态图片路径和 `VITE_API_BASE_URL` 的对应关系。不要写入真实密钥。

- [ ] **Step 5: 验证**

Run:
```bash
npm ci
npm test
npm run build
```
Expected: 全部通过。APK workflow 先在 `workflow_dispatch` 手动跑一次，确认 artifact 存在。

- [ ] **Step 6: 提交**

```bash
git add .github/workflows taye-web/.env.example taye-web/.env.production docs/DEPLOYMENT.md taye-web/android/app/build.gradle
git commit -m "chore(deploy): build web and signed apk with node 24"
```

---

### Task 15: Playwright 端到端冒烟

**Files:**
- Create: `taye-web/playwright.config.ts`, `taye-web/e2e/fixtures.ts`, `taye-web/e2e/dashboard.spec.ts`, `taye-web/e2e/records.spec.ts`
- Modify: `taye-web/package.json`, `taye-web/package-lock.json`, `taye-web/.gitignore`

**Interfaces:**
- Produces: `npm run test:e2e`；用路由 mock 覆盖 Dashboard 和新增记录流程。

- [ ] **Step 1: 写失败的测试**

`e2e/dashboard.spec.ts`：
```ts
import { expect, test } from '@playwright/test'
import { mockApi } from './fixtures'

test('renders dashboard from mocked api', async ({ page }) => {
  await mockApi(page)
  await page.goto('/')
  await expect(page.getByText('Taye')).toBeVisible()
  await expect(page.getByText('余额')).toBeVisible()
})
```
`e2e/records.spec.ts`：点“新增”、填写原因/星数、提交，断言列表出现新记录。

- [ ] **Step 2: 运行测试，确认失败**

Run: `npm run test:e2e`
Expected: FAIL，配置/依赖不存在。

- [ ] **Step 3: 安装并配置 Playwright**

Run:
```bash
npm install -D @playwright/test@1.66.0
npx playwright install chromium
```
`playwright.config.ts`：`testDir: './e2e'`、`baseURL: 'http://127.0.0.1:4173'`、`webServer` 运行 `npm run dev -- --port 4173`。
`fixtures.ts` 的 `mockApi(page)` 用 `page.route('**/api/**')` 返回 `APIResponse` 包裹的 profile/tasks/statistics/achievements/records 固定数据。

- [ ] **Step 4: 运行测试，确认通过**

Run: `npm run test:e2e`
Expected: 两个测试通过。

- [ ] **Step 5: 提交**

```bash
git add taye-web/playwright.config.ts taye-web/e2e taye-web/package.json taye-web/package-lock.json taye-web/.gitignore
git commit -m "test(web): add playwright smoke coverage"
```

---

### Task 16: 文档与最终验收

**Files:**
- Modify: `AGENTS.md`, `docs/ARCHITECTURE.md`, `docs/DEVELOPMENT.md`, `docs/API.md`, `taye-web/README.md`
- Create: `docs/ANDROID_ACCEPTANCE.md`

**Interfaces:**
- Produces: 新开发者能按文档构建 Web/APK；平板验收清单可逐项勾选。

- [ ] **Step 1: 更新文档**

- `AGENTS.md`：加入 `taye-web` 新结构、Capacitor 命令、Node 版本、测试命令、APK 签名注意事项。
- `docs/ARCHITECTURE.md`：加入 Web + Capacitor 架构、路由、API 基址、图片 URL 规则。
- `docs/DEVELOPMENT.md`：更新 Node 24、`npm ci`、`npm test`、`npm run apk:debug`、Android SDK/HTTPS 说明。
- `docs/API.md`：补充记录 CRUD、统计、模板的请求示例和字段符号约定。
- `taye-web/README.md`：替换脚手架说明，写项目专用命令。

- [ ] **Step 2: 写平板验收清单**

`docs/ANDROID_ACCEPTANCE.md` 覆盖：
- 冷启动、横竖屏、返回键、安全区
- 拍照/相册/取消/重拍、Activity 回收恢复
- 新增/编辑/删除、5MB/非图片拒绝
- 筛选、分页、图片查看
- 断网/恢复、重复提交
- 卸载旧 MAUI APK 后安装新 APK、同签名 Web APK 覆盖升级
- Dashboard/任务/成就刷新

- [ ] **Step 3: 最终验证**

Run:
```bash
npm run type-check
npm run lint
npm test
npm run test:e2e
npm run build
npm run apk:debug
dotnet test ../Taye.WebAPI.Tests/Taye.WebAPI.Tests.csproj
```
Expected: 全部退出码 0；APK 可安装；后端测试 12/12。

- [ ] **Step 4: 提交**

```bash
git add AGENTS.md docs taye-web/README.md
git commit -m "docs: document web and android delivery workflow"
```

---

## 执行顺序与依赖

- Task 1-5 是所有 UI 的基础，必须按顺序完成。
- Task 6-8 依赖 Task 2-5；Task 9-11 可在 Task 4 后并行，但建议按顺序减少冲突。
- Task 12 依赖 Task 1-8 的 Web 构建可用；Task 13 依赖 Task 12。
- Task 14-15 在 Web 功能稳定后做；Task 16 最后做。
- 每个任务先跑对应测试，再跑该任务列出的验证命令；不要等全部任务结束才第一次构建。

## 完成标准

- 浏览器 `/`、`/records`、`/achievements`、`/settings` 均可访问，刷新不 404。
- 新增记录（含照片）、编辑、删除、筛选、分页、图片查看全部可用。
- 原生 APK 新增记录强制照片；桌面 Web 允许无照片；编辑保留原图。
- 消费/惩罚星数符号、UTC+8 日期边界、图片 URL 与 Dashboard 统计均有测试覆盖。
- `npm run type-check`、`npm run lint`、`npm test`、`npm run test:e2e`、`npm run build`、`npm run apk:debug` 全部通过。
- 后端 `dotnet test Taye.WebAPI.Tests/Taye.WebAPI.Tests.csproj` 保持 12/12。
- 平板验收清单全部通过；旧 MAUI APK 可保留作为回退。
