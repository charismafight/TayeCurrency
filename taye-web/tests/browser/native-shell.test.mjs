import assert from 'node:assert/strict'
import { createServer } from 'node:http'
import { readFile } from 'node:fs/promises'
import { extname, resolve, sep } from 'node:path'
import { after, before, test } from 'node:test'
import { chromium } from 'playwright'
import { fixtureAssetPath, fulfillLogin, expectAuthenticatedRequest, signedInGoto } from './auth-fixture.mjs'

const root = resolve(process.env.TAYE_TEST_DIST || 'dist')
const types = { '.html': 'text/html', '.js': 'text/javascript', '.css': 'text/css' }
let server
let browser
let origin

before(async () => {
  server = createServer(async (request, response) => {
    try {
      const path = new URL(request.url, 'http://localhost').pathname
      const asset = resolve(root, '.' + (extname(path) ? decodeURIComponent(fixtureAssetPath(path)) : '/index.html'))
      if (!asset.startsWith(root + sep)) throw new Error('outside fixture')
      response.setHeader('Content-Type', types[extname(asset)] || 'application/octet-stream')
      response.end(await readFile(asset))
    } catch { response.writeHead(404).end() }
  })
  await new Promise((done, fail) => { server.once('error', fail); server.listen(0, '127.0.0.1', done) })
  origin = 'http://127.0.0.1:' + server.address().port
  browser = await chromium.launch({ channel: process.env.TAYE_BROWSER_CHANNEL || 'msedge', headless: true })
})
after(async () => {
  try { await browser?.close() } finally { server?.close() }
})

async function fixture(t) {
  const context = await browser.newContext({ serviceWorkers: 'block' })
  t.after(() => context.close())
  const writeRequests = []
  await context.route('**/*', async route => {
    const u = new URL(route.request().url())
    if (u.origin !== origin) return route.abort()
    if (!u.pathname.startsWith('/api/')) return route.continue()
    if (u.pathname === '/api/auth/login') return fulfillLogin(route)
    expectAuthenticatedRequest(route)
    if (route.request().method() !== 'GET') {
      writeRequests.push(route.request().method())
      return route.abort()
    }
    return route.fulfill({ status: 503, json: { success: false } })
  })
  return { page: await context.newPage(), writeRequests }
}

test('浏览器断网提示；重复恢复不重发写入', async t => {
  const { page, writeRequests } = await fixture(t)
  await page.addInitScript(() => Object.defineProperty(navigator, 'onLine', { get: () => false }))
  await page.goto(origin)
  const banner = page.getByText('当前离线。', { exact: false })
  const event = name => page.evaluate(eventName => window.dispatchEvent(new Event(eventName)), name)
  await event('offline')
  await banner.waitFor()
  await event('online')
  await event('online')
  await banner.waitFor({ state: 'hidden' })
  assert.deepEqual(writeRequests, [])
})

test('模拟 Android：先读初始网络状态，返回深链接到首页，确认后才退出', async t => {
  const { page, writeRequests } = await fixture(t)
  await page.addInitScript(() => {
    window.androidBridge = {}
    window.testListeners = {}
    window.testNative = []
    window.Capacitor = {
      PluginHeaders: [
        { name: 'App', methods: [{ name: 'addListener', rtype: 'callback' }, { name: 'exitApp', rtype: 'promise' }] },
        { name: 'Network', methods: [{ name: 'addListener', rtype: 'callback' }, { name: 'getStatus', rtype: 'promise' }] },
        { name: 'SystemBars', methods: [{ name: 'setStyle', rtype: 'promise' }] },
      ],
      nativeCallback: async (plugin, method, options, cb) => {
        if (method !== 'addListener') throw new Error('Unexpected native callback')
        window.testListeners[options.eventName] = cb
        return options.eventName
      },
      nativePromise: async (plugin, method, options) => {
        window.testNative.push([plugin + '.' + method, options])
        if (plugin === 'Network') return { connected: false }
        return {}
      },
    }
  })
  await signedInGoto(page, origin + '/records')
  const banner = page.getByText('当前离线。', { exact: false })
  await banner.waitFor()
  await page.waitForFunction(() => Boolean(window.testListeners.backButton))
  await page.evaluate(() => window.testListeners.networkStatusChange({ connected: true }))
  await banner.waitFor({ state: 'hidden' })
  await page.evaluate(() => window.testListeners.backButton({ canGoBack: false }))
  await page.waitForURL(origin + '/')
  const back = () => page.evaluate(() => window.testListeners.backButton({ canGoBack: false }))
  let confirmation
  page.once('dialog', dialog => { confirmation = dialog.message(); return dialog.dismiss() })
  await back()
  assert.equal(confirmation, '退出星星工坊？')
  let actions = await page.evaluate(() => window.testNative)
  assert.ok(actions.some(([call, options]) => call === 'SystemBars.setStyle' && options.style === 'DARK'))
  assert.ok(!actions.some(([call]) => call === 'App.exitApp'))
  page.once('dialog', dialog => dialog.accept())
  await back()
  actions = await page.evaluate(() => window.testNative)
  assert.equal(actions.filter(([call]) => call === 'App.exitApp').length, 1)
  assert.deepEqual(writeRequests, [])
})

test('页面恢复前台并跨过 UTC+8 零点时重新读取看板', async t => {
  const { page, writeRequests } = await fixture(t)
  await page.addInitScript(() => {
    window.tayeTestTime = Date.parse('2026-12-17T15:59:00Z')
    Date.now = () => window.tayeTestTime
    Object.defineProperty(document, 'hidden', { get: () => false })
  })
  const isProfile = request => new URL(request.url()).pathname === '/api/dashboard/profile'
  const first = page.waitForRequest(isProfile)
  await signedInGoto(page, origin)
  await first
  const refreshed = page.waitForRequest(isProfile)
  await page.evaluate(() => {
    window.tayeTestTime = Date.parse('2026-12-17T16:01:00Z')
    document.dispatchEvent(new Event('visibilitychange'))
  })
  assert.equal((await refreshed).method(), 'GET')
  assert.deepEqual(writeRequests, [])
})
