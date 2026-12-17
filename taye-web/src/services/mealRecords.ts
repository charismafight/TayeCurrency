import { Capacitor } from '@capacitor/core'
import axios from 'axios'
import { createAuthenticatedClient } from './authenticatedClient'
import { API_BASE_URL, USER_ID } from '@/config'

export const API_BASE = API_BASE_URL
export const MEAL = '吃饭光盘'
const USER = USER_ID
const client = createAuthenticatedClient({ timeout: 15_000 })
export const recordLabels = { Gain: '手工奖励', Reward: '系统奖励', Spend: '花费', Punish: '惩罚' } as const
export type RecordType = keyof typeof recordLabels
export type EditableType = Exclude<RecordType, 'Reward'>

interface Envelope<T> { success: boolean; data: T }
export interface StarRecord {
  id: number
  date: string
  reason: string
  starCount: number
  type: RecordType
  notes?: string | null
  imagePath: string | null
  imageFileName?: string | null
}
export interface RecordDraft {
  at: string
  editId?: number
  type: EditableType
  reason: string
  magnitude: number | undefined
  notes: string
}
export interface RecordFilter { type: RecordType | ''; start: string; end: string }
interface RecordPage { items: StarRecord[]; totalCount: number }

async function get<T>(path: string, params?: Record<string, string | number>, signal?: AbortSignal) {
  const { data } = await client.get<Envelope<T>>(path, { params, signal })
  if (!data?.success || data.data == null) throw new Error('读取失败')
  return data.data
}

export function businessTimeInput(now = new Date()) {
  return new Date(now.getTime() + 8 * 60 * 60 * 1000).toISOString().slice(0, 16)
}

export function validDateInput(value: string) {
  if (!/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}$/.test(value)) return false
  const date = new Date(value + ':00+08:00')
  return Number.isFinite(date.getTime()) && businessTimeInput(date) === value
}

export const freshDraft = (stars?: number): RecordDraft => ({
  at: businessTimeInput(), type: 'Gain', reason: MEAL, magnitude: stars, notes: '',
})

export function getTemplates(type: EditableType) {
  return get<Record<string, number>>('/StarRecords/templates', { type: type === 'Gain' ? 'Reward' : type })
}

export async function getMealSummary() {
  const [profile, tasks] = await Promise.all([
    get<{ starBalance: number }>('/dashboard/profile', { userId: USER }),
    get<{ tasks: { id: string; current: number; target: number }[] }>('/dashboard/tasks', { userId: USER }),
  ])
  const meal = tasks.tasks.find(item => item.id === 'clean_plate')
  if (!meal) throw new Error('没找到光盘行动进度')
  return { balance: profile.starBalance, progress: meal.current, target: meal.target }
}

export function getRecords(filter: RecordFilter, page: number, signal?: AbortSignal) {
  const params: Record<string, string | number> = { userId: USER, page, pageSize: 20 }
  if (filter.type) params.type = filter.type
  if (filter.start) params.startDate = new Date(filter.start + 'T00:00:00+08:00').toISOString()
  if (filter.end) params.endDate = new Date(new Date(filter.end + 'T00:00:00+08:00').getTime() + 86_400_000 - 1).toISOString()
  return get<RecordPage>('/StarRecords/paged', params, signal)
}

export function getRecord(id: number) {
  return get<StarRecord>('/StarRecords/' + id)
}

export function isDefiniteValidationFailure(error: unknown) {
  return axios.isAxiosError(error) && [400, 403, 404, 413, 415, 422].includes(error.response?.status ?? 0)
}

export function validateRecordPhoto(photo: File) {
  if (!/\.(jpe?g|png|gif|bmp)$/i.test(photo.name) || photo.size === 0 || photo.size > 5 * 1024 * 1024)
    return '请选择不超过 5 MiB 的 JPG、PNG、GIF 或 BMP 照片。'
}

export function validateDraft(draft: RecordDraft, photo: File | undefined, isAndroid: boolean) {
  if (!validDateInput(draft.at)) return '请输入有效时间（北京时间）。'
  if (!draft.reason.trim() || draft.reason.trim().length > 100) return '请输入 1 到 100 字的原因。'
  if (typeof draft.magnitude !== 'number' || !Number.isInteger(draft.magnitude) || draft.magnitude < 1 || draft.magnitude > 1000)
    return '星数必须是 1 到 1000 之间的整数。'
  if (draft.notes.length > 500) return '备注不能超过 500 字。'
  if (isAndroid && !draft.editId && !photo) return '平板新增记录需要拍照或选图。'
  if (photo) return validateRecordPhoto(photo)
}

export async function saveRecord(draft: RecordDraft, photo?: File) {
  if (draft.editId !== undefined && Capacitor.getPlatform() === 'android') throw new Error('历史记录仅供查看。')
  const body = new FormData()
  body.set('Date', draft.at + ':00+08:00')
  body.set('StarCount', String((draft.type === 'Gain' ? 1 : -1) * (draft.magnitude ?? 0)))
  body.set('Reason', draft.reason.trim())
  body.set('Type', draft.type)
  body.set('UserId', USER)
  body.set('Notes', draft.notes.trim())
  if (photo) body.set('ImageFile', photo)
  // 不重试写操作；超时和 5xx 由页面引导按业务日期核对。
  const { data, status } = draft.editId
    ? await client.put<Envelope<StarRecord>>('/StarRecords/' + draft.editId, body)
    : await client.post<Envelope<StarRecord>>('/StarRecords', body)
  if (status !== (draft.editId ? 200 : 201) || !data?.success || !Number.isInteger(data.data?.id))
    throw new Error('未收到明确的保存结果')
  return data.data
}

export async function removeRecord(id: number) {
  if (Capacitor.getPlatform() === 'android') throw new Error('历史记录仅供查看。')
  const { data, status } = await client.delete<Envelope<boolean>>('/StarRecords/' + id)
  if (status !== 200 || !data?.success || data.data !== true) throw new Error('未收到明确的删除结果')
}
