import { computed, shallowRef } from 'vue'
import { apiEndpoint } from '@/services/apiOrigin'
import {
  canRememberSession, readRememberedSession, writeRememberedSession, clearRememberedSession,
} from '@/platform/rememberedSession'

type Session = { token: string; expiresAt: number }
type Credentials = { access: string; lifetime: number; refresh?: string }
type RotationResult = { ok: boolean; rotated?: string }
const session = shallowRef<Session>()
const reason = shallowRef<'expired' | undefined>()
const notice = shallowRef('')
const rejectedToken = shallowRef<string>()
const restoring = shallowRef(true)
const recoverable = shallowRef(false)
let timer: ReturnType<typeof setTimeout> | undefined
let generation = 0
let rememberedToken: string | undefined
let refreshEnabled = false
let startup: Promise<void> | undefined
let rotation: Promise<RotationResult> | undefined
let quitting: Promise<void> | undefined

export const signedIn = computed(() => Boolean(session.value))
export const logoutReason = computed(() => reason.value)
export const authRestoring = computed(() => restoring.value)
export const authenticationNotice = computed(() => notice.value)
export const canRetryRememberedLogin = computed(() => recoverable.value)

function clearAccess(why?: 'expired') {
  if (timer !== undefined) clearTimeout(timer)
  timer = undefined
  reason.value = why
  session.value = undefined
  rejectedToken.value = undefined
}

function activate(credentials: Credentials) {
  if (timer !== undefined) clearTimeout(timer)
  session.value = { token: credentials.access, expiresAt: Date.now() + credentials.lifetime }
  rejectedToken.value = undefined
  reason.value = undefined
  recoverable.value = false
  timer = setTimeout(() => invalidateToken(credentials.access), credentials.lifetime)
}

export function getAccessToken(): string | undefined {
  const current = session.value
  if (current && current.token !== rejectedToken.value && current.expiresAt > Date.now()) return current.token
}

export async function accessTokenForRequest() {
  const token = getAccessToken()
  if (token) return token
  if (session.value) invalidateToken(session.value.token)
  if (rotation) await rotation
  return getAccessToken()
}

export function invalidateToken(token: string) {
  if (session.value?.token !== token) return
  rejectedToken.value = token
  if (rotation) return
  if (refreshEnabled && rememberedToken) void rotateRemembered(rememberedToken)
  else clearAccess('expired')
}

function isToken(value: unknown): value is string {
  return typeof value === 'string' && value.length <= 16_384 && /^[A-Za-z0-9._~+/-]+=*$/.test(value)
}

function parseCredentials(data: unknown): Credentials {
  if (typeof data !== 'object' || !data) throw new Error('登录服务返回了无效结果。')
  const { tokenType, accessToken, expiresIn, refreshToken } = data as Record<string, unknown>
  if (tokenType !== 'Bearer' || !isToken(accessToken) || typeof expiresIn !== 'number' ||
      !Number.isFinite(expiresIn) || expiresIn <= 0) throw new Error('登录服务返回了无效结果。')
  return { access: accessToken, lifetime: Math.min(expiresIn, 24 * 3600) * 1000,
    refresh: isToken(refreshToken) ? refreshToken : undefined }
}

async function authRequest<T>(path: string, body: Record<string, unknown>, bearer?: string,
  decode?: (data: unknown) => T): Promise<{ status: number; data?: T }> {
  const endpoint = apiEndpoint('auth/' + path)
  const controller = new AbortController()
  const abort = setTimeout(() => controller.abort(), 12_000)
  const headers = new Headers({ 'Content-Type': 'application/json', Accept: 'application/json' })
  if (bearer) headers.set('Authorization', 'Bearer ' + bearer)
  try {
    const response = await fetch(endpoint, {
      method: 'POST', headers, body: JSON.stringify(body), credentials: 'omit',
      redirect: 'error', cache: 'no-store', signal: controller.signal,
    })
    const data = response.ok && decode ? decode(await response.json()) : undefined
    return { status: response.status, data }
  } catch (error) {
    if (error instanceof TypeError || (error instanceof Error && error.name === 'AbortError'))
      throw new Error('无法连接登录服务，请检查网络后再试。')
    if (error instanceof SyntaxError) throw new Error('登录服务返回了无效结果。')
    throw error
  } finally {
    clearTimeout(abort)
  }
}

async function remember(token: string) {
  try {
    await writeRememberedSession(token)
    return true
  } catch {
    await clearRememberedSession().catch(() => {})
    return false
  }
}

async function revoke(refreshToken?: string, access?: string) {
  if (!refreshToken) return
  const response = await authRequest('logout', { refreshToken }, access)
  if (response.status !== 204) throw new Error('无法撤销设备登录。')
}

async function rotate(token: string): Promise<RotationResult> {
  const attempt = generation
  const res = await authRequest('refresh', { refreshToken: token }, undefined, parseCredentials).catch(() => undefined)
  if (attempt !== generation) return { ok: false, rotated: res?.data?.refresh }
  if (res?.status === 401 || res?.status === 403) {
    refreshEnabled = false
    rememberedToken = undefined
    await clearRememberedSession().catch(() => {})
    if (attempt !== generation) return { ok: false }
    clearAccess('expired')
    notice.value = ''
    recoverable.value = false
    return { ok: false }
  }
  if (!res?.data?.refresh) {
    notice.value = '暂时无法恢复此设备的登录，可重试或输入账号和密码。'
    recoverable.value = true
    clearAccess('expired')
    return { ok: false }
  }
  const latest = res.data.refresh
  rememberedToken = latest
  refreshEnabled = false
  const persisted = await remember(latest)
  if (attempt !== generation) return { ok: false, rotated: latest }
  refreshEnabled = persisted
  notice.value = persisted ? '' : '此次可以继续使用，但设备未能保存登录状态。'
  activate(res.data)
  return { ok: true, rotated: latest }
}

function rotateRemembered(token: string) {
  if (!rotation) {
    rotation = rotate(token).finally(() => { rotation = undefined })
  }
  return rotation
}

export async function retryRememberedLogin() {
  if (!canRememberSession() || quitting || signedIn.value) return false
  let token = rememberedToken
  if (!token) {
    try { token = await readRememberedSession() }
    catch {
      notice.value = '暂时无法读取设备登录，可重试或输入账号和密码。'
      recoverable.value = true
      return false
    }
  }
  if (quitting || signedIn.value) return false
  if (!isToken(token)) {
    if (token !== undefined) await clearRememberedSession().catch(() => {})
    recoverable.value = false
    return false
  }
  rememberedToken = token
  return (await rotateRemembered(token)).ok
}

export function initializeSession() {
  if (!startup) {
    startup = retryRememberedLogin().finally(() => { restoring.value = false }).then(() => undefined)
  }
  return startup
}

export async function login(username: string, password: string, rememberDevice = false) {
  if (quitting) await quitting
  if (rotation) await rotation
  const attempt = ++generation
  const persist = rememberDevice && canRememberSession()
  const res = await authRequest('login', { username, password, ...(persist ? { rememberDevice: true } : {}) },
    undefined, parseCredentials)
  if (attempt !== generation) return false
  if (res.status === 401 || res.status === 400) throw new Error('账号或密码不正确。')
  if (res.status === 429) throw new Error('尝试次数过多，请稍后再试。')
  if (res.status === 503 && persist) throw new Error('设备记住登录暂不可用。可以取消「记住此设备」后登录。')
  if (!res.data) throw new Error('登录服务暂时不可用。')

  const previous = rememberedToken
  const latest = persist ? res.data.refresh : undefined
  rememberedToken = latest
  refreshEnabled = false
  notice.value = ''
  if (latest) {
    refreshEnabled = await remember(latest)
  } else if (canRememberSession()) {
    try { await clearRememberedSession() }
    catch { notice.value = '暂时无法清除此设备此前保存的登录。' }
  }
  if (attempt !== generation) return false
  if (persist && !refreshEnabled) notice.value = '此次可以继续使用，但设备未能保存登录状态。'
  activate(res.data)
  if (previous && previous !== latest) void revoke(previous).catch(() => {})
  return true
}

export function logout() {
  if (quitting) return quitting
  generation += 1
  const previous = rememberedToken
  const current = getAccessToken()
  const inFlight = rotation
  rememberedToken = undefined
  refreshEnabled = false
  recoverable.value = false
  notice.value = ''
  clearAccess()
  quitting = (async () => {
    const completed = inFlight ? await inFlight : undefined
    let cleared = true
    if (canRememberSession()) {
      try { await clearRememberedSession() }
      catch { cleared = false }
    }
    try {
      await revoke(completed?.rotated ?? previous, current)
      if (!cleared) notice.value = '已退出，但设备未能清理此前保存的登录。'
    } catch {
      notice.value = cleared ? '已退出此设备，但未能联络服务器撤销设备登录。'
        : '已退出，但无法清除已保存的设备登录。请联网后再试。'
    }
  })().finally(() => { quitting = undefined })
  return quitting
}
