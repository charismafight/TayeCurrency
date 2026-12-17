// 英雄资料卡数据
export interface HeroProfileData {
  playerName: string
  avatarUrl?: string
  starBalance: number      // 今日星星余额（原 emeraldBalance）
  yesterdayBalance: number // 昨日余额
  weeklyEarned: number
  weeklySpent: number
  weeklyPunished: number
  rank: string
  nextRank: string
  expPercent: number
  totalStars: number
  levelNumber: number
}

// 挑战
export interface Challenge {
  id: number
  name: string
  icon: string
  currentWeek: number  // 本周次数
  target: number       // 目标（0 = 完全避免）
  status: 'conquered' | 'active' | 'danger'
  streak: number       // 连续达标天数
}

// 动态
export interface Activity {
  id: number
  time: string
  icon: string
  name: string
  change: string  // '+3' 或 '-1'
  photo?: string  // 照片URL
}

// 合成台
export interface CraftingItem {
  id: number
  name: string
  icon: string
  cost: number
  available: boolean
  status: 'craftable' | 'insufficient' | 'pending'
}

// 任务
export interface TaskItem {
  id: string
  name: string
  icon: string
  target: number
  current: number
  isCompleted: boolean
}

export interface TasksData {
  date: string
  tasks: TaskItem[]
  allCompleted: boolean
  bonusStars: number
  bonusEarned: boolean
}

// 星轨日志
export interface ActivityItem {
  id: number
  date: string        // "2026-06-27T15:30:00"
  starCount: number   // 正数奖励，负数消耗
  reason: string
  type: string        // "Reward" | "Spend" | "Punish"
  imagePath: string | null
  imageFileName: string | null
}

export interface ActivitiesData {
  items: ActivityItem[]
  totalCount: number
  page: number
  pageSize: number
}

// 成就
export interface Milestone {
  count: number
  title: string
  bonus: number
}

export interface Achievement {
  id: string
  name: string
  icon: string
  category: string
  currentCount: number
  milestones: Milestone[]
  unlockedMilestoneIndex: number
  isUnlocked: boolean
  isHidden: boolean
  nextMilestoneTitle: string | null
  nextMilestoneCount: number | null
}

export interface StarStatistics {
  currentBalance: number
  totalSpend: number
  gameMinutes: number
  recentDays?: { date: string; gain: number; spend: number; net: number }[]
}
