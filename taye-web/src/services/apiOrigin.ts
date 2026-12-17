import { API_BASE_URL } from '@/config'

export function apiBase() {
  const base = new URL(API_BASE_URL, window.location.origin)
  const local = ['localhost', '127.0.0.1', '[::1]'].includes(base.hostname)
  if (base.username || base.password || base.search || base.hash ||
      (base.protocol !== 'https:' && !(base.protocol === 'http:' && local))) {
    throw new Error('登录需要 HTTPS API 地址。')
  }
  return base
}

export function apiEndpoint(path: string) {
  const base = apiBase()
  return new URL((base.pathname.replace(/\/+$/, '') || '') + '/' + path.replace(/^\/+/, ''), base.origin)
}

export function allowedApiRequest(value: string) {
  const base = apiBase()
  const request = new URL(value)
  const prefix = base.pathname.replace(/\/+$/, '') + '/'
  return request.origin === base.origin && request.pathname.startsWith(prefix) &&
    !request.username && !request.password
}
