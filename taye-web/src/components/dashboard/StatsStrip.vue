<template>
  <dl class="stats-strip" aria-label="星币统计">
    <div><dt>当前余额</dt><dd>{{ stats.currentBalance }} 星</dd></div>
    <div><dt>累计消费</dt><dd>{{ stats.totalSpend }} 星</dd></div>
    <div><dt>可用游戏时间</dt><dd>{{ stats.gameMinutes }} 分钟</dd></div>
  </dl>
</template>

<script setup lang="ts">
import type { StarStatistics } from '@/types/dashboard'

defineProps<{ stats: StarStatistics }>()
</script>

<style scoped>
.stats-strip {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(100px, 1fr));
  gap: 10px;
  margin: 0 0 20px;
}
.stats-strip div { border-radius: 12px; background: #1e293b; padding: 12px; }
dt { color: #aab9ca; }
dd { margin: 0; color: #fbbf24; font-size: 1.15rem; font-weight: 700; }
</style>
