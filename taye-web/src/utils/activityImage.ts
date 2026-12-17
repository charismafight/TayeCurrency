/** 旧记录的图片路径相对于 API 主机，不相对于 APK 内的 localhost。 */
export function resolveActivityImage(
  path: string,
  apiBase: string,
  pageOrigin: string,
  httpsOnly: boolean,
): string | undefined {
  try {
    const base = new URL(apiBase, pageOrigin)
    const value = path.trim()
    if (!value || value.startsWith('//') || value.includes('\\')) return undefined
    const photo = new URL(value, base.origin + '/')
    if (!['http:', 'https:'].includes(photo.protocol) || photo.username || photo.password)
      return undefined
    if (httpsOnly && photo.protocol !== 'https:') return undefined
    return photo.href
  } catch {
    return undefined
  }
}
