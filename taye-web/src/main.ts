import { createApp } from 'vue'
import { Capacitor } from '@capacitor/core'
import { createPinia } from 'pinia'

import naive from 'naive-ui'
import './styles/global.css'
import App from './App.vue'
import router from './router'
import { listenForMealCameraReturn } from './services/mealCameraRecovery'

const app = createApp(App)

app.use(createPinia())
app.use(router)
app.use(naive)

app.mount('#app')

if (Capacitor.getPlatform() === 'android') {
  void listenForMealCameraReturn(router)
    .catch(() => { /* Normal camera use remains available. */ })
}
