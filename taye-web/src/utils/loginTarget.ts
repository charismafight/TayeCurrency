export function safeLoginTarget(value: unknown): string {
  if (typeof value !== 'string' || !value.startsWith('/') || value.startsWith('//') || value.includes('\\')) return '/'
  const url = new URL(value, 'https://local.invalid')
  if (url.origin !== 'https://local.invalid' || !['/', '/records', '/achievements', '/settings'].includes(url.pathname)) return '/'
  return url.pathname + url.search + url.hash
}
