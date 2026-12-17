import { readFileSync } from 'node:fs'
import { fileURLToPath, URL } from 'node:url'

import { defineConfig, loadEnv } from 'vite'
import vue from '@vitejs/plugin-vue'
import vueDevTools from 'vite-plugin-vue-devtools'

// https://vite.dev/config/
export default defineConfig(({ mode }) => {
  const android = mode === 'android'
  const releaseSha = process.env.VITE_RELEASE_SHA
  if (releaseSha && (android || mode !== 'production' || !/^[0-9a-f]{40}$/.test(releaseSha))) {
    throw new Error('VITE_RELEASE_SHA 只接受 Web 生产构建的 40 位提交号')
  }
  if (android) {
    const { VITE_API_BASE_URL: value } = loadEnv(mode, process.cwd())
    try {
      if (!value || !/^https:\/\//i.test(value)) throw new Error()
      const url = new URL(value)
      if (url.username || url.password || url.search || url.hash) throw new Error()
    } catch {
      throw new Error('Android 构建需要设置完整且不含凭据的 HTTPS VITE_API_BASE_URL。')
    }
  }

  const { version } = JSON.parse(readFileSync(new URL('./package.json', import.meta.url), 'utf8'))
  return {
    base: releaseSha ? '/_taye_release/' + releaseSha + '/' : undefined,
    define: { __APP_VERSION__: JSON.stringify(version) },
    plugins: [vue(), ...(!android ? [vueDevTools()] : [])],
    build: android ? { outDir: 'dist-android' } : undefined,
    resolve: {
      alias: {
        '@': fileURLToPath(new URL('./src', import.meta.url)),
      },
    },
  }
})
