import { Capacitor, registerPlugin } from '@capacitor/core'
import { API_BASE_URL } from '@/config'

interface SecureSessionPlugin {
  read(options: { scope: string }): Promise<{ token?: string }>
  write(options: { scope: string; token: string }): Promise<void>
  clear(): Promise<void>
}

const vault = registerPlugin<SecureSessionPlugin>('TayeSecureSession')
const refreshTokenPattern = /^[A-Za-z0-9_-]{32,4096}$/

export function canRememberSession(): boolean {
  return Capacitor.getPlatform() === 'android' && Capacitor.isPluginAvailable('TayeSecureSession')
}

function apiScope(): string {
  const endpoint = new URL(API_BASE_URL)
  if (endpoint.protocol !== 'https:' || endpoint.username || endpoint.password || endpoint.search ||
      endpoint.hash || endpoint.href.length > 256) throw new Error('Secure device session unavailable')
  return endpoint.href
}

export async function readRememberedSession(): Promise<string | undefined> {
  if (!canRememberSession()) return
  const { token } = await vault.read({ scope: apiScope() })
  if (!token) return
  if (refreshTokenPattern.test(token)) return token
  await vault.clear()
}

export async function writeRememberedSession(token: string): Promise<void> {
  if (!canRememberSession()) return
  if (!refreshTokenPattern.test(token)) throw new Error('Invalid device session')
  await vault.write({ scope: apiScope(), token })
}

export async function clearRememberedSession(): Promise<void> {
  if (canRememberSession()) await vault.clear()
}
