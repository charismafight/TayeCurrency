import { App } from '@capacitor/app'
import type { Router } from 'vue-router'
import { shallowRef } from 'vue'
import { validDateInput, type RecordDraft } from './mealRecords'

const KEY = 'taye.meal.camera-draft.v1'
const MAX_AGE = 2 * 60 * 60 * 1000
type SavedCameraDraft = { at: string; draft?: RecordDraft }
export const restoredMeal = shallowRef<SavedCameraDraft & { file?: { webPath: string; format: string } }>()

export function markCameraDraft(draft: RecordDraft) {
  if (!validDateInput(draft.at) || draft.editId !== undefined) return
  try { localStorage.setItem(KEY, JSON.stringify({ at: draft.at, draft, started: Date.now() })) }
  catch { /* Live camera return works without storage. */ }
}

export function clearCameraDraft() {
  try { localStorage.removeItem(KEY) } catch { /* No persistent storage. */ }
}

function takeDraft(): SavedCameraDraft | undefined {
  try {
    const raw = localStorage.getItem(KEY)
    clearCameraDraft()
    if (!raw) return
    const { at, started, draft } = JSON.parse(raw) as Partial<SavedCameraDraft> & { started?: unknown }
    if (typeof at !== 'string' || typeof started !== 'number' ||
        Date.now() < started || Date.now() - started > MAX_AGE || !validDateInput(at)) return
    // An old edit is never allowed to become a new submission after an upgrade.
    if (draft?.editId !== undefined) return
    if (!draft || !['Gain', 'Spend', 'Punish'].includes(draft.type) ||
        typeof draft.reason !== 'string' || typeof draft.notes !== 'string') return { at }
    return { at, draft }
  } catch { return undefined }
}

export async function listenForMealCameraReturn(router: Router) {
  await App.addListener('appRestoredResult', result => {
    if (result.pluginId !== 'Camera' || result.methodName !== 'getPhoto') return
    const saved = takeDraft()
    if (!saved) return
    const data = result.data
    const file = result.success && typeof data?.webPath === 'string' && typeof data?.format === 'string'
      ? { webPath: data.webPath, format: data.format }
      : undefined
    restoredMeal.value = { ...saved, file }
    if (router.currentRoute.value.path !== '/records') void router.push('/records')
  })
}
