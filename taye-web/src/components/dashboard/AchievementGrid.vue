<template>
  <div class="achievement-grid">
    <AchievementCard v-for="item in visibleItems" :key="item.id" :achievement="item" />
  </div>
</template>

<script setup lang="ts">
import { computed } from 'vue'
import AchievementCard from './AchievementCard.vue'
import type { Achievement } from '@/types/dashboard'

const props = defineProps<{ items: Achievement[]; limit?: number }>()
const visibleItems = computed(() => props.items.filter(item => !item.isHidden).slice(0, props.limit))
</script>

<style scoped>
.achievement-grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(130px, 1fr)); gap: 10px; }
</style>
