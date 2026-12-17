<template>
  <main class="meal-page" :class="{ 'mission-report': isAndroid }">
    <header v-if="isAndroid" class="mission-report-head">
      <RouterLink to="/" class="mission-back"><span aria-hidden="true">‹</span> 返回看板</RouterLink>
      <div class="mission-report-headline">
        <span class="mission-mark" aria-hidden="true">✦</span>
        <div><p class="mission-kicker">星际任务控制台 / 星币日志</p><h1>上报记录</h1></div>
      </div>
    </header>
    <template v-else>
      <RouterLink to="/">返回看板</RouterLink>
      <h1>星星记录</h1>
    </template>
    <section aria-label="当前进度" class="meal-panel mission-rundown">
      <p>星币余额：<strong data-testid="balance">{{ summary?.balance ?? '—' }}</strong></p>
      <p>今日光盘行动：<strong data-testid="progress">{{ summary ? summary.progress + '/' + summary.target : '—' }}</strong></p>
      <button type="button" :disabled="refreshing || saving" @click="refresh">刷新流水和进度</button>
      <p v-if="refreshError" role="alert">流水或进度暂未更新，请重新读取。刷新不会重提记录。</p>
    </section>

    <section ref="formPanel" class="meal-panel mission-form" aria-label="记录表单" tabindex="-1">
      <div v-if="isAndroid" class="mission-form-title">
        <span aria-hidden="true">01 / 记录</span>
        <h2>{{ draft.editId ? '编辑记录 #' + draft.editId : '新增记录' }}</h2>
      </div>
      <h2 v-else>{{ draft.editId ? '编辑记录 #' + draft.editId : '新增记录' }}</h2>
      <p v-if="draft.type === 'Gain' && draft.reason === MEAL && !draft.editId && draft.magnitude !== undefined">每次记 {{ draft.magnitude }} 星。</p>
      <form @submit.prevent="submit">
        <fieldset :disabled="locked">
          <legend>{{ draft.editId ? '编辑记录' : '新增记录' }}</legend>
          <div v-if="isAndroid" class="mission-mode" role="group" aria-label="记录类型">
            <button v-for="mode in reportModes" :key="mode.type" type="button"
              :class="'mission-mode-' + mode.type.toLowerCase()" :aria-pressed="draft.type === mode.type"
              @click="selectRecordType(mode.type)">
              <span aria-hidden="true">{{ mode.mark }}</span>{{ mode.label }}
            </button>
          </div>
          <div class="form-grid">
            <label>时间（北京时间 UTC+8）<input v-model="draft.at" type="datetime-local" required /></label>
            <label v-if="!isAndroid">记录类型
              <select :value="draft.type" @change="changeType">
                <option value="Gain">奖励</option>
                <option value="Spend">花费</option>
                <option value="Punish">惩罚</option>
              </select>
            </label>
            <label>常用原因
              <select aria-label="常用原因" :value="draft.reason in templates ? draft.reason : ''" @change="chooseTemplate">
                <option value="">选择常用原因</option>
                <option v-for="reason in Object.keys(templates)" :key="reason" :value="reason">{{ reason }}</option>
              </select>
            </label>
            <label>原因<input v-model="draft.reason" type="text" maxlength="100" required /></label>
            <div v-if="isAndroid" class="mission-stepper">
              <label>星数<input v-model.number="draft.magnitude" type="number" inputmode="numeric" min="1" max="1000" step="1" required /></label>
              <div class="mission-stepper-actions">
                <button type="button" class="star-nudge" aria-label="减少一颗星" :disabled="!draft.magnitude || draft.magnitude <= 1" @click="nudgeStars(-1)">−</button>
                <button type="button" class="star-nudge" aria-label="增加一颗星" :disabled="!!draft.magnitude && draft.magnitude >= 1000" @click="nudgeStars(1)">+</button>
              </div>
            </div>
            <label v-else>星数<input v-model.number="draft.magnitude" type="number" min="1" max="1000" step="1" required /></label>
            <label>备注<textarea v-model="draft.notes" maxlength="500" rows="2" /></label>
          </div>
          <p v-if="templateFailed" role="alert">常用原因读取失败，可手动录入。<button type="button" @click="loadTemplates">重试读取</button></p>
          <button v-if="!draft.editId" class="mission-shortcut" type="button" @click="quickMeal">吃饭光盘快捷填入</button>
          <div v-if="isAndroid" class="mission-photo">
            <h3>记录凭证</h3>
            <p>平板新增必须带照片。</p>
            <div class="mission-photo-actions">
              <button type="button" aria-label="拍照" @click="pickNative(CameraSource.Camera)"><span aria-hidden="true">◉</span> {{ preview ? '重新拍照' : '拍照' }}</button>
              <button type="button" aria-label="从相册选择" @click="pickNative(CameraSource.Photos)"><span aria-hidden="true">▤</span> {{ preview ? '更换照片' : '从相册选择' }}</button>
            </div>
          </div>
          <label v-else>照片（可选）
            <input ref="fileInput" type="file" accept=".jpg,.jpeg,.png,.gif,.bmp,image/*" @change="pickWeb" />
          </label>
          <div v-if="preview" class="mission-preview">
            <img :src="preview" alt="待上传照片" />
            <button v-if="isAndroid" type="button" @click="showLocalPhoto = true">预览照片</button>
            <button type="button" @click="clearPhoto">清除照片</button>
          </div>
          <p v-else-if="draft.editId && original?.imagePath">未选择新照片，将保留原照片。</p>
          <p v-else-if="draft.editId">原记录无照片，可保持无照片。</p>
          <button type="submit" class="mission-submit" :disabled="draft.magnitude === undefined || refreshing">{{ submitLabel }}</button>
          <button v-if="draft.editId" type="button" @click="resetForm">取消编辑</button>
        </fieldset>
      </form>
      <p v-if="saving" role="status">正在处理…</p>
      <p v-if="flash" :key="resultKey" role="status" :class="{ 'mission-result': isAndroid && didSave }">
        <span v-if="isAndroid && didSave" aria-hidden="true">✓</span>{{ flash }}
      </p>
      <p v-if="failure" role="alert">{{ failure }}</p>

      <section v-if="unconfirmed && !saving" aria-label="核对写入结果" class="reconcile">
        <h3>{{ unconfirmed.action === 'remove' ? '删除结果待确认' : '保存结果待确认' }}</h3>
        <p>原记录时间：{{ displayInput(unconfirmed.at) }}。{{ unconfirmed.id ? '记录 #' + unconfirmed.id + '。' : '' }}请先核对当天流水，不要直接重提。</p>
        <button type="button" :disabled="checking" @click="checkDay(1)">按记录日期核对</button>
        <p v-if="checkError" role="alert">暂时无法读取该日流水，仍不会发起新的保存。</p>
        <div v-if="review">
          <p>{{ unconfirmed.at.slice(0, 10) }} {{ unconfirmed.type ? recordLabels[unconfirmed.type].replace('手工', '') : '全部' }}流水：{{ review.totalCount }} 笔（第 {{ review.page }} 页）</p>
          <ul v-if="review.items.length">
            <li v-for="record in review.items" :key="record.id">
              #{{ record.id }} · {{ displayTime(record.date) }} · {{ record.reason }} · {{ record.starCount }} 星
              <button v-if="record.imagePath" type="button" @click="openPhoto(record)">查看核对照片</button>
            </li>
          </ul>
          <p v-else>当天没有{{ unconfirmed.type ? recordLabels[unconfirmed.type].replace('手工', '') : '' }}流水。</p>
          <button v-if="review.page > 1" type="button" :disabled="checking" @click="checkDay(review.page - 1)">上一页</button>
          <button v-if="review.page * pageSize < review.totalCount" type="button" :disabled="checking" @click="checkDay(review.page + 1)">下一页</button>
          <button v-if="unconfirmed.action !== 'create' || review.items.some(item => item.reason === unconfirmed?.reason)" type="button" :disabled="checking" @click="finishReview(true)">{{ unconfirmed.action === 'create' ? '我核对已入账，不再提交' : '我核对已完成，不再提交' }}</button>
          <button v-if="allReviewed" type="button" :disabled="checking" @click="finishReview(false)">{{ unconfirmed.action === 'create' ? '我核对未入账，解锁表单' : '我核对未完成，解锁表单' }}</button>
        </div>
      </section>
    </section>

    <section class="meal-panel" aria-label="全部记录流水" :aria-busy="listLoading">
      <h2>记录流水</h2>
      <p v-if="isAndroid">已保存的记录和照片仅供查看，不能编辑或删除。</p>
      <div class="form-grid">
        <label>筛选类型
          <select v-model="filter.type">
            <option value="">全部</option>
            <option v-for="(label, type) in recordLabels" :key="type" :value="type">{{ label }}</option>
          </select>
        </label>
        <label>开始日期<input v-model="filter.start" type="date" /></label>
        <label>结束日期<input v-model="filter.end" type="date" /></label>
      </div>
      <p v-if="listError" role="alert">{{ listError }} <button type="button" @click="loadList(page)">重试读取</button></p>
      <p v-else-if="listLoading" role="status">正在读取流水…</p>
      <p v-else-if="!latest.length">没有符合条件的记录。</p>
      <ul v-else class="record-list">
        <li v-for="record in latest" :key="record.id" :aria-label="'记录 #' + record.id">
          <p>#{{ record.id }} · {{ displayTime(record.date) }} · {{ recordLabels[record.type] }}</p>
          <strong>{{ record.reason }} · {{ record.starCount > 0 ? '+' : '' }}{{ record.starCount }} 星</strong>
          <p v-if="record.notes">{{ record.notes }}</p>
          <button v-if="record.imagePath" type="button" class="photo-button" @click="openPhoto(record)">
            <TayeStoredImage :path="record.imagePath" alt="记录照片" lazy />
            查看照片
          </button>
          <div v-if="canModifyHistory && record.type !== 'Reward'">
            <button type="button" :disabled="locked || listLoading" @click="editRecord(record)">编辑</button>
            <button type="button" :disabled="locked || listLoading" @click="selectedDelete = record">删除</button>
          </div>
          <p v-else-if="record.type === 'Reward'">系统奖励，只读。</p>
        </li>
      </ul>
      <nav v-if="count > pageSize" aria-label="流水分页">
        <button type="button" :disabled="page <= 1 || listLoading" @click="loadList(page - 1)">上一页</button>
        <span> 第 {{ page }} 页 / 共 {{ Math.ceil(count / pageSize) }} 页 </span>
        <button type="button" :disabled="page * pageSize >= count || listLoading" @click="loadList(page + 1)">下一页</button>
      </nav>
    </section>

    <n-modal v-if="canModifyHistory" :show="!!selectedDelete" @update:show="selectedDelete = undefined">
      <n-card title="确认删除记录？" role="alertdialog" aria-label="确认删除记录" style="width: min(90vw, 28rem)">
        <p>删除 #{{ selectedDelete?.id }}「{{ selectedDelete?.reason }}」后，流水会隐藏，星币和任务将重新计算。</p>
        <button type="button" @click="selectedDelete = undefined">返回</button>
        <button type="button" :disabled="saving" @click="confirmDelete">确认删除</button>
      </n-card>
    </n-modal>
    <n-modal v-if="isAndroid" :show="showLocalPhoto && !!preview" @update:show="showLocalPhoto = false">
      <n-card title="待上传照片" role="dialog" aria-label="待上传照片" style="width: min(90vw, 56rem)">
        <img v-if="showLocalPhoto && preview" :src="preview" alt="待上传照片大图" class="full-photo" />
        <button type="button" @click="showLocalPhoto = false">关闭预览</button>
      </n-card>
    </n-modal>
    <n-modal :show="!!fullPhoto" @update:show="fullPhoto = undefined">
      <n-card title="记录照片" role="dialog" aria-label="记录照片" style="width: min(90vw, 56rem)">
        <TayeStoredImage v-if="fullPhoto" :path="fullPhoto" alt="记录大图" image-class="full-photo" />
        <button type="button" @click="fullPhoto = undefined">关闭照片</button>
      </n-card>
    </n-modal>
  </main>
</template>

<script setup lang="ts">
import { Capacitor } from '@capacitor/core'
import { Camera, CameraResultType, CameraSource } from '@capacitor/camera'
import { computed, onMounted, onUnmounted, reactive, ref, watch } from 'vue'
import { RouterLink, useRoute } from 'vue-router'
import TayeStoredImage from '@/components/common/TayeStoredImage.vue'
import { registerTayeBackHandler, registerTayeReadRefresh } from '@/platform/tayeShell'
import { clearCameraDraft, markCameraDraft, restoredMeal } from '@/services/mealCameraRecovery'
import {
  MEAL, businessTimeInput, freshDraft, getMealSummary, getRecord, getRecords, getTemplates,
  isDefiniteValidationFailure, recordLabels, removeRecord, saveRecord, validDateInput, validateDraft,
  validateRecordPhoto, type EditableType, type RecordDraft, type RecordFilter, type StarRecord,
} from '@/services/mealRecords'

interface PendingChange { action: 'create' | 'edit' | 'remove'; at: string; reason: string; type?: EditableType; id?: number }
const pendingKey = 'taye.records.unknown.v1'
function readPending(): PendingChange | undefined {
  try {
    const saved = localStorage.getItem(pendingKey)
    if (!saved) return
    if (validDateInput(saved)) return { action: 'create', at: saved, reason: MEAL, type: 'Gain' }
    const data = JSON.parse(saved) as PendingChange
    if (typeof data.at === 'string' && validDateInput(data.at) && typeof data.reason === 'string' &&
        ['create', 'edit', 'remove'].includes(data.action) &&
        (!data.type || ['Gain', 'Spend', 'Punish'].includes(data.type))) return data
  } catch { /* No valid pending state. */ }
}
function writePending(value?: PendingChange) {
  try {
    if (value) localStorage.setItem(pendingKey, JSON.stringify(value))
    else localStorage.removeItem(pendingKey)
  } catch { /* 当前页面仍保持锁定。 */ }
}

const isAndroid = Capacitor.getPlatform() === 'android'
const canModifyHistory = !isAndroid
const route = useRoute()
const unconfirmed = ref(readPending())
const draft = ref<RecordDraft>(freshDraft())
let initialAt = draft.value.at
let cleanupBack: (() => void) | undefined
let cleanupRefresh: (() => void) | undefined
if (unconfirmed.value) {
  draft.value.at = unconfirmed.value.at
  if (unconfirmed.value.action === 'create') {
    draft.value.type = unconfirmed.value.type ?? 'Gain'
    draft.value.reason = unconfirmed.value.reason
  }
}
const original = ref<StarRecord>()
const formPanel = ref<HTMLElement>()
const fileInput = ref<HTMLInputElement>()
const photo = ref<File>()
const preview = ref('')
const templates = ref<Record<string, number>>({})
const templateCache: Partial<Record<EditableType, Record<string, number>>> = {}
const summary = ref<Awaited<ReturnType<typeof getMealSummary>>>()
const latest = ref<StarRecord[]>([])
const filter = reactive<RecordFilter>({ type: '', start: '', end: '' })
const count = ref(0)
const page = ref(1)
const pageSize = 20
const listLoading = ref(false)
const listError = ref('')
let listAbort: AbortController | undefined
const flash = ref('')
const showLocalPhoto = ref(false)
const didSave = ref(false)
const resultKey = ref(0)
const reportModes = [
  { type: 'Gain', label: '奖励', mark: '+' },
  { type: 'Spend', label: '花费', mark: '−' },
  { type: 'Punish', label: '惩罚', mark: '!' },
] as const
const failure = ref('')
const saving = ref(false)
const picking = ref(false)
const loadingEdit = ref(false)
const refreshing = ref(false)
const refreshError = ref(false)
const templateFailed = ref(false)
const checking = ref(false)
const checkError = ref(false)
const review = ref<{ items: StarRecord[]; page: number; totalCount: number }>()
const reviewedThrough = ref(0)
const selectedDelete = ref<StarRecord>()
const fullPhoto = ref<string>()
const locked = computed(() => saving.value || picking.value || loadingEdit.value || !!unconfirmed.value)
const allReviewed = computed(() => !!review.value && reviewedThrough.value * pageSize >= review.value.totalCount)
const submitLabel = computed(() => draft.value.editId ? '保存修改' : draft.value.type === 'Gain' && draft.value.reason === MEAL ? '保存光盘记录' : '保存记录')
const dateFormatter = new Intl.DateTimeFormat('zh-CN', {
  timeZone: 'Asia/Shanghai', month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit',
})

function displayInput(value: string) { return value.replace('T', ' ') }
function displayTime(value: string) {
  const dt = new Date(value)
  return Number.isFinite(dt.getTime()) ? dateFormatter.format(dt) : '时间未知'
}
function openPhoto(record: StarRecord) {
  fullPhoto.value = record.imagePath ?? undefined
}
function clearPhoto() {
  showLocalPhoto.value = false
  if (preview.value) URL.revokeObjectURL(preview.value)
  preview.value = ''
  photo.value = undefined
  if (fileInput.value) fileInput.value.value = ''
}
async function acceptPhoto(file: File) {
  let next = file
  if (validateRecordPhoto(file) && file.type.startsWith('image/')) {
    try {
      const bitmap = await createImageBitmap(file)
      try {
        const canvas = document.createElement('canvas')
        const scale = Math.min(1, 1600 / Math.max(bitmap.width, bitmap.height))
        canvas.width = Math.max(1, Math.round(bitmap.width * scale))
        canvas.height = Math.max(1, Math.round(bitmap.height * scale))
        const ctx = canvas.getContext('2d')
        if (!ctx) throw new Error('无法转换图片')
        ctx.fillStyle = '#fff'
        ctx.fillRect(0, 0, canvas.width, canvas.height)
        ctx.drawImage(bitmap, 0, 0, canvas.width, canvas.height)
        const blob = await new Promise<Blob | null>(done => canvas.toBlob(done, 'image/jpeg', 0.82))
        if (blob) next = new File([blob], 'record.jpg', { type: 'image/jpeg' })
      } finally { bitmap.close() }
    } catch { /* 原文件若不符合要求，显示提示。 */ }
  }
  const invalid = validateRecordPhoto(next)
  if (invalid) { failure.value = invalid; return false }
  if (preview.value) URL.revokeObjectURL(preview.value)
  photo.value = next
  preview.value = URL.createObjectURL(next)
  failure.value = ''
  return true
}
async function pickWeb(event: Event) {
  const input = event.target as HTMLInputElement
  const file = input.files?.[0]
  if (!file || locked.value) return
  picking.value = true
  try { if (!await acceptPhoto(file)) input.value = '' }
  finally { picking.value = false }
}
async function acceptNativePhoto(webPath: string, format: string) {
  const response = await fetch(webPath)
  if (!response.ok) throw new Error('照片读取失败')
  const blob = await response.blob()
  const extension = format.toLowerCase() === 'jpeg' ? 'jpg' : format.toLowerCase()
  return acceptPhoto(new File([blob], 'meal.' + extension, { type: blob.type }))
}
async function pickNative(source: CameraSource) {
  if (locked.value) return
  picking.value = true
  failure.value = ''
  markCameraDraft(draft.value)
  try {
    const result = await Camera.getPhoto({ source, resultType: CameraResultType.Uri, quality: 85, saveToGallery: false })
    if (!result.webPath) throw new Error('照片路径缺失')
    await acceptNativePhoto(result.webPath, result.format)
  } catch { failure.value = '未取得照片。可以重拍或从相册选择。' }
  finally { clearCameraDraft(); picking.value = false }
}
watch(restoredMeal, async restored => {
  if (!restored) return
  restoredMeal.value = undefined
  if (locked.value || (isAndroid && restored.draft?.editId !== undefined)) return
  if (restored.draft) draft.value = restored.draft
  else draft.value.at = restored.at
  original.value = undefined
  picking.value = true
  try {
    if (!restored.file) throw new Error('照片路径缺失')
    if (await acceptNativePhoto(restored.file.webPath, restored.file.format))
      didSave.value = false
      flash.value = '已恢复未保存的记录和照片，请检查后手动保存。'
  } catch { failure.value = '已恢复记录时间，但没能恢复照片。请重拍或从相册选择。' }
  finally { picking.value = false }
}, { immediate: true })

let templateRequest = 0
async function loadTemplates() {
  const type = draft.value.type
  const request = ++templateRequest
  templateFailed.value = false
  templates.value = templateCache[type] ?? {}
  try {
    const result = templateCache[type] ?? await getTemplates(type)
    templateCache[type] = result
    if (request !== templateRequest) return
    templates.value = result
    if (!draft.value.editId && draft.value.magnitude === undefined && draft.value.reason in result)
      draft.value.magnitude = Math.abs(result[draft.value.reason] ?? 0) || undefined
  } catch { if (request === templateRequest) templateFailed.value = true }
}
function selectRecordType(type: EditableType) {
  if (locked.value || type === draft.value.type) return
  draft.value.type = type
  draft.value.reason = ''
  draft.value.magnitude = undefined
}
function changeType(event: Event) {
  selectRecordType((event.target as HTMLSelectElement).value as EditableType)
}
function nudgeStars(step: number) {
  if (locked.value) return
  const current = Math.trunc(Number(draft.value.magnitude) || 0)
  draft.value.magnitude = Math.min(1000, Math.max(1, current + step))
}
function chooseTemplate(event: Event) {
  const reason = (event.target as HTMLSelectElement).value
  if (!reason) return
  draft.value.reason = reason
  draft.value.magnitude = Math.abs(templates.value[reason] ?? 0) || undefined
}
function quickMeal() {
  draft.value.type = 'Gain'
  draft.value.reason = MEAL
  const value = templateCache.Gain?.[MEAL]
  draft.value.magnitude = value && value > 0 ? value : undefined
  if (!value) void loadTemplates()
}
function resetForm() {
  clearPhoto()
  original.value = undefined
  const value = templateCache.Gain?.[MEAL]
  draft.value = freshDraft(value && value > 0 ? value : undefined)
  initialAt = draft.value.at
}

async function loadList(target = 1) {
  listAbort?.abort()
  const controller = new AbortController()
  listAbort = controller
  const selected = { ...filter }
  listError.value = ''
  listLoading.value = false
  if ((selected.start && !validDateInput(selected.start + 'T00:00')) ||
      (selected.end && !validDateInput(selected.end + 'T00:00')) ||
      (selected.start && selected.end && selected.start > selected.end)) {
    listError.value = '请检查日期范围。'
    return
  }
  listLoading.value = true
  try {
    const data = await getRecords(selected, target, controller.signal)
    if (listAbort !== controller) return
    if (data.totalCount > 0 && !data.items.length && target > 1) {
      return loadList(Math.ceil(data.totalCount / pageSize))
    }
    latest.value = data.items
    count.value = data.totalCount
    page.value = target
  } catch {
    if (listAbort === controller) listError.value = '暂时无法读取流水。'
  } finally { if (listAbort === controller) listLoading.value = false }
}
async function refresh() {
  if (refreshing.value) return
  refreshing.value = true
  refreshError.value = false
  try {
    const [newSummary] = await Promise.allSettled([getMealSummary(), loadList(page.value)])
    if (newSummary.status === 'fulfilled') summary.value = newSummary.value
    refreshError.value = newSummary.status === 'rejected' || !!listError.value
  } finally { refreshing.value = false }
}
async function editRecord(record: StarRecord) {
  if (!canModifyHistory || locked.value || record.type === 'Reward') return
  loadingEdit.value = true
  failure.value = ''
  try {
    const current = await getRecord(record.id)
    if (current.type === 'Reward') return
    const date = new Date(current.date)
    if (!Number.isFinite(date.getTime())) throw new Error('记录日期无效')
    clearPhoto()
    original.value = current
    draft.value = {
      at: businessTimeInput(date), editId: current.id, type: current.type,
      reason: current.reason, magnitude: Math.abs(current.starCount), notes: current.notes ?? '',
    }
    formPanel.value?.focus()
  } catch { failure.value = '暂时无法读取原记录，请重试。' }
  finally { loadingEdit.value = false }
}

async function mutate(change: PendingChange, operation: () => Promise<string>, reset: boolean) {
  if ((!canModifyHistory && change.action !== 'create') || locked.value || refreshing.value) return
  const existing = readPending()
  if (existing) { unconfirmed.value = existing; return }
  flash.value = ''
  didSave.value = false
  failure.value = ''
  saving.value = true
  unconfirmed.value = change
  writePending(change)
  try {
    flash.value = await operation()
    didSave.value = change.action !== 'remove'
    resultKey.value++
    unconfirmed.value = undefined
    writePending()
    if (reset) resetForm()
    await refresh()
  } catch (error) {
    if (isDefiniteValidationFailure(error)) {
      unconfirmed.value = undefined
      writePending()
      failure.value = '服务未接受这次操作。请检查内容或刷新流水后再试。'
    }
  } finally { saving.value = false }
}
async function submit() {
  if (locked.value || refreshing.value) return
  if (!canModifyHistory && draft.value.editId !== undefined) {
    resetForm()
    failure.value = '历史记录仅供查看；已退出旧版编辑。'
    return
  }
  failure.value = validateDraft(draft.value, photo.value, isAndroid) ?? ''
  if (failure.value) return
  const captured = { ...draft.value }
  const capturedPhoto = photo.value
  await mutate({ action: captured.editId ? 'edit' : 'create', at: captured.at, id: captured.editId, reason: captured.reason.trim(), type: captured.editId ? undefined : captured.type }, async () => {
    const saved = await saveRecord(captured, capturedPhoto)
    return '已保存：' + saved.reason + ' #' + saved.id + '。'
  }, true)
}
async function confirmDelete() {
  const record = selectedDelete.value
  if (!canModifyHistory || !record || record.type === 'Reward' || locked.value || refreshing.value) return
  const date = new Date(record.date)
  if (!Number.isFinite(date.getTime())) {
    failure.value = '原记录日期无效，无法核对删除结果。'
    return
  }
  selectedDelete.value = undefined
  await mutate({ action: 'remove', at: businessTimeInput(date), id: record.id, reason: record.reason }, async () => {
    await removeRecord(record.id)
    return '已删除记录 #' + record.id + '。'
  }, draft.value.editId === record.id)
}
async function checkDay(target: number) {
  const change = unconfirmed.value
  if (!change || checking.value) return
  checking.value = true
  checkError.value = false
  if (target === 1) reviewedThrough.value = 0
  try {
    const day = change.at.slice(0, 10)
    const data = await getRecords({ start: day, end: day, type: change.type ?? '' }, target)
    review.value = { ...data, page: target }
    if (target === reviewedThrough.value + 1) reviewedThrough.value = target
  } catch {
    checkError.value = true
    review.value = undefined
    reviewedThrough.value = 0
  } finally { checking.value = false }
}
async function finishReview(found: boolean) {
  if (checking.value || !review.value || (!found && !allReviewed.value)) return
  const reviewRecords = review.value.items
  const prior = unconfirmed.value
  unconfirmed.value = undefined
  writePending()
  review.value = undefined
  reviewedThrough.value = 0
  if (found) {
    resetForm()
    flash.value = '已按你的核对结果关闭待确认记录，没有再次提交。'
    await refresh()
  } else if (!canModifyHistory && prior && prior.action !== 'create') {
    resetForm()
    flash.value = '已关闭旧版待确认操作，没有修改记录。'
  } else {
    flash.value = prior?.action === 'remove'
      ? '已解锁。若仍需删除，请在流水中重新选择记录。'
      : '表单已解锁。核对无误后，可手动重新操作。'
    if (prior?.action === 'edit' && prior.id && draft.value.editId !== prior.id) {
      const original = reviewRecords.find(record => record.id === prior.id)
      if (original) await editRecord(original)
    }
  }
}
watch(() => draft.value.type, () => { void loadTemplates() })
watch(filter, () => { void loadList(1) })
watch(() => route.query.new, value => { if (value === '1' && !locked.value) formPanel.value?.focus() })
onMounted(() => {
  void loadTemplates()
  void refresh()
  if (route.query.new === '1') formPanel.value?.focus()
  cleanupBack = registerTayeBackHandler(() => {
    if (showLocalPhoto.value) { showLocalPhoto.value = false; return true }
    if (fullPhoto.value) { fullPhoto.value = undefined; return true }
    if (selectedDelete.value) { selectedDelete.value = undefined; return true }
    if (saving.value || picking.value || checking.value) return true
    if (unconfirmed.value) return !window.confirm('有一笔结果待确认；离开不会重新提交。确定返回？')
    const changed = draft.value.editId || photo.value || draft.value.notes || draft.value.type !== 'Gain' ||
      draft.value.reason !== MEAL || draft.value.at !== initialAt ||
      draft.value.magnitude !== templateCache.Gain?.[MEAL]
    if (!changed) return false
    if (window.confirm('要丢弃未保存的记录吗？')) resetForm()
    return true
  })
  cleanupRefresh = registerTayeReadRefresh(async () => {
    await refresh()
    if (unconfirmed.value && review.value) await checkDay(review.value.page)
  })
})
onUnmounted(() => {
  cleanupBack?.()
  cleanupRefresh?.()
  listAbort?.abort()
  if (preview.value) URL.revokeObjectURL(preview.value)
})
</script>

<style scoped src="./mission-report.css"></style>

<style scoped>
.meal-page { margin: auto; max-width: 52rem; padding: 1rem; color: #eee; }
.meal-panel { margin: 1rem 0; padding: 1rem; border: 1px solid #475569; border-radius: 0.75rem; background: #172033; }
.form-grid { display: grid; gap: 0.35rem 0.75rem; grid-template-columns: repeat(auto-fit, minmax(min(15rem, 100%), 1fr)); }
fieldset { border: 0; padding: 0; min-width: 0; }
label { display: grid; gap: 0.25rem; margin-block: 0.35rem; }
button, input, select, textarea { font: inherit; }
input, select, textarea { min-width: 0; max-width: 100%; color-scheme: dark; }
button { min-height: 2.5rem; margin: 0.25rem; }
img { display: block; max-width: 100%; max-height: 12rem; object-fit: contain; margin-block: 0.5rem; }
.record-list { padding-left: 0; list-style: none; }
.record-list li { border-bottom: 1px solid #475569; padding: 0.5rem 0; }
.photo-button :deep(img) { max-height: 6rem; }
:deep(.full-photo) { width: 100%; max-height: 72vh; }
.reconcile { margin-top: 1rem; padding: 0.75rem; border: 1px solid #b79441; border-radius: 0.5rem; }
a { color: #9fd8ff; }
</style>
