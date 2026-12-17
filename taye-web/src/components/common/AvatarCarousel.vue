<template>
  <div class="avatar-carousel" @click="next">
    <Transition name="fade" mode="out-in">
      <img :key="currentSrc" :src="currentSrc" :alt="alt" class="avatar-image" @error="handleImageError" />
    </Transition>
    <div v-if="availableImages.length > 1" class="indicators">
      <span v-for="(_, i) in availableImages" :key="i" class="dot" :class="{ active: i === currentIndex }" />
    </div>
    <div class="hint" v-if="availableImages.length > 1">点击切换</div>
  </div>
</template>

<script setup lang="ts">
import { ref, computed, onMounted, onUnmounted, watch } from 'vue'

const props = defineProps<{
  images: string[]
  alt?: string
  interval?: number
}>()

const currentIndex = ref(0)
let timer: ReturnType<typeof setInterval> | null = null
const failedImages = ref<Set<string>>(new Set())

const availableImages = computed(() => {
  return props.images.filter(img => !failedImages.value.has(img))
})

const currentSrc = computed(() => {
  const available = availableImages.value
  if (available.length === 0) return import.meta.env.BASE_URL + 'avatar/taye.svg'
  return available[currentIndex.value] || available[0]
})

watch(availableImages, (newAvailable) => {
  if (newAvailable.length === 0) return
  if (currentIndex.value >= newAvailable.length) {
    currentIndex.value = 0
  }
})

const next = () => {
  const available = availableImages.value
  if (available.length <= 1) return
  currentIndex.value = (currentIndex.value + 1) % available.length
}

const handleImageError = (e: Event) => {
  const img = e.target as HTMLImageElement
  failedImages.value.add(img.getAttribute('src') || currentSrc.value || '')
}

const startAutoPlay = () => {
  const available = availableImages.value
  if (available.length <= 1 || props.interval === 0) return
  timer = setInterval(next, props.interval || 5000)
}

const stopAutoPlay = () => {
  if (timer) {
    clearInterval(timer)
    timer = null
  }
}

onMounted(() => startAutoPlay())
onUnmounted(() => stopAutoPlay())
</script>

<style scoped>
.avatar-carousel {
  position: relative;
  width: 88px;
  height: 88px;
  border-radius: 50%;
  overflow: hidden;
  cursor: pointer;
  flex-shrink: 0;
}

.avatar-image {
  width: 100%;
  height: 100%;
  object-fit: cover;
  border-radius: 50%;
  display: block;
}

.fade-enter-active,
.fade-leave-active {
  transition: opacity 0.6s ease;
}

.fade-enter-from,
.fade-leave-to {
  opacity: 0;
}

.indicators {
  position: absolute;
  bottom: -6px;
  left: 50%;
  transform: translateX(-50%);
  display: flex;
  gap: 4px;
  padding: 2px 6px;
  background: rgba(0, 0, 0, 0.4);
  border-radius: 10px;
  backdrop-filter: blur(4px);
}

.dot {
  width: 6px;
  height: 6px;
  border-radius: 50%;
  background: rgba(255, 255, 255, 0.3);
  transition: all 0.3s;
}

.dot.active {
  background: #fbbf24;
  width: 14px;
  border-radius: 3px;
}

.hint {
  position: absolute;
  bottom: -24px;
  left: 50%;
  transform: translateX(-50%);
  font-size: 10px;
  color: #94a3b8;
  opacity: 0.6;
  white-space: nowrap;
  pointer-events: none;
}
</style>
