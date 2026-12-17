<template>
  <section class="achievements" aria-labelledby="achievement-title">
    <h1 id="achievement-title">成就</h1>
    <AchievementBrowser />
  </section>
</template>

<script setup lang="ts">
import AchievementBrowser from '@/components/dashboard/AchievementBrowser.vue'
</script>

<style scoped>
.achievements {
  margin: 16px auto;
  max-width: 960px;
  padding: 20px;
  color: #e2e8f0;
  background: #1e293b;
  border-radius: 14px;
}
</style>
