import assert from 'node:assert/strict'
import { createServer } from 'node:http'
import { readFile } from 'node:fs/promises'
import { extname, resolve, sep } from 'node:path'
import { after, before, test } from 'node:test'
import { chromium } from 'playwright'
import { fixtureAssetPath, fulfillLogin, expectAuthenticatedRequest, signedInGoto } from './auth-fixture.mjs'

const dist = resolve(process.env.TAYE_TEST_DIST || 'dist')
const png = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jLxQAAAAASUVORK5CYII=', 'base64')
const types = { '.html': 'text/html', '.js': 'text/javascript', '.css': 'text/css' }
let server, browser, origin

before(async () => {
  server = createServer(async (req, res) => {
    try {
      const path = new URL(req.url, 'http://localhost').pathname
      const asset = resolve(dist, '.' + (extname(path) ? decodeURIComponent(fixtureAssetPath(path)) : '/index.html'))
      if (!asset.startsWith(dist + sep)) throw new Error('outside fixture')
      res.setHeader('Content-Type', types[extname(asset)] || 'application/octet-stream')
      res.end(await readFile(asset))
    } catch { res.writeHead(404).end() }
  })
  await new Promise((done, fail) => { server.once('error', fail); server.listen(0, '127.0.0.1', done) })
  origin = 'http://127.0.0.1:' + server.address().port
  browser = await chromium.launch({ channel: process.env.TAYE_BROWSER_CHANNEL || 'msedge', headless: true })
})

after(async () => {
  try { await browser?.close() } finally { server?.close() }
})

async function mission(t, options) {
  const { android = true, viewport, reducedMotion = 'no-preference', lostReply = false } = options
  const context = await browser.newContext({ viewport, reducedMotion, serviceWorkers: 'block' })
  t.after(() => context.close())
  const page = await context.newPage()
  const posts = [], unexpected = [], records = []
  if (android) await page.addInitScript(() => {
    window.androidBridge = {}
    window.recordSources = []
    window.Capacitor = {
      PluginHeaders: [{ name: 'Camera', methods: [{ name: 'getPhoto', rtype: 'promise' }] }],
      nativePromise: async (plugin, method, options) => {
        if (plugin !== 'Camera' || method !== 'getPhoto') throw new Error('Unexpected bridge call')
        window.recordSources.push(options.source)
        return { webPath: '/fixture-camera/mock.png', format: 'png' }
      },
    }
  })
  await context.route('**/*', async route => {
    const request = route.request()
    const u = new URL(request.url())
    if (u.origin !== origin) { unexpected.push(u.origin); return route.abort() }
    if (u.pathname === '/fixture-camera/mock.png') return route.fulfill({ body: png, contentType: 'image/png' })
    if (u.pathname === '/star-images/mock.png') {
      expectAuthenticatedRequest(route)
      return route.fulfill({ body: png, contentType: 'image/png' })
    }
    if (!u.pathname.startsWith('/api/')) return route.continue()
    if (u.pathname === '/api/auth/login') return fulfillLogin(route)
    expectAuthenticatedRequest(route)
    const ok = data => route.fulfill({ json: { success: true, data } })
    switch (request.method() + ' ' + u.pathname.toLowerCase()) {
      case 'GET /api/starrecords/templates': {
        const all = { Reward: { '吃饭光盘': 1 }, Spend: { '游戏时间': -3 }, Punish: { '没按时睡觉': -2 } }
        return ok(all[u.searchParams.get('type')] ?? {})
      }
      case 'GET /api/starrecords/paged': return ok({ items: records, totalCount: records.length })
      case 'GET /api/dashboard/profile': return ok({ starBalance: 10 + records.reduce((sum, row) => sum + row.starCount, 0) })
      case 'GET /api/dashboard/tasks': return ok({ tasks: [{ id: 'clean_plate', current: 0, target: 2 }] })
      case 'POST /api/starrecords': {
        const form = await new Request(request.url(), {
          method: 'POST', headers: { 'Content-Type': request.headers()['content-type'] }, body: request.postDataBuffer(),
        }).formData()
        posts.push(form)
        const row = {
          id: posts.length, type: form.get('Type'), reason: form.get('Reason'),
          starCount: Number(form.get('StarCount')), date: new Date(form.get('Date')).toISOString(),
          imagePath: form.has('ImageFile') ? 'star-images/mock.png' : null,
        }
        records.push(row)
        if (lostReply) return route.abort('connectionreset')
        return route.fulfill({ status: 201, json: { success: true, data: row } })
      }
      default: return route.fulfill({ status: 404 })
    }
  })
  await signedInGoto(page, origin + '/records?new=1')
  await page.getByRole('region', { name: '记录表单' }).waitFor()
  return { page, posts, unexpected }
}

async function assertNoHorizontalScroll(page) {
  assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth))
}

test('APK 小屏：类型、模板、星数步进、拍照预览和换图后只入一笔；减弱动态效果', async t => {
  const { page, posts, unexpected } = await mission(t, { viewport: { width: 360, height: 780 }, reducedMotion: 'reduce' })
  await page.getByRole('heading', { name: '上报记录' }).waitFor()
  await assertNoHorizontalScroll(page)
  const spend = page.getByRole('button', { name: '花费', exact: true })
  assert.ok((await spend.boundingBox()).height >= 44)
  await spend.click()
  assert.equal(await spend.getAttribute('aria-pressed'), 'true')
  await page.getByLabel('常用原因').selectOption('游戏时间')
  const count = page.getByLabel('星数', { exact: true })
  assert.equal(await count.inputValue(), '3')
  await page.getByRole('button', { name: '增加一颗星' }).click()
  assert.equal(await count.inputValue(), '4')
  await page.getByRole('button', { name: '保存记录', exact: true }).click()
  await page.getByText('平板新增记录需要拍照或选图。').waitFor()
  assert.equal(posts.length, 0)
  await page.getByRole('button', { name: '拍照', exact: true }).click()
  await page.getByAltText('待上传照片', { exact: true }).waitFor()
  await page.getByRole('button', { name: '预览照片' }).click()
  await page.getByAltText('待上传照片大图').waitFor()
  await page.getByRole('button', { name: '关闭预览' }).click()
  await page.getByRole('button', { name: '从相册选择', exact: true }).click()
  assert.deepEqual(await page.evaluate(() => window.recordSources), ['CAMERA', 'PHOTOS'])
  await page.getByRole('button', { name: '保存记录', exact: true }).click()
  const result = page.locator('.mission-result')
  await result.waitFor()
  assert.match(await result.textContent(), /已保存：游戏时间/)
  assert.equal(await result.evaluate(el => getComputedStyle(el).animationName), 'none')
  assert.equal(posts.length, 1)
  assert.equal(posts[0].get('Type'), 'Spend')
  assert.equal(posts[0].get('StarCount'), '-4')
  assert.equal(posts[0].get('ImageFile').type, 'image/png')
  assert.deepEqual(unexpected, [])
})

test('APK 横屏：惩罚与手填原因可用，响应丢失只显示待核对不庆祝或再次提交', async t => {
  const { page, posts } = await mission(t, { viewport: { width: 1024, height: 600 }, lostReply: true })
  await assertNoHorizontalScroll(page)
  await page.getByRole('button', { name: '惩罚', exact: true }).click()
  await page.getByLabel('常用原因').selectOption('没按时睡觉')
  await page.getByLabel('原因', { exact: true }).fill('自定义原因')
  await page.getByRole('button', { name: '拍照', exact: true }).click()
  await page.getByAltText('待上传照片', { exact: true }).waitFor()
  await page.getByRole('button', { name: '保存记录', exact: true }).click()
  await page.getByRole('heading', { name: '保存结果待确认' }).waitFor()
  assert.equal(await page.locator('.mission-result').count(), 0)
  assert.ok(await page.getByRole('button', { name: '保存记录', exact: true }).isDisabled())
  assert.equal(posts.length, 1)
  assert.equal(posts[0].get('Reason'), '自定义原因')
  assert.equal(posts[0].get('StarCount'), '-2')
})

test('普通 Web 保留原表单和可选照片，未显示 APK 上报外观', async t => {
  const { page } = await mission(t, { viewport: { width: 820, height: 600 }, android: false })
  assert.equal(await page.locator('.mission-report').count(), 0)
  assert.equal(await page.getByRole('button', { name: '奖励', exact: true }).count(), 0)
  assert.ok(await page.getByRole('combobox', { name: '记录类型' }).isVisible())
  assert.ok(await page.getByLabel('照片（可选）').isVisible())
})
