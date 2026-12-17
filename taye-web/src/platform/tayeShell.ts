import { App } from '@capacitor/app'
import { Capacitor, SystemBars, SystemBarsStyle } from '@capacitor/core'
import { Network } from '@capacitor/network'

type BackHandler = () => boolean | Promise<boolean>
type ReadRefresh = () => void | Promise<void>

const backHandlers = new Set<BackHandler>()
const readHandlers = new Set<ReadRefresh>()

export function registerTayeBackHandler(handler: BackHandler) {
  backHandlers.add(handler)
  return () => { backHandlers.delete(handler) }
}

export function registerTayeReadRefresh(handler: ReadRefresh) {
  readHandlers.add(handler)
  return () => { readHandlers.delete(handler) }
}

export async function listenTayeBack(options: {
  onNavigate: (canGoBack: boolean) => void | Promise<void>
  confirmExit: () => boolean
  isRoot: () => boolean
}) {
  if (Capacitor.getPlatform() !== 'android') return () => {}
  void SystemBars.setStyle({ style: SystemBarsStyle.Dark }).catch(() => {})
  let pending = false
  const listener = await App.addListener('backButton', async ({ canGoBack }) => {
    if (pending) return
    pending = true
    try {
      for (const handler of [...backHandlers].reverse()) {
        if (await handler()) return
      }
      if (!options.isRoot()) await options.onNavigate(canGoBack)
      else if (options.confirmExit()) await App.exitApp()
    } finally {
      pending = false
    }
  })
  return () => { void listener.remove().catch(() => {}) }
}

function requestReadRefresh() {
  for (const handler of readHandlers) void Promise.resolve().then(handler).catch(() => {})
}

export async function listenTayeBusinessDay() {
  const currentDay = () => new Date(Date.now() + 8 * 60 * 60 * 1000).toISOString().slice(0, 10)
  let visibleDay = currentDay()
  const check = () => {
    const nextDay = currentDay()
    if (nextDay === visibleDay) return
    visibleDay = nextDay
    requestReadRefresh()
  }
  if (Capacitor.getPlatform() === 'android') {
    try {
      const listener = await App.addListener('appStateChange', ({ isActive }) => {
        if (isActive) check()
      })
      return () => { void listener.remove().catch(() => {}) }
    } catch { /* Use document visibility when a native bridge isn't available. */ }
  }
  const onVisibility = () => { if (!document.hidden) check() }
  document.addEventListener('visibilitychange', onVisibility)
  return () => document.removeEventListener('visibilitychange', onVisibility)
}

export async function listenTayeNetwork(onStatus: (value: boolean) => void) {
  let connected: boolean | undefined
  const update = (value: boolean) => {
    if (value === connected) return
    const reconnecting = value && connected === false
    connected = value
    onStatus(value)
    if (reconnecting) requestReadRefresh()
  }

  if (Capacitor.getPlatform() === 'android') {
    try {
      let sawNativeEvent = false
      const listener = await Network.addListener('networkStatusChange', status => {
        sawNativeEvent = true
        update(status.connected)
      })
      void Network.getStatus()
        .then(status => { if (!sawNativeEvent) update(status.connected) })
        .catch(() => { if (!sawNativeEvent) update(navigator.onLine) })
      return () => {
        sawNativeEvent = true
        void listener.remove().catch(() => {})
      }
    } catch { /* Fall back to browser events if the native bridge isn't available. */ }
  }

  const online = () => update(true)
  const offline = () => update(false)
  window.addEventListener('online', online)
  window.addEventListener('offline', offline)
  update(navigator.onLine)
  return () => {
    window.removeEventListener('online', online)
    window.removeEventListener('offline', offline)
  }
}
