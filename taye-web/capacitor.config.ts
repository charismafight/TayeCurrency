import type { CapacitorConfig } from '@capacitor/cli'

const config: CapacitorConfig = {
  appId: 'fun.taye.web',
  appName: 'Taye’s Craft',
  webDir: 'dist-android',
  android: {
    backgroundColor: '#0f172a',
    allowMixedContent: false,
  },
}

export default config
