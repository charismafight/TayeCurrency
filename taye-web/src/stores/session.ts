import { defineStore } from 'pinia'
import { API_BASE_URL, APP_VERSION, USER_ID } from '@/config'

export const useSessionStore = defineStore('session', () => {
  // Only disposable data uses this prefix. Pending writes and camera state are not caches.
  const cachePrefix = 'taye.cache:' + encodeURIComponent(API_BASE_URL) + ':' + encodeURIComponent(USER_ID) + ':'

  function clearLocalCache() {
    const keys: string[] = []
    for (let i = 0; i < localStorage.length; i++) {
      const key = localStorage.key(i)
      if (key?.startsWith(cachePrefix)) keys.push(key)
    }
    for (const key of keys) localStorage.removeItem(key)
    return keys.length
  }

  return { userId: USER_ID, apiBaseUrl: API_BASE_URL, appVersion: APP_VERSION, clearLocalCache }
})
