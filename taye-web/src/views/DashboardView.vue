<template>
  <NativeCommandCenter v-if="isNativeAndroid" />
  <div v-else class="dashboard-container">
    <section class="section-hero">
      <HeroProfile v-if="heroData" :data="heroData" @view-crafting="scrollToCrafting" @refresh-data="handleRefresh" />
      <p v-else-if="!hasReadErrors" role="status">正在加载资料…</p>
      <div v-if="hasReadErrors" role="alert" class="notice">
        部分首页数据加载失败。
        <n-button size="small" @click="handleRefresh">重试</n-button>
      </div>
      <RouterLink to="/records?new=1" class="quick-record">快速记一笔</RouterLink>
    </section>

    <StatsStrip v-if="statistics" :stats="statistics" />
    <section class="section-main">
      <DailyTasks v-if="tasksData" :data="tasksData" />
      <div ref="crafting">
        <RecipeBook :key="refreshCount" />
      </div>
    </section>
    <section class="section-bottom">
      <ActivityTimeline :key="refreshCount" />
      <AchievementWall :key="refreshCount" />
    </section>
  </div>
</template>

<script setup lang="ts">
import { onMounted, onUnmounted, ref } from 'vue'
import { Capacitor } from '@capacitor/core'
import NativeCommandCenter from '@/components/dashboard/NativeCommandCenter.vue'
import { registerTayeReadRefresh } from '@/platform/tayeShell'
import HeroProfile from '@/components/dashboard/HeroProfile.vue'
import DailyTasks from '@/components/dashboard/DailyTasks.vue'
import AchievementWall from '@/components/dashboard/AchievementWall.vue'
import ActivityTimeline from '@/components/dashboard/ActivityTimeline.vue'
import RecipeBook from '@/components/dashboard/RecipeBook.vue'
import StatsStrip from '@/components/dashboard/StatsStrip.vue'
import type { HeroProfileData, StarStatistics, TasksData } from '@/types/dashboard'
import { dashboardApi } from '@/services/api'

const isNativeAndroid = Capacitor.getPlatform() === 'android'
const heroData = ref<HeroProfileData>()
const tasksData = ref<TasksData>()
const statistics = ref<StarStatistics>()
const crafting = ref<HTMLElement>()
const refreshCount = ref(0)
const hasReadErrors = ref(false)
let loadSequence = 0

function scrollToCrafting() {
  crafting.value?.scrollIntoView({ behavior: 'smooth', block: 'start' })
}

async function handleRefresh() {
  const ticket = ++loadSequence
  if (ticket > 1) refreshCount.value += 1
  const [profile, tasks, stats] = await Promise.allSettled([
    dashboardApi.getProfile(), dashboardApi.getTasks(), dashboardApi.getStatistics(),
  ])
  if (ticket !== loadSequence) return
  if (profile.status === 'fulfilled') heroData.value = profile.value
  if (tasks.status === 'fulfilled') tasksData.value = tasks.value
  if (stats.status === 'fulfilled') statistics.value = stats.value
  hasReadErrors.value = [profile, tasks, stats].some(result => result.status === 'rejected')
}

const stopReconnect = isNativeAndroid ? undefined : registerTayeReadRefresh(handleRefresh)
onMounted(() => { if (!isNativeAndroid) void handleRefresh() })
onUnmounted(() => { stopReconnect?.(); loadSequence += 1 })
</script>

<style scoped>
.dashboard-container {
  min-height: 100vh;
  background: #0f172a;
  padding: 20px;
  max-width: 100%;
  overflow-x: hidden;
  margin: 0 auto;
}
.section-hero { margin-bottom: 16px; }
.quick-record { color: #9fd8ff; display: inline-block; padding: 10px 0; }
.notice { color: #fda4af; }
.section-main, .section-bottom { display: grid; grid-template-columns: minmax(0, 2fr) minmax(0, 1fr); gap: 20px; }
.section-main { margin-bottom: 24px; }
@media (max-width: 992px) {
  .section-main, .section-bottom { grid-template-columns: minmax(0, 1fr); }
}
@media (max-width: 600px) {
  .dashboard-container { padding: 12px; }
  .section-main, .section-bottom { gap: 16px; }
}
</style>
