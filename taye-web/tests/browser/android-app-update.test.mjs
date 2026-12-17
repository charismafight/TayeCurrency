import { chromium } from 'playwright'
import assert from 'node:assert/strict'
import { readFile, mkdtemp, rm } from 'node:fs/promises'
import { promisify } from 'node:util'
import { execFile } from 'node:child_process'
import { tmpdir } from 'node:os'
import { test, before, after } from 'node:test'
import { basename, dirname, extname, join, resolve, sep } from 'node:path'
const origin = 'https://taye-updater-fixture.invalid'
const api = 'https://taye.kind-knowledge.top:40443'
const mime = { '.html': 'text/html', '.css': 'text/css', '.js': 'text/javascript', '.png': 'image/png', '.svg': 'image/svg+xml' }
// All traffic, including the configured production origin, is intercepted below.
let dist
let browser
before(async () => {
  dist = await mkdtemp(join(tmpdir(), 'taye-updater-fixture-'))
  await promisify(execFile)(process.execPath, [
    'node_modules/vite/bin/vite.js', 'build', '--mode', 'android', '--outDir', dist,
  ], { env: { ...process.env, VITE_API_BASE_URL: api + '/api', VITE_ANDROID_SMOKE: 'false', VITE_RELEASE_SHA: '' }, timeout: 45_000 })
  browser = await chromium.launch({ channel: process.env.TAYE_BROWSER_CHANNEL || 'msedge', headless: true })
})
after(async () => {
  try {
    await browser?.close()
  } finally {
    if (dist && dirname(resolve(dist)) === resolve(tmpdir()) && basename(dist).startsWith('taye-updater-fixture-'))
      await rm(dist, { recursive: true, force: true })
  }
})
async function fixture(native, options, fn) {
  const ctx = await browser.newContext({ viewport: { width: 390, height: 844 }, serviceWorkers: 'block' })
  const login = []
  const unexpected = []
  if (native) await ctx.addInitScript((opts) => {
    window.qa = { methods: [], pending: [] }
    window.androidBridge = {}
    window.Capacitor = {
      PluginHeaders: [{ name: 'TayeAppUpdate', methods: ['check','install'].map(name=>({name, rtype:'promise'})) }],
      nativePromise(plugin, method) {
        if (plugin !== 'TayeAppUpdate') return Promise.resolve({})
        window.qa.methods.push(method)
        if (method === 'check') {
          const n = window.qa.methods.filter(x=>x==='check').length
          if (opts.failFirst && n === 1) return Promise.reject(new Error('offline'))
          return Promise.resolve({ currentVersionCode: 3, currentVersionName: '1.1', update: opts.equal ? undefined : { versionCode: 4, versionName:'1.2', notes:'<script>window.qaUnsafe = true</script>' } })
        }
        const n = window.qa.methods.filter(x=>x==='install').length
        if (opts.rejectInstall) return Promise.reject(new Error('APK hash mismatch'))
        if (opts.pendingInstall) return new Promise(done => window.qa.pending.push(done))
        return Promise.resolve({ result: n === 1 ? 'permission' : 'installer' })
      }
    }
  }, options)
  await ctx.route('**/*', async route => {
    const request = route.request()
    const u = new URL(request.url())
    if (u.origin === api && u.pathname.startsWith('/api/')) {
      if (u.pathname === '/api/auth/login' && request.method() === 'POST') {
        login.push(request.postDataJSON())
        return route.fulfill({ json: { tokenType:'Bearer', accessToken:'qa-synthetic-token', expiresIn:1800 },
          headers: { 'access-control-allow-origin': origin } })
      }
      if (request.method() === 'OPTIONS') return route.fulfill({ status:204, headers:{
        'access-control-allow-origin':origin, 'access-control-allow-methods':'POST, GET, OPTIONS',
        'access-control-allow-headers':'content-type, authorization' } })
      return route.fulfill({ status: 503, headers:{ 'access-control-allow-origin':origin } })
    }
    if (u.origin !== origin) { unexpected.push(u.origin + u.pathname); return route.abort() }
    const path = resolve(dist, '.' + (extname(u.pathname) ? decodeURIComponent(u.pathname) : '/index.html'))
    if (!path.startsWith(dist + sep)) return route.abort()
    try { await route.fulfill({ body: await readFile(path), contentType: mime[extname(path)] || 'application/octet-stream' }) }
    catch { await route.fulfill({ status:404 }) }
  })
  try {
    const page = await ctx.newPage()
    await fn(page, login)
    assert.deepEqual(unexpected, [])
  } finally { await ctx.close() }
}
const calls = page=>page.evaluate(()=>window.qa.methods)
const banner = page=>page.getByRole('complementary',{name:'安卓更新'})
const loginHeading = page=>page.getByRole('heading',{name:'登录'})
test('pre-login launch, escaped notes, permission -> explicit second tap', () => fixture(true, {}, async page=>{
    await page.goto(origin)
    await loginHeading(page).waitFor()
    await banner(page).getByText('发现新版本 1.2').waitFor()
    assert.deepEqual(await calls(page),['check'])
    assert.equal(await banner(page).locator('script').count(),0)
    await banner(page).getByRole('button',{name:'下载并安装'}).click()
    await banner(page).getByText('允许 Taye 安装未知应用后',{exact:false}).waitFor()
    await page.evaluate(()=>window.dispatchEvent(new Event('focus')))
    assert.deepEqual(await calls(page),['check','install'])
    await banner(page).getByRole('button',{name:'下载并安装'}).click()
    await banner(page).getByText('取消安装不会影响当前版本',{exact:false}).waitFor()
    assert.deepEqual(await calls(page),['check','install','install'])
}))
test('offline startup leaves sign-in available; Settings manual retry', () => fixture(true, { failFirst:true }, async (page,login)=>{
    await page.goto(origin + '/settings')
    await loginHeading(page).waitFor()
    await page.waitForFunction(()=>window.qa.methods.length===1)
    assert.equal(await banner(page).count(),0)
    await page.getByLabel('账号').fill('local-fixture-user')
    await page.getByLabel('密码').fill('local-fixture-password')
    await page.getByRole('button',{name:'登录',exact:true}).click()
    await page.getByRole('heading',{name:'设置'}).waitFor()
    await page.getByRole('button',{name:'检查更新'}).click()
    await banner(page).waitFor()
    assert.equal(login.length,1)
    assert.deepEqual(await calls(page),['check','check'])
}))
test('tamper/error returns retry text, never success', () => fixture(true, { rejectInstall:true }, async page=>{
    await page.goto(origin)
    await banner(page).getByRole('button',{name:'下载并安装'}).click()
    await banner(page).getByText('APK hash mismatch',{exact:true}).waitFor()
    assert.equal(await banner(page).getByText('取消安装不会影响当前版本',{exact:false}).count(),0)
    assert.deepEqual(await calls(page),['check','install'])
}))
test('equal version not offered', () => fixture(true, { equal:true }, async page=>{
    await page.goto(origin)
    await loginHeading(page).waitFor()
    await page.waitForFunction(()=>window.qa.methods.length===1)
    assert.equal(await banner(page).count(),0)
}))
test('regular Web no APK UI', () => fixture(false, {}, async page=>{
    await page.goto(origin)
    await loginHeading(page).waitFor()
    assert.equal(await banner(page).count(),0)
}))
test('in-flight install keeps the update visible; sign-in not blocked', () => fixture(true, { pendingInstall:true }, async page=>{
    await page.goto(origin)
    await banner(page).getByRole('button',{name:'下载并安装'}).click()
    await page.waitForFunction(()=>window.qa.pending.length===1)
    assert.equal(await banner(page).getByRole('button',{name:'稍后',exact:true}).isDisabled(),true)
    assert.equal(await page.getByLabel('账号').isDisabled(),false)
    await page.evaluate(()=>window.qa.pending.shift()({result:'installer'}))
    await banner(page).getByText('取消安装不会影响当前版本',{exact:false}).waitFor()
}))
