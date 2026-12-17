<template>
  <section class="settings" aria-labelledby="settings-title">
    <h1 id="settings-title">设置</h1>
    <dl>
      <dt>固定用户</dt>
      <dd>{{ session.userId }}</dd>
      <dt>API 基址</dt>
      <dd>{{ session.apiBaseUrl }}</dd>
      <dt>应用版本</dt>
      <dd>{{ currentVersion || session.appVersion }}</dd>
    </dl>
    <div v-if="androidUpdater.supported()" class="updates">
      <n-button :disabled="!!busy" @click="androidUpdater.check(true)">检查更新</n-button>
      <n-button v-if="release" :disabled="!!busy" @click="androidUpdater.install()">下载并安装</n-button>
      <p v-if="updateStatus" role="status">{{ updateStatus }}</p>
    </div>
    <n-button @click="clearCache">清理本地缓存</n-button>
    <p>只清理当前用户在此 API 环境下的本应用缓存，不删除服务器记录或待确认的操作。</p>
    <p v-if="notice" role="status">{{ notice }}</p>
  </section>
</template>

<script setup lang="ts">
import { ref } from 'vue'
import { useSessionStore } from '@/stores/session'

import { androidUpdater } from '@/platform/androidUpdate'

const { busy, release, status: updateStatus, currentVersion } = androidUpdater
const session = useSessionStore()
const notice = ref('')
function clearCache() {
  try {
    const count = session.clearLocalCache()
    notice.value = count ? '已清理本应用缓存。' : '当前没有需要清理的缓存。'
  } catch {
    notice.value = '无法访问此设备的本地缓存。'
  }
}
</script>

<style scoped>
.settings {
  margin: 16px auto;
  padding: 20px;
  width: min(calc(100% - 24px), 660px);
  box-sizing: border-box;
  background: #1e293b;
  color: #e2e8f0;
  border-radius: 14px;
}
dl { display: grid; grid-template-columns: auto minmax(0, 1fr); gap: 10px 16px; }
dt, p { color: #aab9ca; }
dd { margin: 0; word-break: break-all; }
.updates { display: flex; align-items: center; flex-wrap: wrap; gap: .6rem; margin-bottom: .75rem; }
</style>
