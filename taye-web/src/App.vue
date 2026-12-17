<template>
  <n-config-provider :theme="darkTheme">
    <n-message-provider>
      <component :is="AndroidSmoke" v-if="AndroidSmoke" />
      <TayeNativeShell />
      <TayeUpdateBanner v-if="isAndroid" />
      <p v-if="fixtureOnly" class="fixture-note" role="status">本地候选包：使用占位地址，不连接实际账本。</p>
      <p v-if="authRestoring" role="status" class="fixture-note">正在恢复设备登录…</p>
      <p v-else-if="authenticationNotice" role="status" class="fixture-note">{{ authenticationNotice }}</p>
      <nav v-if="signedIn" class="taye-nav" :class="{ 'taye-nav-native': isAndroid }" aria-label="主导航">
        <RouterLink to="/">看板</RouterLink>
        <RouterLink to="/records">记录</RouterLink>
        <RouterLink to="/achievements">成就</RouterLink>
        <RouterLink to="/settings">设置</RouterLink>
        <button type="button" class="logout" @click="signOut">退出登录</button>
      </nav>
      <router-view v-if="signedIn || route.name === 'login'" />
    </n-message-provider>
  </n-config-provider>
</template>

<script setup lang="ts">
import { Capacitor } from '@capacitor/core'
import { API_BASE_URL } from '@/config'
import { darkTheme } from 'naive-ui'
import TayeNativeShell from './components/TayeNativeShell.vue'
import TayeUpdateBanner from './components/TayeUpdateBanner.vue'
import { defineAsyncComponent, watch } from 'vue'
import { RouterLink, useRoute, useRouter } from 'vue-router'
import { authenticationNotice, authRestoring, logout, signedIn } from '@/stores/auth'
import { safeLoginTarget } from '@/utils/loginTarget'
import { clearCameraDraft, restoredMeal } from '@/services/mealCameraRecovery'

const isAndroid = Capacitor.getPlatform() === 'android'
const route = useRoute()
const router = useRouter()
watch(signedIn, active => {
  if (!active && route.name !== 'login') {
    void router.replace({ name: 'login', query: { next: safeLoginTarget(route.fullPath) } })
  }
})

function signOut() {
  clearCameraDraft()
  restoredMeal.value = undefined
  void logout()
}

const fixtureOnly = import.meta.env.MODE === 'android' && new URL(API_BASE_URL).hostname.endsWith('.invalid')

const AndroidSmoke =
  import.meta.env.MODE === 'android' &&
  import.meta.env.VITE_ANDROID_SMOKE === 'true' &&
  Capacitor.getPlatform() === 'android'
    ? defineAsyncComponent(() => import('./components/AndroidSmoke.vue'))
    : undefined
</script>

<style scoped>
.fixture-note { margin: 0; padding: .5rem 1rem; background: #422006; color: #fde68a; }
.taye-nav { display: flex; flex-wrap: wrap; gap: .25rem .75rem; padding: max(.25rem, env(safe-area-inset-top)) 1rem .25rem; background: #0f172a; }
.taye-nav a { display: inline-grid; align-items: center; min-height: 44px; padding-inline: .6rem; color: #bfdbfe; }
.taye-nav .router-link-exact-active { color: #fde68a; font-weight: 700; }
.logout {
  min-height: 44px; margin-left: auto; padding: 0 .6rem;
  border: none; background: transparent; color: #bfdbfe; font: inherit; cursor: pointer;
}
.taye-nav-native {
  align-items: center;
  gap: .25rem clamp(.25rem, 1.4vw, .9rem);
  padding: max(.45rem, env(safe-area-inset-top)) max(.65rem, env(safe-area-inset-right)) .45rem
    max(.65rem, env(safe-area-inset-left));
  border-bottom: 1px solid #2d4667;
  background: #0b172c;
}
.taye-nav-native a,
.taye-nav-native .logout {
  min-height: 44px;
  border-radius: .7rem;
  padding-inline: clamp(.42rem, 1.25vw, .82rem);
  color: #d2def4;
  text-decoration: none;
}
.taye-nav-native .router-link-exact-active {
  background: #1b3447;
  color: #b5ffe5;
  box-shadow: inset 0 -2px #65e2be;
}
.taye-nav-native :is(a, button):focus-visible {
  outline: 2px solid #ffdc82;
  outline-offset: 2px;
}
.taye-nav-native .logout { color: #9fb3d1; }
</style>
