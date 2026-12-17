<template>
  <n-card :bordered="false" class="module-card">
    <template #header>
      <div class="card-header">
        <span>🏆 成就墙</span>
        <RouterLink to="/achievements">查看全部成就</RouterLink>
      </div>
    </template>
    <AchievementBrowser :limit="6" />
  </n-card>
</template>

<script setup lang="ts">
import AchievementBrowser from './AchievementBrowser.vue'
</script>

<style scoped>
.module-card { background: #1e293b !important; border-radius: 12px !important; }
.card-header { display: flex; align-items: center; gap: 8px; justify-content: space-between; }
a { color: #9fd8ff; font-size: 0.9rem; }
</style>
