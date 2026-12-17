import { test } from 'node:test'
import assert from 'node:assert/strict'
import { resolveActivityImage } from '../../src/utils/activityImage.ts'

const api = 'https://staging.example.invalid/api'
const pad = 'https://localhost'

test('APK 从 API 主机读取有或没有开头斜杠的历史图片', () => {
  for (const path of ['/star-images/a.jpg', 'star-images/a.jpg']) {
    assert.equal(resolveActivityImage(path, api, pad, true), 'https://staging.example.invalid/star-images/a.jpg')
  }
})

test('浏览器同源 API 基址保留图片路径', () => {
  assert.equal(resolveActivityImage('star-images/a.jpg', '/api', 'https://web.example.invalid', false), 'https://web.example.invalid/star-images/a.jpg')
})

test('拒绝 APK 明文、脚本协议、协议相对地址和带凭据地址', () => {
  for (const url of ['http://old.example.invalid/a.jpg', 'javascript:alert(1)', '//other.example.invalid/a.jpg', 'https://a:b@other.example.invalid/a.jpg']) {
    assert.equal(resolveActivityImage(url, api, pad, true), undefined)
  }
})
