<template>
  <span ref="host" class="stored-photo">
    <img
      v-if="objectUrl"
      :src="objectUrl"
      :alt="alt"
      :class="imageClass"
      @error="showError"
    />
    <span v-else-if="failed && !lazy" role="status">暂时无法读取照片。</span>
    <span v-else-if="visible && !lazy" role="status">正在读取照片…</span>
  </span>
</template>

<script setup lang="ts">
import { Capacitor } from '@capacitor/core'
import { onMounted, onUnmounted, ref, watch } from 'vue'
import { API_BASE_URL } from '@/config'
import { fetchProtectedPhoto } from '@/services/protectedPhoto'
import { getAccessToken, invalidateToken } from '@/stores/auth'

const props = defineProps<{ path: string; alt: string; lazy?: boolean; imageClass?: string }>()
const host = ref<HTMLElement>()
const visible = ref(!props.lazy)
const objectUrl = ref<string>()
const failed = ref(false)
let observer: IntersectionObserver | undefined

function clearUrl() {
  if (objectUrl.value) URL.revokeObjectURL(objectUrl.value)
  objectUrl.value = undefined
}

function showError() {
  clearUrl()
  failed.value = true
}

watch([() => props.path, getAccessToken, visible], ([path, token, inView], _before, onCleanup) => {
  clearUrl()
  failed.value = false
  if (!token || !inView) return
  const request = new AbortController()
  onCleanup(() => {
    request.abort()
    clearUrl()
  })
  void fetchProtectedPhoto(path, {
    apiBase: API_BASE_URL,
    pageOrigin: window.location.origin,
    httpsOnly: Capacitor.getPlatform() === 'android',
    token,
    signal: request.signal,
    unauthorized: () => invalidateToken(token),
  }).then(blob => {
    if (!request.signal.aborted && token === getAccessToken()) {
      objectUrl.value = URL.createObjectURL(blob)
    }
  }).catch(() => {
    if (!request.signal.aborted && token === getAccessToken()) failed.value = true
  })
}, { immediate: true, flush: 'sync' })

onMounted(() => {
  if (!props.lazy || !host.value || !('IntersectionObserver' in window)) {
    visible.value = true
    return
  }
  observer = new IntersectionObserver(entries => {
    if (!entries.some(entry => entry.isIntersecting)) return
    visible.value = true
    observer?.disconnect()
  }, { rootMargin: '160px' })
  observer.observe(host.value)
})
onUnmounted(() => {
  observer?.disconnect()
  clearUrl()
})
</script>

<style scoped>
.stored-photo { display: block; min-height: 1px; }
img { display: block; max-width: 100%; margin: auto; object-fit: contain; }
</style>
