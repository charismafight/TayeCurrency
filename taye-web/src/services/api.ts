import type { HeroProfileData, TasksData, ActivitiesData, CraftingItem, Achievement, StarStatistics } from '@/types/dashboard'
import { USER_ID } from '@/config'
import { createAuthenticatedClient } from './authenticatedClient'
import type { AxiosRequestConfig } from 'axios'

interface Envelope<T> {
  success: boolean
  data: T | null
  message?: string | null
}

const apiClient = createAuthenticatedClient({
  timeout: 10000,
  headers: { 'X-Timezone': 'Asia/Shanghai' },
})

async function get<T>(url: string, config?: AxiosRequestConfig): Promise<T> {
  const { data } = await apiClient.get<Envelope<T>>(url, {
    ...config,
    params: { userId: USER_ID, ...config?.params },
  })
  if (data?.success !== true || data.data == null) throw new Error('读取失败')
  return data.data
}

export const dashboardApi = {
  getProfile: () => get<HeroProfileData>('/dashboard/profile'),
  getTasks: () => get<TasksData>('/dashboard/tasks'),
  getActivities: (page = 1, pageSize = 20, type?: string) =>
    get<ActivitiesData>('/dashboard/activities', { params: { page, pageSize, type } }),
  getCraftingItems: () => get<CraftingItem[]>('/dashboard/crafting'),
  getStatistics: () => get<StarStatistics>('/StarRecords/statistics'),
}

export const achievementsApi = {
  list: () => get<Achievement[]>('/achievement'),
}
