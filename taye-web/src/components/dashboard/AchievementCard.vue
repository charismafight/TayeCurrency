<template>
  <article class="achievement-card" :class="{ unlocked: achievement.isUnlocked, maxed }">
    <span class="icon" aria-hidden="true">{{ achievement.icon }}</span>
    <h3>{{ achievement.name }}</h3>
    <p v-if="title" class="title">🏅 {{ title }}</p>
    <p v-else>未解锁</p>
    <p v-if="achievement.nextMilestoneCount !== null">
      {{ achievement.currentCount }} / {{ achievement.nextMilestoneCount }}
    </p>
    <p v-else-if="maxed" class="title">🏆 已满级</p>
    <p v-if="achievement.nextMilestoneTitle && achievement.nextMilestoneCount !== null">
      下一目标：{{ achievement.nextMilestoneTitle }}
    </p>
  </article>
</template>

<script setup lang="ts">
import { computed } from 'vue'
import type { Achievement } from '@/types/dashboard'

const props = defineProps<{ achievement: Achievement }>()
const maxed = computed(() => props.achievement.isUnlocked && props.achievement.nextMilestoneCount === null)
const title = computed(() => props.achievement.isUnlocked
  ? props.achievement.milestones[props.achievement.unlockedMilestoneIndex]?.title
  : undefined)
</script>

<style scoped>
.achievement-card {
  display: flex;
  flex-direction: column;
  gap: 4px;
  align-items: center;
  text-align: center;
  background: #0f172a;
  border: 2px solid #334155;
  color: #cbd5e1;
  padding: 10px;
  border-radius: 10px;
}
.unlocked { border-color: #fbbf24; }
.maxed { border-color: #4ade80; }
.icon { font-size: 26px; }
h3, p { margin: 0; overflow-wrap: anywhere; }
h3 { font-size: 1rem; color: #e2e8f0; }
.title { color: #fbbf24; }
</style>
