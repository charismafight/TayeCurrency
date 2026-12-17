import assert from 'node:assert/strict'
import { createServer } from 'node:http'
import { readFile } from 'node:fs/promises'
import { extname, resolve, sep } from 'node:path'
import { after, before, test } from 'node:test'
import { chromium } from 'playwright'
import { fixtureAssetPath, expectAuthenticatedRequest, fixturePassword, fixtureToken, fixtureUsername, fulfillLogin, loginFixture } from './auth-fixture.mjs'

const dist = resolve(process.env.TAYE_TEST_DIST || 'dist')
const types = { '.html': 'text/html', '.js': 'text/javascript', '.css': 'text/css', '.svg': 'image/svg+xml' }
let browser
let server
let origin

before(async () => {
  server = createServer(async (req, res) => {
    try {
      const path = new URL(req.url, 'http://localhost').pathname
      const source = resolve(dist, '.' + (extname(path) ? decodeURIComponent(fixtureAssetPath(path)) : '/index.html'))
      if (!source.startsWith(dist + sep)) throw new Error('outside fixture')
      res.setHeader('Content-Type', types[extname(source)] || 'application/octet-stream')
      res.end(await readFile(source))
    } catch { res.writeHead(404).end() }
  })
  await new Promise((resolve, reject) => server.once('error', reject).listen(0, '127.0.0.1', resolve))
  origin = 'http://127.0.0.1:' + server.address().port
  browser = await chromium.launch({ channel: process.env.TAYE_BROWSER_CHANNEL || 'msedge', headless: true })
})
after(async () => {
  try { await browser?.close() } finally { server?.close() }
})

async function fixture(t, { seconds = 1800, redirect = false } = {}) {
  const context = await browser.newContext({ serviceWorkers: 'block' })
  t.after(() => context.close())
  const state = { loginCount: 0, reads: [], external: [] }
  await context.route('**/*', async route => {
    const req = route.request()
    const url = new URL(req.url())
    if (url.origin !== origin) {
      state.external.push({ origin: url.origin, bearer: Boolean(req.headers().authorization) })
      return route.abort()
    }
    if (!url.pathname.startsWith('/api/')) return route.continue()
    if (url.pathname === '/api/auth/login') {
      state.loginCount += 1
      if (req.postDataJSON().username !== fixtureUsername || req.postDataJSON().password !== fixturePassword) return route.fulfill({ status: 401 })
      return fulfillLogin(route, seconds)
    }
    expectAuthenticatedRequest(route)
    state.reads.push(url.pathname)
    if (redirect && url.pathname === '/api/dashboard/profile')
      return route.fulfill({ status: 302, headers: { Location: 'https://untrusted.invalid/not-the-api' } })
    return route.fulfill({ status: 503, json: { success: false } })
  })
  return { state, page: await context.newPage() }
}

test('guest cannot read protected routes; invalid password stays signed out; correct sign-in is memory-only', async t => {
  const { page, state } = await fixture(t)
  await page.goto(origin + '/settings')
  await page.waitForURL(url => url.pathname === '/login' && url.searchParams.get('next') === '/settings')
  await page.getByRole('heading', { name: '登录' }).waitFor()
  assert.deepEqual(state.reads, [])
  await page.getByLabel('账号', { exact: true }).fill(fixtureUsername)
  await page.getByLabel('密码', { exact: true }).fill('wrong-fixture-password')
  await page.getByRole('button', { name: '登录', exact: true }).click()
  await page.getByText('账号或密码不正确。').waitFor()
  assert.equal(await page.getByLabel('密码', { exact: true }).inputValue(), '')
  assert.equal(await page.getByRole('navigation').count(), 0)
  await loginFixture(page)
  await page.getByRole('heading', { name: '设置' }).waitFor()
  const storage = await page.evaluate(() => JSON.stringify([localStorage, sessionStorage, document.cookie]))
  assert(!storage.includes(fixtureToken))
  assert(!storage.includes(fixturePassword))
  assert(!storage.includes('ignored-fixture'))
  await page.reload()
  await page.getByRole('heading', { name: '登录' }).waitFor()
  assert.deepEqual(state.reads, [])
  assert.equal(state.loginCount, 2)
})

test('explicit logout removes private navigation/content but preserves pending-write journal', async t => {
  const { page } = await fixture(t)
  await page.goto(origin + '/settings')
  await loginFixture(page)
  await page.getByRole('heading', { name: '设置' }).waitFor()
  await page.evaluate(() => localStorage.setItem('taye.records.unknown.v1', 'fixture-unknown'))
  await page.getByRole('button', { name: '退出登录' }).click()
  await page.getByRole('heading', { name: '登录' }).waitFor()
  assert.equal(await page.getByRole('heading', { name: '设置' }).count(), 0)
  assert.equal(await page.getByRole('navigation').count(), 0)
  assert.equal(await page.evaluate(() => localStorage.getItem('taye.records.unknown.v1')), 'fixture-unknown')
})

test('expiration automatically returns the app to login and clears the protected UI', async t => {
  const { page } = await fixture(t, { seconds: 1.5 })
  await page.goto(origin + '/settings')
  await loginFixture(page)
  await page.getByRole('heading', { name: '设置' }).waitFor()
  await page.getByText('登录已过期，请重新登录。').waitFor()
  assert.equal(await page.getByRole('heading', { name: '设置' }).count(), 0)
})

test('API redirect and malicious login return URL cannot send a token off-origin', async t => {
  const { page, state } = await fixture(t, { redirect: true })
  await page.goto(origin + '/login?next=' + encodeURIComponent('//untrusted.invalid'))
  await loginFixture(page)
  await page.waitForURL(origin + '/')
  await page.getByText('部分首页数据加载失败。').waitFor()
  assert(state.reads.includes('/api/dashboard/profile'))
  assert.deepEqual(state.external, [])
})

test('username starts empty and is required; wrong username gives the same error', async t => {
  const { page, state } = await fixture(t)
  await page.goto(origin + '/settings')
  const username = page.getByRole('textbox', { name: '账号', exact: true })
  const password = page.getByLabel('密码', { exact: true })
  const submit = page.getByRole('button', { name: '登录', exact: true })
  assert.equal(await username.inputValue(), '')
  assert.equal(await username.getAttribute('autocomplete'), 'username')
  assert.equal(await password.getAttribute('autocomplete'), 'current-password')
  await username.fill(' ')
  await password.fill(fixturePassword)
  assert(await submit.isDisabled())
  assert.equal(state.loginCount, 0)
  await username.fill('wrong-account')
  await submit.click()
  await page.getByText('账号或密码不正确。').waitFor()
  assert.equal(state.loginCount, 1)
  assert.equal(await password.inputValue(), '')
  assert.deepEqual(state.reads, [])
  await loginFixture(page)
  await page.getByRole('heading', { name: '设置' }).waitFor()
  assert.equal(state.loginCount, 2)
})
