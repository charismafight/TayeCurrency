import { Capacitor, registerPlugin } from '@capacitor/core'
import { computed, ref, shallowRef } from 'vue'
import { API_BASE_URL } from '@/config'

interface Release {
  versionCode: number
  versionName: string
  notes: string
}

interface UpdatePlugin {
  check(): Promise<{ currentVersionCode: number; currentVersionName: string; update?: Release }>
  install(): Promise<{ result: 'permission' | 'installer' }>
}

const updatePlugin = registerPlugin<UpdatePlugin>('TayeAppUpdate')
const busy = ref<'checking' | 'installing' | undefined>()
const release = shallowRef<Release>()
const dismissed = ref(false)
const status = ref('')
const currentVersion = ref('')
let autoChecked = false

export const androidUpdater = {
  supported: () => API_BASE_URL === 'https://taye.kind-knowledge.top:40443/api' &&
    Capacitor.getPlatform() === 'android' && Capacitor.isPluginAvailable('TayeAppUpdate'),
  busy,
  release,
  banner: computed(() => !!release.value && !dismissed.value),
  status,
  currentVersion,
  dismiss() { dismissed.value = true },
  async check(manual: boolean) {
    if (!this.supported() || busy.value || (!manual && autoChecked)) return
    autoChecked = true
    busy.value = 'checking'
    status.value = manual ? '正在检查更新…' : ''
    try {
      const result = await updatePlugin.check()
      currentVersion.value = `${result.currentVersionName}（${result.currentVersionCode}）`
      release.value = result.update
      dismissed.value = false
      if (manual) status.value = result.update ? '发现新版本。' : '已是最新版本。'
    } catch {
      release.value = undefined
      if (manual) status.value = '无法检查更新，请稍后重试。'
    } finally {
      busy.value = undefined
    }
  },
  async install() {
    if (!this.supported() || busy.value || !release.value) return
    busy.value = 'installing'
    status.value = '正在准备更新，请稍候…'
    try {
      const { result } = await updatePlugin.install()
      status.value = result === 'permission'
        ? '允许 Taye 安装未知应用后，返回并再次点「下载并安装」。'
        : '请在 Android 安装界面确认；取消安装不会影响当前版本。'
    } catch (error) {
      status.value = error instanceof Error ? error.message : '更新失败，尚未安装。请稍后重试。'
    } finally {
      busy.value = undefined
    }
  },
}
