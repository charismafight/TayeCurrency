<template>
  <main class="mission" data-testid="native-command-center" aria-labelledby="mission-title">
    <header class="console-header">
      <div>
        <p class="kicker"><span class="kicker-dot" aria-hidden="true"></span> TAYE&nbsp; / &nbsp;星星工坊</p>
        <h1 id="mission-title">星际任务控制台</h1>
      </div>
      <button class="touch-button refresh" type="button" @click="load" :disabled="busy" :aria-label="busy ? '正在同步' : '刷新'">
        <svg viewBox="0 0 24 24" fill="none" aria-hidden="true"><path d="M20 7v5h-5M4 17v-5h5M6.7 7a7 7 0 0 1 11.6-1L20 9M4 15l1.7 3a7 7 0 0 0 11.6-1" /></svg>
        <span>{{ busy ? '同步中' : '刷新' }}</span>
      </button>
    </header>

    <section class="hero surface" aria-label="星币和等级">
      <div class="hero-readout">
        <p class="readout-label">我的星币余额</p>
        <p class="balance" data-testid="native-star-balance">
          <span>{{ shownBalance }}</span><span class="balance-unit">星</span>
        </p>
        <p v-if="streak" class="streak" data-testid="native-streak"><span aria-hidden="true">✧</span> {{ streak }}</p>
        <p v-if="!statistics && !profile" class="muted">{{ loadingLabel('profile', '星币余额') }}</p>
        <div class="hero-stats">
          <div><span>累计扣除</span><strong>{{ number(statistics?.totalSpend) }}</strong></div>
          <div><span>可用游戏时间</span><strong>{{ number(statistics?.gameMinutes) }} <small>分钟</small></strong></div>
        </div>
        <RouterLink to="/records?new=1" class="touch-button launch">
          <svg viewBox="0 0 24 24" fill="none" aria-hidden="true"><path d="M12 5v14M5 12h14" /></svg>
          快速记一笔
        </RouterLink>
      </div>
      <div class="hero-right">
        <div class="orbit" aria-hidden="true">
          <svg viewBox="0 0 290 204" fill="none">
            <defs>
              <radialGradient id="mission-orbit-core">
                <stop offset="0" stop-color="#ffebad" stop-opacity=".4"/>
                <stop offset="1" stop-color="#ffae64" stop-opacity="0"/>
              </radialGradient>
              <linearGradient id="mission-orbit-star" x1="101" y1="50" x2="176" y2="151" gradientUnits="userSpaceOnUse">
                <stop stop-color="#fff0b5"/><stop offset=".50" stop-color="#ffcb70"/><stop offset="1" stop-color="#ee8e49"/>
              </linearGradient>
            </defs>
            <circle cx="145" cy="100" r="77" fill="url(#mission-orbit-core)"/>
            <ellipse class="orbit-track" cx="145" cy="100" rx="113" ry="47" transform="rotate(-19 145 100)"/>
            <ellipse class="orbit-track orbit-secondary" cx="145" cy="100" rx="93" ry="60" transform="rotate(32 145 100)"/>
            <circle cx="145" cy="100" r="73" stroke="#7cb0dc" stroke-opacity=".24" stroke-dasharray="2 8"/>
            <g class="orbiter">
              <path d="m145 55 13 30 32 3-25 21 8 32-28-17-28 17 8-32-25-21 32-3z" fill="url(#mission-orbit-star)" stroke="#fff2bc" stroke-width="1.4"/>
              <path d="m145 55 1 48 44-15-32-3zM146 103l27 38-28-17-28 17zM125 109l-25-21 46 15-29 38z" fill="#ad5b37" opacity=".27"/>
              <path d="M145 59v41l-38-11" stroke="#fff3cf" stroke-opacity=".68"/>
            </g>
            <circle class="spark" cx="50" cy="130" r="4" fill="#80f5dc"/><circle class="spark spark-delayed" cx="232" cy="70" r="3" fill="#ffcf79"/>
            <path d="M42 42v15m-7-7h14m190 102v12m-6-6h12M207 27v8m-4-4h8" stroke="#a4cef7" stroke-opacity=".76"/>
          </svg>
        </div>
        <div v-if="profile" class="rank-module">
          <div class="rank-label"><strong>等级 {{ number(profile.levelNumber) }}</strong><span>{{ profile.rank || '任务员' }}</span></div>
          <progress v-if="rankPercent !== undefined" :value="rankPercent" max="100" aria-label="等级经验进度"></progress>
          <p v-if="rankPercent !== undefined" class="muted">{{ rankPercent }}%<template v-if="profile.nextRank"> · 下一等级：{{ profile.nextRank }}</template></p>
        </div>
      </div>
    </section>
    <p v-if="errorCount" class="sync-warning" role="status">有 {{ errorCount }} 项数据暂未同步。可刷新重试；已显示的数据可能不是最新。</p>

    <div class="console-grid">
      <section class="surface console-panel">
        <div class="panel-header">
          <div><p class="kicker">MISSION&nbsp; / &nbsp;01</p><h2>今日任务</h2></div>
          <span v-if="taskRows.length" class="pill">已完成 {{ completed }} / {{ taskRows.length }}</span>
        </div>
        <ul v-if="taskRows.length" class="task-list">
          <li v-for="task in taskRows" :key="task.id" class="task">
            <span class="task-mark" :class="{ complete: task.isCompleted }" aria-hidden="true">{{ task.isCompleted ? '✓' : '◆' }}</span>
            <div class="task-body">
              <div><strong>{{ task.name || '每日任务' }}</strong>
                <span>{{ task.isCompleted ? '已完成' : (task.target > 0 ? number(task.current) + ' / ' + number(task.target) : '进行中') }}</span></div>
              <progress v-if="task.target > 0 && Number.isFinite(task.current)" :value="Math.max(0, Math.min(task.current, task.target))"
                :max="task.target" :aria-label="(task.name || '每日任务') + '进度'"></progress>
            </div>
          </li>
        </ul>
        <p v-else class="empty">{{ tasks ? '今天暂时没有任务。' : loadingLabel('tasks', '今日任务') }}</p>
        <p v-if="tasks && Number.isFinite(tasks.bonusStars) && tasks.bonusStars > 0" class="task-bonus">
          {{ tasks.bonusEarned ? '已经取得今日加成' : '完成全部任务的加成' }} · {{ tasks.bonusStars }} 星
        </p>
      </section>

      <section class="surface console-panel" data-testid="native-week-chart">
        <div class="panel-header"><div><p class="kicker">ORBIT&nbsp; / &nbsp;02</p><h2>星轨进度</h2></div><span class="pill">近 7 日</span></div>
        <ul v-if="observedDays.length" class="chart" aria-label="最近七天每日获星">
          <li v-for="row in observedDays" :key="row.day" :aria-label="row.label + '获星 ' + row.gain">
            <span class="bar-value">{{ row.gain }}</span>
            <div class="bar-track" aria-hidden="true"><span :style="{ '--bar': 100 * row.gain / chartMaximum + '%' }"></span></div>
            <span class="bar-date">{{ row.label }}</span>
          </li>
        </ul>
        <p v-else class="empty">{{ statistics ? '暂无可显示的七日数据。' : loadingLabel('stats', '星轨进度') }}</p>
        <dl v-if="profile" class="weekly" aria-label="本周星币统计">
          <div><dt>本周获得</dt><dd>{{ signed(profile.weeklyEarned, '+') }}</dd></div>
          <div><dt>本周花费</dt><dd>{{ signed(profile.weeklySpent, '−') }}</dd></div>
          <div><dt>本周扣罚</dt><dd>{{ signed(profile.weeklyPunished, '−') }}</dd></div>
        </dl>
      </section>

      <section class="surface console-panel" data-testid="native-recent">
        <div class="panel-header"><div><p class="kicker">LOG&nbsp; / &nbsp;03</p><h2>最近记录</h2></div><RouterLink to="/records" class="touch-button quiet">查看记录</RouterLink></div>
        <ul v-if="activities?.length" class="feed-list">
          <li v-for="entry in activities" :key="entry.id">
            <span class="feed-mark" :class="{ 'negative-mark': entry.starCount < 0 }" aria-hidden="true">{{ entry.starCount < 0 ? '−' : '✦' }}</span>
            <div><strong>{{ entry.reason || '星币记录' }}</strong><span>{{ activityDate(entry.date) }}<template v-if="entry.imagePath"> · 含照片</template></span></div>
            <b :class="{ negative: entry.starCount < 0 }">{{ activityStars(entry.starCount) }}</b>
          </li>
        </ul>
        <p v-else class="empty">{{ activities ? '还没有星币记录，下一笔就从这里开始。' : loadingLabel('activities', '最近记录') }}</p>
      </section>

      <section class="surface console-panel" data-testid="native-achievements">
        <div class="panel-header"><div><p class="kicker">BADGES&nbsp; / &nbsp;04</p><h2>成就雷达</h2></div><RouterLink to="/achievements" class="touch-button quiet">全部成就</RouterLink></div>
        <ul v-if="achievementRows.length" class="feed-list">
          <li v-for="item in achievementRows" :key="item.id">
            <span class="feed-mark badge" :class="{ 'badge-unlocked': item.isUnlocked }" aria-hidden="true">{{ item.isUnlocked ? '✦' : '◇' }}</span>
            <div><strong>{{ item.name }}</strong><span>{{ achievementLabel(item) }}</span></div>
          </li>
        </ul>
        <p v-else class="empty">{{ achievements ? '暂时没有成就，继续探索吧。' : loadingLabel('achievements', '成就') }}</p>
      </section>
    </div>
  </main>
</template>

<script setup lang="ts">
import { computed, onMounted, onUnmounted, reactive, shallowRef } from 'vue'
import { achievementsApi, dashboardApi } from '@/services/api'
import { registerTayeReadRefresh } from '@/platform/tayeShell'
import type { Achievement, ActivityItem, HeroProfileData, StarStatistics, TasksData } from '@/types/dashboard'

type Key = 'profile' | 'tasks' | 'stats' | 'activities' | 'achievements'
const profile = shallowRef<HeroProfileData>()
const tasks = shallowRef<TasksData>()
const statistics = shallowRef<StarStatistics>()
const activities = shallowRef<ActivityItem[]>()
const achievements = shallowRef<Achievement[]>()
const status = reactive<Record<Key, 'loading' | 'ok' | 'error'>>({
  profile: 'loading', tasks: 'loading', stats: 'loading', activities: 'loading', achievements: 'loading',
})
let active = true
let inFlight: Promise<void> | undefined
const busy = computed(() => Object.values(status).includes('loading'))
const errorCount = computed(() => Object.values(status).filter(state => state === 'error').length)
const formatInteger = new Intl.NumberFormat('zh-CN', { maximumFractionDigits: 0 })
const shortDayFormat = new Intl.DateTimeFormat('zh-CN', { timeZone: 'Asia/Shanghai', weekday: 'short' })
const activityFormat = new Intl.DateTimeFormat('zh-CN', {
  timeZone: 'Asia/Shanghai', month: 'numeric', day: 'numeric', hour: '2-digit', minute: '2-digit', hourCycle: 'h23',
})
const dayDuration = 86_400_000
const dayStamp = (time: number) => Math.floor((time + 8 * 3600 * 1000) / dayDuration)
const number = (value: unknown) => typeof value === 'number' && Number.isFinite(value) ? formatInteger.format(value) : '—'
const signed = (value: number, sign: string) => Number.isFinite(value) ? (value ? sign : '') + number(Math.abs(value)) : '—'
const shownBalance = computed(() => number(statistics.value?.currentBalance ?? profile.value?.starBalance))
const rankPercent = computed(() => Number.isFinite(profile.value?.expPercent)
  ? Math.max(0, Math.min(100, profile.value!.expPercent)) : undefined)
const taskRows = computed(() => tasks.value?.tasks ?? [])
const completed = computed(() => taskRows.value.filter(task => task.isCompleted).length)
const achievementRows = computed(() => (achievements.value ?? []).filter(item => !item.isHidden)
  .sort((a, b) => Number(b.isUnlocked) - Number(a.isUnlocked)).slice(0, 4))

function activityDate(value: string) {
  const time = new Date(value)
  return Number.isFinite(time.getTime()) ? activityFormat.format(time) : '日期未提供'
}

function activityStars(value: number) {
  return (value > 0 ? '+' : '') + number(value)
}

function achievementLabel(item: Achievement) {
  if (item.isUnlocked) return item.milestones?.[item.unlockedMilestoneIndex]?.title || '已解锁'
  if (Number.isFinite(item.currentCount) && item.nextMilestoneCount && item.nextMilestoneCount > 0)
    return '解锁进度 ' + item.currentCount + ' / ' + item.nextMilestoneCount
  return '尚未解锁'
}

function loadingLabel(key: Key, title: string) {
  return status[key] === 'error' ? '暂时无法读取' + title + '。' : '正在同步' + title + '…'
}

const observedDays = computed(() => {
  const unique = new Map<number, { day: number; gain: number; label: string }>()
  for (const row of statistics.value?.recentDays ?? []) {
    const time = new Date(row.date)
    if (!Number.isFinite(time.getTime()) || !Number.isFinite(row.gain) || row.gain < 0) continue
    const day = dayStamp(time.getTime())
    unique.set(day, { day, gain: row.gain, label: shortDayFormat.format(time) })
  }
  return [...unique.values()].sort((a, b) => a.day - b.day).slice(-7)
})
const chartMaximum = computed(() => Math.max(1, ...observedDays.value.map(row => row.gain)))
const streak = computed(() => {
  if (!observedDays.value.length) return ''
  const values = new Map(observedDays.value.map(row => [row.day, row.gain]))
  const last = observedDays.value.at(-1)!.day
  // Count only consecutive, observed business dates ending today or yesterday. No prediction beyond the seven-day response.
  if (last !== dayStamp(Date.now())) return ''
  let day = last
  if (values.get(day) === 0) day -= 1
  let days = 0
  while ((values.get(day) ?? 0) > 0) { days += 1; day -= 1 }
  return days ? '近 7 日连续获星 ' + days + ' 天' : ''
})

async function read<T>(key: Key, request: () => Promise<T>, update: (value: T) => void) {
  status[key] = 'loading'
  try {
    const value = await request()
    if (!active) return
    update(value)
    status[key] = 'ok'
  } catch {
    if (active) status[key] = 'error'
  }
}

function load() {
  if (inFlight) return inFlight
  inFlight = Promise.all([
    read('profile', dashboardApi.getProfile, value => { profile.value = value }),
    read('tasks', dashboardApi.getTasks, value => { tasks.value = value }),
    read('stats', dashboardApi.getStatistics, value => { statistics.value = value }),
    read('activities', () => dashboardApi.getActivities(1, 4), value => { activities.value = value.items }),
    read('achievements', achievementsApi.list, value => { achievements.value = value }),
  ]).then(() => undefined).finally(() => { inFlight = undefined })
  return inFlight
}

const stop = registerTayeReadRefresh(load)
onMounted(load)
onUnmounted(() => { active = false; stop() })
</script>

<style scoped src="./native-command-center.css"></style>
