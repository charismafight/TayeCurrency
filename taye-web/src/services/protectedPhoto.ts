const maxPhotoSize = 5 * 1024 * 1024
const photoTypes = new Set(['image/jpeg', 'image/png', 'image/gif', 'image/bmp', 'image/x-ms-bmp'])

/** Only URL shapes produced by the application's image store may receive a bearer. */
export function protectedPhotoUrl(
  path: string,
  apiBase: string,
  pageOrigin: string,
  httpsOnly: boolean,
): string | undefined {
  try {
    const base = new URL(apiBase, pageOrigin)
    const text = path.trim()
    if (!text || text.startsWith('//') || text.includes('\\') || /[%?#\s]/.test(text)) return
    if (text.split('/').some(part => part === '.' || part === '..')) return
    const url = new URL(text, base.origin + '/')
    if (url.origin !== base.origin || url.username || url.password) return
    const local = ['localhost', '127.0.0.1', '[::1]'].includes(url.hostname)
    if (url.protocol !== 'https:' && (httpsOnly || url.protocol !== 'http:' || !local)) return
    if (!/^\/star-images\/[a-z0-9_-]+\.(?:jpe?g|png|gif|bmp)$/i.test(url.pathname)) return
    return url.href
  } catch {
    return undefined
  }
}

export async function fetchProtectedPhoto(
  path: string,
  options: {
    apiBase: string
    pageOrigin: string
    httpsOnly: boolean
    token: string
    signal?: AbortSignal
    unauthorized?: () => void
  },
): Promise<Blob> {
  const url = protectedPhotoUrl(path, options.apiBase, options.pageOrigin, options.httpsOnly)
  if (!url || !options.token) throw new Error('Photo unavailable')
  const response = await fetch(url, {
    headers: { Authorization: 'Bearer ' + options.token },
    credentials: 'omit',
    redirect: 'error',
    cache: 'no-store',
    referrerPolicy: 'no-referrer',
    signal: options.signal,
  })
  const type = (response.headers.get('Content-Type') ?? '').split(';')[0]?.trim().toLowerCase() ?? ''
  const length = Number(response.headers.get('Content-Length'))
  if (response.status === 401) options.unauthorized?.()
  if (!response.ok || !photoTypes.has(type) || length > maxPhotoSize || !response.body) {
    await response.body?.cancel().catch(() => {})
    throw new Error('Photo unavailable')
  }
  const reader = response.body.getReader()
  const parts: Uint8Array<ArrayBuffer>[] = []
  let size = 0
  try {
    while (true) {
      const { value, done } = await reader.read()
      if (done) break
      size += value.byteLength
      if (size > maxPhotoSize) {
        await reader.cancel().catch(() => {})
        throw new Error('Photo too large')
      }
      parts.push(new Uint8Array(value))
    }
  } finally {
    reader.releaseLock()
  }
  if (!size) throw new Error('Empty photo')
  return new Blob(parts, { type })
}
