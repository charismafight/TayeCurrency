<template>
  <div v-if="offline" class="taye-offline" role="status">
    当前离线。恢复网络后会刷新数据，不会自动重发未确认的操作。
  </div>
</template>

<script setup lang="ts">
import { onMounted, onUnmounted, ref } from 'vue'
import { useRouter } from 'vue-router'
import { listenTayeBack, listenTayeBusinessDay, listenTayeNetwork } from '../platform/tayeShell'

const router = useRouter()
const offline = ref(false)
const dispose: Array<() => void> = []
let mounted = false

function keep(cleanup: () => void) {
  if (mounted) dispose.push(cleanup)
  else cleanup()
}

onMounted(() => {
  mounted = true
  void listenTayeBusinessDay().then(keep)
  void listenTayeNetwork(value => { if (mounted) offline.value = !value }).then(keep)
  void listenTayeBack({
    isRoot: () => ['/', '/login'].includes(router.currentRoute.value.path),
    confirmExit: () => window.confirm('退出星星工坊？'),
    onNavigate: async (canGoBack) => {
      if (canGoBack) router.back()
      else await router.replace('/')
    },
  }).then(keep).catch(() => { /* Keep on-screen navigation usable. */ })
})
onUnmounted(() => {
  mounted = false
  for (const cleanup of dispose) cleanup()
})
</script>

<style scoped>
.taye-offline {
  background: #422006;
  color: #fef3c7;
  font-size: 0.95rem;
  line-height: 1.5;
  padding: 0.5rem 1rem;
  text-align: center;
}
</style>
