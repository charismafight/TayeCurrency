import { createRouter, createWebHistory } from 'vue-router'
import DashboardView from '../views/DashboardView.vue'
import { accessTokenForRequest, initializeSession } from '@/stores/auth'
import { safeLoginTarget } from '@/utils/loginTarget'
import AchievementsView from '../views/AchievementsView.vue'

const router = createRouter({
  // 版本化 CDN 路径只用于静态资源，页面路由仍从站点根开始。
  history: createWebHistory('/'),
  routes: [
    {
      path: '/login',
      name: 'login',
      component: () => import('../views/LoginView.vue')
    },
    {
      path: '/',
      name: 'dashboard',
      component: DashboardView
    },
    {
      path: '/records',
      name: 'records',
      component: () => import('../views/MealRecordsView.vue')
    },
    {
      path: '/achievements',
      name: 'achievements',
      component: AchievementsView
    },
    {
      path: '/settings',
      name: 'settings',
      component: () => import('../views/SettingsView.vue')
    }
  ]
})

router.beforeEach(async to => {
  await initializeSession()
  const token = await accessTokenForRequest()
  if (to.name === 'login') {
    if (token) return safeLoginTarget(to.query.next)
    return
  }
  if (!token) return { name: 'login', query: { next: safeLoginTarget(to.fullPath) }, replace: true }
})

export default router
