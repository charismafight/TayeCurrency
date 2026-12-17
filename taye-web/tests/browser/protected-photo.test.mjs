import assert from 'node:assert/strict'
import { createServer } from 'node:http'
import { readFile } from 'node:fs/promises'
import { extname, resolve, sep } from 'node:path'
import { after, before, test } from 'node:test'
import { chromium } from 'playwright'
import { fixtureAssetPath, fulfillLogin, expectAuthenticatedRequest, loginFixture } from './auth-fixture.mjs'

const dist = resolve(process.env.TAYE_TEST_DIST || 'dist')
const png = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jLxQAAAAASUVORK5CYII=', 'base64')
const types = { '.html': 'text/html', '.js': 'text/javascript', '.css': 'text/css' }
let origin
let server
let browser

before(async () => {
  server = createServer(async (req, res) => {
    try {
      const url = new URL(req.url, 'http://localhost')
      const target = resolve(dist, '.' + (extname(url.pathname) ? decodeURIComponent(fixtureAssetPath(url.pathname)) : '/index.html'))
      if (!target.startsWith(dist + sep)) throw new Error('outside fixture')
      res.setHeader('Content-Type', types[extname(target)] || 'application/octet-stream')
      res.end(await readFile(target))
    } catch { res.writeHead(404).end() }
  })
  await new Promise((done, fail) => { server.once('error', fail); server.listen(0, '127.0.0.1', done) })
  origin = 'http://127.0.0.1:' + server.address().port
  browser = await chromium.launch({ channel: process.env.TAYE_BROWSER_CHANNEL || 'msedge', headless: true })
})
after(async () => {
  try { await browser?.close() } finally { server?.close() }
})

test('已登录时用 Bearer 查看原图；退出立即移除并释放 Blob；不请求外站图片', async t => {
  const context = await browser.newContext({ serviceWorkers: 'block' })
  t.after(() => context.close())
  const page = await context.newPage()
  const requested = { photos: [], external: [] }
  await page.addInitScript(() => {
    const revoke = URL.revokeObjectURL
    window.tayeRevoked = []
    URL.revokeObjectURL = url => {
      window.tayeRevoked.push(url)
      return revoke(url)
    }
  })
  await context.route('**/*', async route => {
    const request = route.request()
    const url = new URL(request.url())
    if (url.origin !== origin) {
      requested.external.push(url.href)
      return route.abort()
    }
    if (url.pathname === '/api/auth/login') return fulfillLogin(route)
    if (url.pathname === '/star-images/mock.png') {
      expectAuthenticatedRequest(route)
      requested.photos.push(url.href)
      return route.fulfill({ body: png, contentType: 'image/png' })
    }
    if (!url.pathname.startsWith('/api/')) return route.continue()
    expectAuthenticatedRequest(route)
    const ok = data => route.fulfill({ json: { success: true, data } })
    const records = [
      { id: 1, date: '2026-12-11T04:00:00Z', reason: '第一张照片', starCount: 1, imagePath: '/star-images/mock.png', type: 'Gain' },
      { id: 2, date: '2026-12-11T04:00:00Z', reason: '外站照片', starCount: 1, imagePath: 'https://outside.invalid/star-images/mock.png', type: 'Gain' },
    ]
    switch (url.pathname.toLowerCase()) {
      case '/api/starrecords/templates': return ok({ '吃饭光盘': 1 })
      case '/api/starrecords/paged': return ok({ items: records, totalCount: records.length })
      case '/api/dashboard/profile': return ok({ starBalance: 2 })
      case '/api/dashboard/tasks': return ok({ tasks: [] })
      default: return route.fulfill({ status: 404 })
    }
  })
  await page.goto(origin + '/records')
  await page.getByRole('heading', { name: '登录', exact: true }).waitFor()
  assert.deepEqual(requested.photos, [])
  await loginFixture(page)
  await page.getByText('第一张照片 · +1 星', { exact: true }).waitFor()
  const foreign = page.locator('.record-list li').filter({ hasText: '外站照片' })
  await foreign.locator('.photo-button').click()
  await page.getByText('暂时无法读取照片。').waitFor()
  await page.getByRole('button', { name: '关闭照片' }).click()
  await page.locator('.record-list li').filter({ hasText: '第一张照片' }).locator('.photo-button').click()
  const full = page.getByAltText('记录大图')
  await full.waitFor()
  const objectUrl = await full.getAttribute('src')
  assert.match(objectUrl, /^blob:/)
  assert.ok(requested.photos.length >= 1)
  assert.ok(requested.photos.every(url => url === origin + '/star-images/mock.png'))
  assert.deepEqual(requested.external, [])
  await page.getByRole('button', { name: '关闭照片' }).click()
  await page.waitForFunction(url => window.tayeRevoked.includes(url), objectUrl)
  const thumbnail = await page.getByAltText('记录照片').getAttribute('src')
  await page.getByRole('button', { name: '退出登录' }).click()
  await page.getByRole('heading', { name: '登录', exact: true }).waitFor()
  await page.getByAltText('记录照片').waitFor({ state: 'detached' })
  await page.waitForFunction(url => window.tayeRevoked.includes(url), thumbnail)
})
