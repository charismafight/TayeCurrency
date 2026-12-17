<template>
  <section class="android-smoke" aria-label="Android 相机测试">
    <h2>平板相机测试</h2>
    <p>仅预览，不上传。请使用测试照片。</p>
    <button type="button" :disabled="busy" @click="pick(CameraSource.Camera)">拍照</button>
    <button type="button" :disabled="busy" @click="pick(CameraSource.Photos)">从相册选择</button>
    <button v-if="preview" type="button" :disabled="busy" @click="preview = undefined">清除预览</button>
    <p role="status">{{ status }}</p>
    <img v-if="preview" :src="preview" alt="测试照片预览" />
  </section>
</template>

<script setup lang="ts">
import { ref } from 'vue'
import { Camera, CameraResultType, CameraSource } from '@capacitor/camera'

const busy = ref(false)
const preview = ref<string>()
const status = ref('')

async function pick(source: CameraSource) {
  if (busy.value) return
  busy.value = true
  status.value = ''
  try {
    const photo = await Camera.getPhoto({
      source,
      resultType: CameraResultType.Uri,
      saveToGallery: false,
      quality: 80,
    })
    if (!photo.webPath) {
      status.value = '未收到可预览的照片。'
      return
    }
    preview.value = photo.webPath
    status.value = '已收到测试照片。'
  } catch {
    status.value = '未取得照片：已取消或无法使用相机/相册。'
  } finally {
    busy.value = false
  }
}
</script>

<style scoped>
.android-smoke {
  padding: 1rem;
  background: #181818;
  color: #eee;
}
button {
  margin: 0.25rem;
}
img {
  display: block;
  max-width: min(20rem, 100%);
  max-height: 14rem;
  object-fit: contain;
}
</style>
