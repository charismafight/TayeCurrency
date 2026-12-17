<template>
  <aside v-if="banner && release" class="taye-update" aria-label="安卓更新">
    <strong>发现新版本 {{ release.versionName }}</strong>
    <p v-if="release.notes" class="notes">{{ release.notes }}</p>
    <div class="buttons">
      <button type="button" :disabled="!!busy" @click="androidUpdater.install()">
        {{ busy === 'installing' ? '正在准备…' : '下载并安装' }}
      </button>
      <button type="button" :disabled="busy === 'installing'" @click="androidUpdater.dismiss()">稍后</button>
    </div>
    <p v-if="status" role="status">{{ status }}</p>
  </aside>
</template>

<script setup lang="ts">
import { onMounted } from 'vue'
import { androidUpdater } from '@/platform/androidUpdate'

const { banner, busy, release, status } = androidUpdater
onMounted(() => { void androidUpdater.check(false) })
</script>

<style scoped>
.taye-update {
  margin: .65rem auto;
  width: min(calc(100% - 1.5rem), 52rem);
  padding: .75rem 1rem;
  box-sizing: border-box;
  background: #132537;
  border: 1px solid #467467;
  border-radius: .75rem;
  color: #e1f5ef;
}
.taye-update strong { color: #b5ffe5; }
.taye-update p { margin: .35rem 0; overflow-wrap: anywhere; }
.taye-update .notes { white-space: pre-wrap; max-height: 6rem; overflow: auto; }
.buttons { display: flex; flex-wrap: wrap; gap: .5rem; margin-top: .35rem; }
button {
  min-height: 44px; border: 1px solid #467467; border-radius: .5rem;
  background: #0d1e31; color: #d8f3ef; font: inherit; padding: 0 .75rem; cursor: pointer;
}
button:first-child { background: #245447; }
button:disabled { opacity: .65; cursor: default; }
button:focus-visible { outline: 2px solid #ffdc82; outline-offset: 2px; }
</style>
