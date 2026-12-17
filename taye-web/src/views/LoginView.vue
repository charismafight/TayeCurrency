<template>
  <main class="login" aria-labelledby="login-title">
    <p class="login-brand">星星工坊</p>
    <h1 id="login-title">登录</h1>
    <p v-if="logoutReason === 'expired'" role="status">登录已过期，请重新登录。</p>
    <form @submit.prevent="submit">
      <label for="family-username">账号</label>
      <input id="family-username" v-model="username" name="username" type="text"
        autocomplete="username" autocapitalize="none" spellcheck="false" enterkeyhint="next"
        required :disabled="busy" />
      <label for="family-password">密码</label>
      <input id="family-password" v-model="password" name="password" type="password"
        autocomplete="current-password" enterkeyhint="go" required :disabled="busy" />
      <label v-if="supportsRemember" class="remember">
        <input v-model="rememberDevice" type="checkbox" :disabled="busy" />
        <span>记住此设备</span>
      </label>
      <button v-if="canRetryRememberedLogin" type="button" :disabled="busy" @click="retry">重试设备登录</button>
      <button type="submit" :disabled="busy || !username.trim() || !password">{{ busy ? '登录中…' : '登录' }}</button>
      <p v-if="failure" class="login-error" role="alert">{{ failure }}</p>
    </form>
  </main>
</template>

<script setup lang="ts">
import { ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { canRetryRememberedLogin, login, logoutReason, retryRememberedLogin } from '@/stores/auth'
import { canRememberSession } from '@/platform/rememberedSession'
import { safeLoginTarget } from '@/utils/loginTarget'

const route = useRoute()
const router = useRouter()
const username = ref('')
const password = ref('')
const failure = ref('')
const busy = ref(false)
const supportsRemember = canRememberSession()
const rememberDevice = ref(supportsRemember)

async function retry() {
  if (busy.value) return
  busy.value = true
  failure.value = ''
  try {
    if (await retryRememberedLogin()) await router.replace(safeLoginTarget(route.query.next))
  } finally {
    busy.value = false
  }
}

async function submit() {
  const account = username.value.trim()
  if (!account || !password.value || busy.value) return
  const submitted = password.value
  password.value = ''
  busy.value = true
  failure.value = ''
  try {
    if (await login(account, submitted, rememberDevice.value)) await router.replace(safeLoginTarget(route.query.next))
  } catch (error) {
    failure.value = error instanceof Error ? error.message : '无法登录，请稍后再试。'
  } finally {
    busy.value = false
  }
}
</script>

<style scoped>
.login {
  margin: min(12vh, 96px) auto 20px;
  width: min(420px, calc(100% - 24px));
  box-sizing: border-box;
  padding: 24px;
  background: #1e293b;
  color: #e2e8f0;
  border-radius: 16px;
}
.login-brand { color: #fbbf24; font-weight: 700; }
form { display: grid; gap: 12px; }
input, button {
  min-height: 44px;
  font: inherit;
  border-radius: 9px;
  padding: 8px 12px;
}
input { border: 1px solid #64748b; background: #0f172a; color: #f8fafc; }
button { background: #fbbf24; color: #111827; border: none; font-weight: 700; cursor: pointer; }
.remember { display: flex; align-items: center; gap: 8px; }
.remember input { min-height: auto; width: 1.2rem; height: 1.2rem; }
button:disabled { opacity: .6; }
.login-error { color: #fda4af; margin: 0; }
</style>
