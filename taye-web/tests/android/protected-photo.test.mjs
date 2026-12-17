import assert from 'node:assert/strict'
import { test } from 'node:test'
import { fetchProtectedPhoto, protectedPhotoUrl } from '../../src/services/protectedPhoto.ts'

const apiBase = 'https://api.example.invalid/api'
const pageOrigin = 'https://localhost'
const request = { apiBase, pageOrigin, httpsOnly: true, token: 'fake-fixture-token' }
const target = 'https://api.example.invalid/star-images/record_1.jpg'

test('只接受已配置 API 源的照片文件，不接受路径绕行、额外源和令牌查询', () => {
  for (const path of ['/star-images/record_1.jpg', 'star-images/record_1.jpg', target])
    assert.equal(protectedPhotoUrl(path, apiBase, pageOrigin, true), target)
  for (const path of [
    'https://external.example.invalid/star-images/im.png', '//api.example.invalid/star-images/im.png',
    '/star-images/up/../im.png', '/star-images/%2e%2e/im.png', '/star-images/a%2fb.png',
    '/api/auth/login', '/STAR-IMAGES/im.svg', '/star-images/im.png?token=x', '/star-images/im.png#x',
  ]) assert.equal(protectedPhotoUrl(path, apiBase, pageOrigin, true), undefined, path)
  assert.equal(protectedPhotoUrl('/star-images/im.png', '/api', 'http://example.invalid', false), undefined)
  assert.ok(protectedPhotoUrl('/star-images/im.png', '/api', 'http://127.0.0.1:4000', false))
  assert.equal(protectedPhotoUrl('/star-images/im.png', '/api', 'http://127.0.0.1:4000', true), undefined)
})

test('使用 Bearer、禁止跳转/缓存/cookie，并在 401 回收当前会话', async t => {
  let called = 0
  let unauthorized = 0
  const mp = t.mock.method(globalThis, 'fetch', async (url, init) => {
    called++
    assert.equal(url, target)
    assert.equal(init.headers.Authorization, 'Bearer fake-fixture-token')
    assert.equal(init.redirect, 'error')
    assert.equal(init.credentials, 'omit')
    assert.equal(init.cache, 'no-store')
    assert.equal(init.referrerPolicy, 'no-referrer')
    return new Response(new Uint8Array([1, 2]), { headers: { 'Content-Type': 'image/jpeg' } })
  })
  await assert.rejects(fetchProtectedPhoto('https://wrong.invalid/star-images/record_1.jpg', request))
  await assert.rejects(fetchProtectedPhoto(target, { ...request, token: '' }))
  assert.equal(called, 0)
  assert.equal((await fetchProtectedPhoto(target, request)).type, 'image/jpeg')
  assert.equal(called, 1)
  mp.mock.mockImplementation(async () => new Response(null, { status: 401 }))
  await assert.rejects(fetchProtectedPhoto(target, { ...request, unauthorized: () => { unauthorized++ } }))
  assert.equal(unauthorized, 1)
})

test('拒绝非图片和无长度头但超限的流式响应', async t => {
  const mp = t.mock.method(globalThis, 'fetch', async () => new Response('<svg/>', { headers: { 'Content-Type': 'image/svg+xml' } }))
  await assert.rejects(fetchProtectedPhoto(target, request))
  mp.mock.mockImplementation(async () => new Response(new ReadableStream({
    start(controller) { controller.enqueue(new Uint8Array(5 * 1024 * 1024 + 1)); controller.close() },
  }), { headers: { 'Content-Type': 'image/jpeg' } }))
  await assert.rejects(fetchProtectedPhoto(target, request), /Photo too large/)
})
