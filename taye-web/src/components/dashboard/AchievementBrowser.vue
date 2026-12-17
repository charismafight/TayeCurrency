<template>
  <p v-if="loading" role="status">正在加载成就…</p>
  <div v-else-if="failed" role="alert">
    成就加载失败。 <n-button size="small" @click="load">重试</n-button>
  </div>
  <template v-else>
    <p>{{ unlockedCount }}/{{ items.length }} 已解锁</p>
    <div v-if="categories.length > 1" class="categories" aria-label="成就分类">
      <button v-for="category in categories" :key="category ?? 'all'" type="button"
        :aria-pressed="category === activeCategory" @click="activeCategory = category">
        {{ category ?? '全部' }}
      </button>
    </div>
    <AchievementGrid v-if="filtered.length" :items="filtered" :limit="limit" />
    <p v-else role="status">暂无成就</p>
  </template>
</template>

<script setup lang="ts">
import { computed, onMounted, onUnmounted, ref } from 'vue'
import { registerTayeReadRefresh } from '@/platform/tayeShell'
import { achievementsApi } from '@/services/api'
import type { Achievement } from '@/types/dashboard'
import AchievementGrid from './AchievementGrid.vue'

const props = defineProps<{ limit?: number }>()
const items = ref<Achievement[]>([])
const loading = ref(true)
const failed = ref(false)
const activeCategory = ref<string | null>(null)
const categories = computed(() => [null, ...new Set(items.value.map(item => item.category).filter(Boolean))])
const filtered = computed(() => items.value.filter(item => activeCategory.value === null || item.category === activeCategory.value))
const unlockedCount = computed(() => items.value.filter(item => item.isUnlocked).length)
let loadSequence = 0

async function load() {
  const ticket = ++loadSequence
  loading.value = true
  failed.value = false
  try {
    const result = await achievementsApi.list()
    if (ticket !== loadSequence) return
    items.value = result.filter(item => !item.isHidden)
    if (!categories.value.includes(activeCategory.value)) activeCategory.value = null
  } catch {
    if (ticket === loadSequence) failed.value = true
  } finally {
    if (ticket === loadSequence) loading.value = false
  }
}

const stopReconnect = props.limit === undefined ? registerTayeReadRefresh(load) : undefined
onMounted(load)
onUnmounted(() => { stopReconnect?.(); loadSequence += 1 })
</script>

<style scoped>
.categories { display: flex; flex-wrap: wrap; gap: 8px; margin-bottom: 12px; }
button {
  background: #0f172a;
  color: #cbd5e1;
  border: 1px solid #475569;
  border-radius: 16px;
  padding: 5px 14px;
  cursor: pointer;
}
button[aria-pressed="true"] { border-color: #fbbf24; color: #fbbf24; }
</style>
