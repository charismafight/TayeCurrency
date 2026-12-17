import assert from 'node:assert/strict'
import { execFile } from 'node:child_process'
import { readFile, mkdtemp, rm } from 'node:fs/promises'
import { tmpdir } from 'node:os'
import { basename, dirname, extname, join, resolve, sep } from 'node:path'
import { after, before, test } from 'node:test'
import { promisify } from 'node:util'
import { chromium } from 'playwright'
import { fixtureAssetPath, fixturePassword, fixtureUsername, loginFixture } from './auth-fixture.mjs'

const origin = 'https://taye-remember-fixture.invalid'
const api = origin + '/api'
const mime = { '.html': 'text/html', '.js': 'text/javascript', '.css': 'text/css', '.svg': 'image/svg+xml' }
const token = n => 'fixture-android-refresh-12345678901234567-' + n
const access = n => 'fixture-short-access-' + n
let output
let browser

before(async () => {
  output = await mkdtemp(join(tmpdir(), 'taye-remember-fixture-'))
  await promisify(execFile)(process.execPath, [
    'node_modules/vite/bin/vite.js', 'build', '--outDir', output,
  ], { env: { ...process.env, VITE_API_BASE_URL: api }, timeout: 45_000 })
  browser = await chromium.launch({ channel: process.env.TAYE_BROWSER_CHANNEL || 'msedge', headless: true })
})
after(async () => {
  try {
    await browser?.close()
  } finally {
    if (output && dirname(resolve(output)) === resolve(tmpdir()) && basename(output).startsWith('taye-remember-fixture-'))
      await rm(output, { recursive: true, force: true })
  }
})

async function fixture(t, { seed, failWrite = false, native = true, rejectRemember = false, expireAccessAtApi = false, rejectRecordWrite = false } = {}) {
  const context = await browser.newContext({ serviceWorkers: 'block' })
  t.after(() => context.close())
  const state = { recordWrites: 0, vault: seed, refreshFailure: null, calls: [], external: [], reads: [], writes: [], revokes: [], login: [], refresh: [] }
  let serial = 0
  let lastAccess
  let lastRefresh = seed
  await context.exposeBinding('testVault', (_, method, opts) => {
    state.calls.push(method)
    if (method === 'read') {
      assert.equal(opts.scope, api)
      return { token: state.vault }
    }
    if (method === 'write') {
      assert.equal(opts.scope, api)
      state.writes.push(opts.token)
      if (failWrite) throw new Error('fixture vault write failed')
      state.vault = opts.token
      return {}
    }
    if (method === 'clear') {
      state.vault = undefined
      return {}
    }
    throw new Error('unknown device vault method')
  })
  if (native) await context.addInitScript(() => {
    window.androidBridge = {}
    window.Capacitor = {
      PluginHeaders: [{ name: 'TayeSecureSession', methods: ['read', 'write', 'clear'].map(name => ({ name, rtype: 'promise' })) }, { name: 'Camera', methods: [{ name: 'getPhoto', rtype: 'promise' }] }],
      nativePromise: (plugin, method, options) => {
        if (plugin === 'Camera' && method === 'getPhoto') return { webPath: '/fixture.png', format: 'png' }
        if (plugin !== 'TayeSecureSession') throw new Error('unexpected plugin')
        return window.testVault(method, options)
      },
    }
  })
  await context.route('**/*', async route => {
    const req = route.request()
    const url = new URL(req.url())
    if (url.origin !== origin) {
      state.external.push(url.origin)
      return route.abort()
    }
    function credentials(withRefresh) {
      serial += 1
      lastAccess = access(serial)
      if (withRefresh) lastRefresh = token(serial)
      return { tokenType: 'Bearer', accessToken: lastAccess, expiresIn: 1800,
        ...(withRefresh ? { refreshToken: lastRefresh } : {}) }
    }
    if (url.pathname === '/fixture.png') return route.fulfill({ contentType: 'image/png', body: Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jLxQAAAAASUVORK5CYII=', 'base64') })
    if (url.pathname.startsWith('/api/')) {
      const json = url.pathname.startsWith('/api/auth/') && req.method() === 'POST' ? req.postDataJSON() : undefined
      switch (url.pathname.toLowerCase()) {
        case '/api/auth/login':
          assert.equal(req.headers().authorization, undefined)
          state.login.push(json)
          assert.equal(json.username, fixtureUsername)
          assert.equal(json.password, fixturePassword)
          if (rejectRemember && json.rememberDevice) return route.fulfill({ status: 503 })
          return route.fulfill({ json: credentials(json.rememberDevice === true) })
        case '/api/auth/refresh':
          assert.equal(req.headers().authorization, undefined)
          state.refresh.push(json)
          if (state.refreshFailure) return route.fulfill({ status: state.refreshFailure })
          if (!lastRefresh || json.refreshToken !== lastRefresh) return route.fulfill({ status: 401 })
          return route.fulfill({ json: credentials(true) })
        case '/api/auth/logout':
          state.revokes.push({ json, bearer: req.headers().authorization })
          if (json.refreshToken === lastRefresh) lastRefresh = undefined
          return route.fulfill({ status: 204 })
        case '/api/starrecords':
          if (req.method() === 'POST' && rejectRecordWrite) {
            state.recordWrites += 1
            assert.equal(req.headers().authorization, 'Bearer ' + lastAccess)
            return route.fulfill({ status: 401 })
          }
          return route.fulfill({ status: 503 })
        case '/api/starrecords/templates':
          assert.equal(req.headers().authorization, 'Bearer ' + lastAccess)
          return route.fulfill({ json: { success: true, data: { '吃饭光盘': 1 } } })
        case '/api/starrecords/paged':
          assert.equal(req.headers().authorization, 'Bearer ' + lastAccess)
          return route.fulfill({ json: { success: true, data: { items: [], totalCount: 0 } } })
        default:
          state.reads.push([req.method(), req.headers().authorization])
          if (expireAccessAtApi && req.headers().authorization === 'Bearer ' + access(1)) return route.fulfill({ status: 401 })
          assert.equal(req.headers().authorization, 'Bearer ' + lastAccess)
          return route.fulfill({ status: 503, json: { success: false } })
      }
    }
    try {
      const pathname = url.pathname
      const file = resolve(output, '.' + (extname(pathname) ? decodeURIComponent(fixtureAssetPath(pathname)) : '/index.html'))
      if (!file.startsWith(output + sep)) throw new Error('outside fixture')
      return route.fulfill({ body: await readFile(file), contentType: mime[extname(file)] || 'application/octet-stream' })
    } catch { return route.fulfill({ status: 404 }) }
  })
  return { page: await context.newPage(), state }
}

test('APK vault remembers only refresh token; cold start rotates it and logout revokes latest plus clears', async t => {
  const { page, state } = await fixture(t)
  await page.goto(origin + '/settings')
  assert.equal(await page.getByRole('checkbox', { name: '记住此设备' }).isChecked(), true)
  await loginFixture(page)
  await page.getByRole('heading', { name: '设置' }).waitFor()
  assert.deepEqual(state.login, [{ username: fixtureUsername, password: fixturePassword, rememberDevice: true }])
  assert.deepEqual(state.writes, [token(1)])
  await page.reload()
  await page.getByRole('heading', { name: '设置' }).waitFor()
  assert.equal(state.login.length, 1)
  assert.deepEqual(state.refresh, [{ refreshToken: token(1) }])
  assert.deepEqual(state.writes, [token(1), token(2)])
  const saved = await page.evaluate(() => JSON.stringify([localStorage, sessionStorage, document.cookie]))
  for (const secret of [fixturePassword, token(1), token(2), access(1), access(2)]) assert(!saved.includes(secret))
  const revoked = page.waitForResponse(response => response.url() === api + '/auth/logout')
  await page.getByRole('button', { name: '退出登录' }).click()
  assert.equal((await revoked).status(), 204)
  await page.getByRole('heading', { name: '登录' }).waitFor()
  assert.deepEqual(state.revokes, [{ json: { refreshToken: token(2) }, bearer: 'Bearer ' + access(2) }])
  assert.equal(state.vault, undefined)
  await page.reload()
  await page.getByRole('heading', { name: '登录' }).waitFor()
  assert.equal(state.refresh.length, 1)
  assert.deepEqual(state.external, [])
})

test('transient cold-start failure keeps the token and offers retry; definitive 401 clears it', async t => {
  const { page, state } = await fixture(t, { seed: token(80) })
  state.refreshFailure = 503
  await page.goto(origin + '/settings')
  const retry = page.getByRole('button', { name: '重试设备登录' })
  await retry.waitFor()
  assert.equal(state.vault, token(80))
  assert.deepEqual(state.reads, [])
  state.refreshFailure = 401
  await retry.click()
  await retry.waitFor({ state: 'hidden' })
  assert.equal(state.vault, undefined)
  assert.equal(state.refresh.length, 2)
  assert.deepEqual(state.reads, [])
})

test('native vault failure gracefully allows only current sign-in', async t => {
  const { page, state } = await fixture(t, { failWrite: true })
  await page.goto(origin + '/settings')
  await loginFixture(page)
  await page.getByText('此次可以继续使用，但设备未能保存登录状态。').waitFor()
  await page.getByRole('heading', { name: '设置' }).waitFor()
  assert.equal(state.vault, undefined)
  await page.reload()
  await page.getByRole('heading', { name: '登录' }).waitFor()
  assert.deepEqual(state.refresh, [])
})

test('multiple APK 401 responses perform one refresh only and do not replay application requests', async t => {
  const { page, state } = await fixture(t, { expireAccessAtApi: true })
  await page.goto(origin)
  const refreshed = page.waitForResponse(response => response.url() === api + '/auth/refresh')
  await loginFixture(page)
  await refreshed
  await page.getByTestId('native-command-center').getByRole('status').filter({ hasText: '项数据暂未同步' }).waitFor()
  assert.equal(state.refresh.length, 1)
  assert(state.reads.length >= 3)
  assert(state.reads.every(([method, header]) => method === 'GET' && header === 'Bearer ' + access(1)))
  assert.deepEqual(state.external, [])
})

test('mode disabled by server is clear and owner can request current session only', async t => {
  const { page, state } = await fixture(t, { rejectRemember: true })
  await page.goto(origin + '/settings')
  await page.getByLabel('账号', { exact: true }).fill(fixtureUsername)
  await page.getByLabel('密码', { exact: true }).fill(fixturePassword)
  await page.getByRole('button', { name: '登录', exact: true }).click()
  await page.getByText('设备记住登录暂不可用。可以取消「记住此设备」后登录。').waitFor()
  await page.getByRole('checkbox', { name: '记住此设备' }).uncheck()
  await loginFixture(page)
  await page.getByRole('heading', { name: '设置' }).waitFor()
  assert.deepEqual(state.login.map(body => body.rememberDevice), [true, undefined])
  assert.deepEqual(state.writes, [])
})

test('Web never asks for a remembered login or calls Android vault', async t => {
  const { page, state } = await fixture(t, { native: false, seed: token(80) })
  await page.goto(origin + '/settings')
  await page.getByRole('heading', { name: '登录' }).waitFor()
  assert.equal(await page.getByRole('checkbox', { name: '记住此设备' }).count(), 0)
  await loginFixture(page)
  await page.getByRole('heading', { name: '设置' }).waitFor()
  await page.reload()
  await page.getByRole('heading', { name: '登录' }).waitFor()
  assert.deepEqual(state.calls, [])
  assert.deepEqual(state.refresh, [])
  assert.deepEqual(state.login, [{ username: fixtureUsername, password: fixturePassword }])
})

test('an APK write receiving 401 is not replayed after session renewal; journal remains gated', async t => {
  const { page, state } = await fixture(t, { rejectRecordWrite: true })
  await page.goto(origin + '/records')
  await loginFixture(page)
  await page.getByText('每次记 1 星。').waitFor()
  await page.getByRole('button', { name: '拍照' }).click()
  await page.getByAltText('待上传照片').waitFor()
  const rotated = page.waitForResponse(response => response.url() === api + '/auth/refresh')
  const save = page.getByRole('button', { name: '保存光盘记录' })
  await save.click()
  await rotated
  await page.getByRole('heading', { name: '保存结果待确认' }).waitFor()
  assert.equal(state.recordWrites, 1)
  assert(await save.isDisabled())
  assert.equal(state.refresh.length, 1)
  assert.deepEqual(state.external, [])
})
