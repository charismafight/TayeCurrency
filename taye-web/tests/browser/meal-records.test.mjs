import assert from 'node:assert/strict'
import { createServer } from 'node:http'
import { readFile } from 'node:fs/promises'
import { resolve, extname, sep } from 'node:path'
import { after, before, test } from 'node:test'
import { chromium } from 'playwright'
import { fixtureAssetPath, fulfillLogin, expectAuthenticatedRequest, loginFixture, signedInGoto } from './auth-fixture.mjs'

const root = resolve(process.env.TAYE_TEST_DIST || 'dist')
const png = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jLxQAAAAASUVORK5CYII=', 'base64')
const types = { '.html': 'text/html', '.js': 'text/javascript', '.css': 'text/css', '.svg': 'image/svg+xml' }
let server
let browser
let origin

before(async () => {
  server = createServer(async (req, res) => {
    try {
      const url = new URL(req.url, 'http://localhost')
      const name = ['/', '/records', '/login'].includes(url.pathname) ? '/index.html' : url.pathname
      const file = resolve(root, '.' + decodeURIComponent(fixtureAssetPath(name)))
      if (!file.startsWith(root + sep)) throw new Error('outside fixture')
      res.setHeader('Content-Type', types[extname(file)] || 'application/octet-stream')
      res.end(await readFile(file))
    } catch { res.writeHead(404).end() }
  })
  await new Promise((done, fail) => { server.once('error', fail); server.listen(0, '127.0.0.1', done) })
  origin = 'http://127.0.0.1:' + server.address().port
  browser = await chromium.launch({ channel: process.env.TAYE_BROWSER_CHANNEL || 'msedge', headless: true })
})
after(async () => {
  try { await browser?.close() } finally { server?.close() }
})

async function fixture(t, mode = 'ok', seed = [], secure = false) {
  const fixtureOrigin = secure ? origin.replace('http:', 'https:') : origin
  const context = await browser.newContext({ timezoneId: 'America/Los_Angeles', serviceWorkers: 'block' })
  t.after(() => context.close())
  const page = await context.newPage()
  const state = { posts: [], puts: [], deletes: [], records: seed.slice(), readDates: [], filters: [], errors: [] }
  const ok = (route, data, status = 200) => route.fulfill({ status, json: { success: true, data } })
  await context.route('**/*', async route => {
    const request = route.request()
    const u = new URL(request.url())
    if (u.origin !== fixtureOrigin) {
      state.errors.push('unexpected external request: ' + u.origin)
      return route.abort()
    }
    if (u.pathname === '/fixture-camera/mock.png')
      return route.fulfill({ body: png, contentType: 'image/png' })
    if (u.pathname === '/star-images/mock.png') {
      expectAuthenticatedRequest(route)
      return route.fulfill({ body: png, contentType: 'image/png' })
    }
    if (!u.pathname.startsWith('/api/')) {
      if (!secure) return route.continue()
      // Synthetic HTTPS for Android photo policy, with local assets and no TLS/network request.
      const name = ['/records', '/login'].includes(u.pathname) ? '/index.html' : u.pathname
      const file = resolve(root, '.' + decodeURIComponent(fixtureAssetPath(name)))
      if (!file.startsWith(root + sep)) return route.fulfill({ status: 404 })
      return route.fulfill({ path: file, contentType: types[extname(file)] || 'application/octet-stream' })
        .catch(() => route.fulfill({ status: 404 }))
    }
    if (u.pathname === '/api/auth/login') return fulfillLogin(route)
    expectAuthenticatedRequest(route)

    const single = /^\/api\/starrecords\/(\d+)$/.exec(u.pathname.toLowerCase())
    if (single) {
      const id = Number(single[1])
      const i = state.records.findIndex(row => row.id === id)
      const row = state.records[i]
      if (!row) return route.fulfill({ status: 404 })
      if (request.method() === 'GET') return ok(route, row)
      if (request.method() === 'PUT') {
        const form = await new Request(request.url(), {
          method: 'PUT', headers: { 'Content-Type': request.headers()['content-type'] }, body: request.postDataBuffer(),
        }).formData()
        state.puts.push({ id, form })
        const changed = {
          ...row, type: form.get('Type'), reason: form.get('Reason'), date: new Date(form.get('Date')).toISOString(),
          starCount: Number(form.get('StarCount')), notes: form.get('Notes'),
          imagePath: form.has('ImageFile') ? 'star-images/mock.png' : row.imagePath,
        }
        state.records[i] = changed
        return mode === 'edit-lost' ? route.abort('connectionreset') : ok(route, changed)
      }
      if (request.method() === 'DELETE') {
        state.deletes.push(id)
        state.records.splice(i, 1)
        return mode === 'delete-lost' ? route.fulfill({ status: 500, json: { success: false } }) : ok(route, true)
      }
    }
    switch (request.method() + ' ' + u.pathname.toLowerCase()) {
      case 'GET /api/starrecords/templates':
        switch (u.searchParams.get('type')) {
          case 'Reward': return ok(route, { '吃饭光盘': 1, '阅读': 2 })
          case 'Spend': return ok(route, { '游戏时间': -3 })
          case 'Punish': return ok(route, { '没按时睡觉': -2 })
          default: return route.fulfill({ status: 422 })
        }
      case 'GET /api/starrecords/paged': {
        const start = u.searchParams.get('startDate')
        if (start) {
          state.readDates.push([start, u.searchParams.get('endDate')])
          if (mode === 'no-read') return route.fulfill({ status: 503, json: { success: false } })
        }
        const end = u.searchParams.get('endDate')
        const type = u.searchParams.get('type')
        const page = Number(u.searchParams.get('page') || 1)
        const size = Number(u.searchParams.get('pageSize') || 20)
        state.filters.push({ start, end, type, page })
        if (mode === 'race' && type === 'Spend') await new Promise(resolve => setTimeout(resolve, 140))
        const filtered = state.records.filter(row => (!type || row.type === type) &&
          (!start || row.date >= start) && (!end || row.date <= end)).slice().reverse()
        return ok(route, { items: filtered.slice((page - 1) * size, page * size), totalCount: filtered.length })
      }
      case 'GET /api/dashboard/profile':
        return ok(route, { levelNumber: 7, starBalance: 10 + state.records.reduce((sum, row) => sum + row.starCount, 0) })
      case 'GET /api/dashboard/tasks':
        return ok(route, { tasks: [{ id: 'clean_plate', current: state.records.filter(row => row.reason === '吃饭光盘').length, target: 2 }] })
      case 'GET /api/dashboard/activities':
        return ok(route, { items: [], totalCount: 0, page: 1 })
      case 'GET /api/starrecords/statistics':
        return ok(route, { currentBalance: 10, totalSpend: 0, gameMinutes: 50 })
      case 'GET /api/dashboard/crafting':
      case 'GET /api/achievement':
        return ok(route, [])
      case 'POST /api/starrecords': {
        const fields = new Request(request.url(), {
          method: 'POST', headers: { 'Content-Type': request.headers()['content-type'] }, body: request.postDataBuffer(),
        })
        const form = await fields.formData()
        state.posts.push(form)
        const photo = form.get('ImageFile')
        if (mode === 'auth-write') return route.fulfill({ status: 401 })
        if (mode === 'validation') return route.fulfill({ status: 400, json: { success: false } })
        const record = {
          id: Math.max(0, ...state.records.map(row => row.id)) + 1, date: new Date(form.get('Date')).toISOString(),
          type: form.get('Type'), notes: form.get('Notes'), reason: form.get('Reason'), starCount: Number(form.get('StarCount')),
          imagePath: photo ? 'star-images/mock.png' : null,
        }
        if (mode !== 'no-read' && mode !== 'uncommitted') state.records.push(record)
        if (mode === 'lost') return route.abort('connectionreset')
        if (mode === 'no-read' || mode === 'uncommitted') return route.fulfill({ status: 503, json: { success: false } })
        return ok(route, record, 201)
      }
      default:
        state.errors.push('unexpected API request: ' + request.method() + ' ' + u.pathname)
        return route.fulfill({ status: 404 })
    }
  })
  return { page, state }
}

async function enter(page) {
  await signedInGoto(page, origin + '/records')
  await page.getByText('每次记 1 星。').waitFor()
  const save = page.getByRole('button', { name: '保存光盘记录' })
  await page.waitForFunction(() => !document.querySelector('button[type=submit]').disabled)
  return save
}

test('看板导航、Web 无照片和带照片的两笔流水、进度与余额刷新', async t => {
  const { page, state } = await fixture(t)
  await signedInGoto(page, origin)
  await page.getByRole('link', { name: '快速记一笔' }).click()
  await page.waitForURL(url => url.pathname === '/records')
  await page.getByText('每次记 1 星。').waitFor()
  await page.getByLabel('时间（北京时间 UTC+8）').fill('2026-12-17T12:20')
  const save = page.getByRole('button', { name: '保存光盘记录' })
  await save.click()
  await page.getByText('已保存：吃饭光盘 #1。').waitFor()
  await page.waitForFunction(() => document.querySelector('[data-testid=progress]').textContent === '1/2')
  assert.equal(await page.getByTestId('balance').textContent(), '11')
  assert.equal(state.posts[0].get('Date'), '2026-12-17T12:20:00+08:00')
  assert.equal(state.posts[0].get('ImageFile'), null)
  assert.equal(state.posts[0].get('Type'), 'Gain')
  assert.equal(state.posts[0].get('UserId'), 'Taye')
  await page.getByLabel('照片（可选）').setInputFiles({ name: 'synthetic.png', mimeType: 'image/png', buffer: png })
  await page.getByAltText('待上传照片').waitFor()
  await save.click()
  await page.getByText('已保存：吃饭光盘 #2。').waitFor()
  await page.waitForFunction(() => document.querySelector('[data-testid=progress]').textContent === '2/2')
  await page.getByAltText('记录照片').waitFor()
  assert.equal(state.posts[1].get('ImageFile').name, 'synthetic.png')
  assert.equal(await page.getByTestId('balance').textContent(), '12')
  assert.equal(state.posts.length, 2)
  assert.deepEqual(state.errors, [])
})

test('响应丢失已入账：同步双提交只写一次，刷新后仍锁定，按补录日期核对', async t => {
  const { page, state } = await fixture(t, 'lost')
  const save = await enter(page)
  await page.getByLabel('时间（北京时间 UTC+8）').fill('2026-12-12T13:30')
  await page.evaluate(() => {
    const form = document.querySelector('form')
    form.requestSubmit()
    form.requestSubmit()
  })
  await page.getByRole('heading', { name: '保存结果待确认' }).waitFor()
  assert.equal(state.posts.length, 1)
  assert(await save.isDisabled())
  await page.reload()
  await loginFixture(page)
  await page.getByRole('heading', { name: '保存结果待确认' }).waitFor()
  assert(await save.isDisabled())
  await page.getByRole('button', { name: '按记录日期核对' }).click()
  await page.getByText(/2026-12-12 奖励流水/).waitFor()
  assert.deepEqual(state.readDates, [['2026-12-11T16:00:00.000Z', '2026-12-12T15:59:59.999Z']])
  await page.getByRole('button', { name: '我核对已入账，不再提交' }).click()
  await page.getByText('已按你的核对结果关闭待确认记录，没有再次提交。').waitFor()
  assert.equal(state.posts.length, 1)
  assert.deepEqual(state.errors, [])
})

test('5xx 后核对接口也失败，不解锁、不自动重提', async t => {
  const { page, state } = await fixture(t, 'no-read')
  const save = await enter(page)
  await save.click()
  await page.getByRole('heading', { name: '保存结果待确认' }).waitFor()
  await page.getByRole('button', { name: '按记录日期核对' }).click()
  await page.getByText('暂时无法读取该日流水，仍不会发起新的保存。').waitFor()
  assert(await save.isDisabled())
  assert.equal(await page.getByRole('button', { name: /解锁/ }).count(), 0)
  assert.equal(state.posts.length, 1)
  assert.deepEqual(state.errors, [])
})

test('明确 400 拒绝，不显示待确认并保留原表单日期', async t => {
  const { page, state } = await fixture(t, 'validation')
  const save = await enter(page)
  const date = page.getByLabel('时间（北京时间 UTC+8）')
  await date.fill('2026-12-10T12:20')
  await save.click()
  await page.getByText(/服务未接受这次操作/).waitFor()
  assert.equal(await date.inputValue(), '2026-12-10T12:20')
  assert(!(await save.isDisabled()))
  assert.equal(state.posts.length, 1)
  assert.deepEqual(state.errors, [])
})

test('5xx 未入账时需人工确认才解锁，解锁本身不写入', async t => {
  const { page, state } = await fixture(t, 'uncommitted')
  const save = await enter(page)
  await save.click()
  await page.getByRole('heading', { name: '保存结果待确认' }).waitFor()
  await page.getByRole('button', { name: '按记录日期核对' }).click()
  await page.getByText('当天没有奖励流水。').waitFor()
  await page.getByRole('button', { name: '我核对未入账，解锁表单' }).click()
  await page.getByText(/表单已解锁/).waitFor()
  assert(!(await save.isDisabled()))
  assert.equal(state.posts.length, 1)
  assert.deepEqual(state.errors, [])
})

test('模拟 Android bridge：无图不提交，拍照及相册各能上传一笔', async t => {
  const { page, state } = await fixture(t)
  await page.addInitScript(() => {
    window.androidBridge = {}
    window.cameraSources = []
    window.Capacitor = {
      PluginHeaders: [{ name: 'Camera', methods: [{ name: 'getPhoto', rtype: 'promise' }] }],
      nativePromise: async (plugin, method, options) => {
        if (plugin !== 'Camera' || method !== 'getPhoto') throw new Error('Unexpected plugin')
        window.cameraSources.push(options.source)
        return { webPath: '/fixture-camera/mock.png', format: 'png' }
      },
    }
  })
  const save = await enter(page)
  await save.click()
  await page.getByText('平板新增记录需要拍照或选图。').waitFor()
  assert.equal(state.posts.length, 0)
  await page.getByRole('button', { name: '拍照', exact: true }).click()
  await page.getByAltText('待上传照片').waitFor()
  await save.click()
  await page.getByText('已保存：吃饭光盘 #1。').waitFor()
  await page.waitForFunction(() => document.querySelector('[data-testid=progress]').textContent === '1/2')
  await page.getByRole('button', { name: '从相册选择' }).click()
  await page.getByAltText('待上传照片').waitFor()
  await save.click()
  await page.getByText('已保存：吃饭光盘 #2。').waitFor()
  await page.waitForFunction(() => document.querySelector('[data-testid=progress]').textContent === '2/2')
  assert.deepEqual(await page.evaluate(() => window.cameraSources), ['CAMERA', 'PHOTOS'])
  assert.deepEqual(state.posts.map(record => record.get('ImageFile').name), ['meal.png', 'meal.png'])
  assert.deepEqual(state.errors, [])
})

test('模拟 Android 相机冷启动返回：恢复日期、照片且不自动保存', async t => {
  const { page, state } = await fixture(t)
  await page.addInitScript(() => {
    window.androidBridge = {}
    window.Capacitor = {
      PluginHeaders: [{ name: 'App', methods: [{ name: 'addListener', rtype: 'callback' }] }],
      nativeCallback: async (plugin, method, options, cb) => {
        if (plugin !== 'App' || method !== 'addListener' || options.eventName !== 'appRestoredResult') throw new Error('Unexpected listener')
        window.restoreCamera = cb
        return 'test-callback'
      },
    }
    localStorage.setItem('taye.meal.camera-draft.v1', JSON.stringify({ at: '2026-12-12T13:30', started: Date.now() }))
  })
  await signedInGoto(page, origin)
  await page.waitForFunction(() => typeof window.restoreCamera === 'function')
  await page.evaluate(() => window.restoreCamera({
    pluginId: 'Camera', methodName: 'getPhoto', success: true,
    data: { webPath: '/fixture-camera/mock.png', format: 'png' },
  }))
  await page.waitForURL('**/records')
  await page.getByAltText('待上传照片').waitFor()
  assert.equal(await page.getByLabel('时间（北京时间 UTC+8）').inputValue(), '2026-12-12T13:30')
  assert.equal(state.posts.length, 0)
  assert.equal(await page.evaluate(() => localStorage.getItem('taye.meal.camera-draft.v1')), null)
  assert.deepEqual(state.errors, [])
})

test('花费/惩罚模板按类型提交负数、支持备注和系统奖励只读', async t => {
  const seed = [{ id: 8, type: 'Reward', date: '2026-12-12T02:00:00.000Z', reason: '全勤奖励', starCount: 3, imagePath: null }]
  const { page, state } = await fixture(t, 'ok', seed)
  await enter(page)
  const system = page.getByRole('listitem', { name: '记录 #8' })
  await system.getByText('系统奖励，只读。').waitFor()
  assert.equal(await system.getByRole('button', { name: '编辑', exact: true }).count(), 0)
  assert.equal(await system.getByRole('button', { name: '删除', exact: true }).count(), 0)

  const type = page.getByLabel('记录类型')
  const template = page.getByLabel('常用原因')
  await type.selectOption('Spend')
  await template.selectOption('游戏时间')
  await page.getByLabel('备注').fill('周末兑换')
  await page.getByRole('button', { name: '保存记录', exact: true }).click()
  await page.getByText('已保存：游戏时间 #9。').waitFor()
  assert.equal(state.posts[0].get('Type'), 'Spend')
  assert.equal(state.posts[0].get('StarCount'), '-3')
  assert.equal(state.posts[0].get('Notes'), '周末兑换')

  await type.selectOption('Punish')
  await template.selectOption('没按时睡觉')
  await page.getByRole('button', { name: '保存记录', exact: true }).click()
  await page.getByText('已保存：没按时睡觉 #10。').waitFor()
  assert.equal(state.posts[1].get('Type'), 'Punish')
  assert.equal(state.posts[1].get('StarCount'), '-2')
  assert.deepEqual(state.errors, [])
})

test('编辑不换照片保留原图，确认后仅调用软删除端点', async t => {
  const seed = [{ id: 21, type: 'Gain', date: '2026-12-12T02:00:00.000Z', reason: '阅读', starCount: 2, notes: '旧备注', imagePath: 'star-images/mock.png' }]
  const { page, state } = await fixture(t, 'ok', seed)
  await enter(page)
  const row = page.getByRole('listitem', { name: '记录 #21' })
  await row.getByRole('button', { name: '查看照片' }).click()
  await page.getByAltText('记录大图').waitFor()
  await page.getByRole('button', { name: '关闭照片' }).click()
  await row.getByRole('button', { name: '编辑' }).click()
  await page.getByRole('heading', { name: '编辑记录 #21' }).waitFor()
  assert.equal(await page.getByLabel('备注').inputValue(), '旧备注')
  await page.getByLabel('备注').fill('新备注')
  await page.getByRole('button', { name: '保存修改' }).click()
  await page.getByText('已保存：阅读 #21。').waitFor()
  await row.getByText('新备注').waitFor()
  assert.equal(state.puts[0].id, 21)
  assert.equal(state.puts[0].form.get('ImageFile'), null)
  assert.equal(state.records[0].imagePath, 'star-images/mock.png')
  await row.getByRole('button', { name: '删除' }).click()
  await page.getByRole('alertdialog', { name: '确认删除记录' }).waitFor()
  assert.deepEqual(state.deletes, [])
  await page.getByRole('button', { name: '确认删除', exact: true }).click()
  await page.getByText('已删除记录 #21。').waitFor()
  await row.waitFor({ state: 'detached' })
  assert.deepEqual(state.deletes, [21])
  assert.deepEqual(state.errors, [])
})

test('北京日期、类型筛选、分页和快速切换时丢弃旧响应', async t => {
  const seed = Array.from({ length: 22 }, (_, i) => ({ id: i + 1, type: 'Gain', date: '2026-12-12T02:00:00.000Z', reason: '阅读 ' + (i + 1), starCount: 1, imagePath: null }))
  seed.push({ id: 30, type: 'Spend', date: '2026-12-12T02:00:00.000Z', reason: '游戏时间', starCount: -3, imagePath: null })
  seed.push({ id: 31, type: 'Punish', date: '2026-12-12T02:00:00.000Z', reason: '没按时睡觉', starCount: -2, imagePath: null })
  const { page, state } = await fixture(t, 'race', seed)
  await enter(page)
  const nav = page.getByRole('navigation', { name: '流水分页' })
  await nav.getByRole('button', { name: '下一页' }).click()
  await nav.getByText(/第 2 页/).waitFor()
  assert(state.filters.some(x => x.page === 2))
  await page.getByLabel('开始日期').fill('2026-12-12')
  await page.getByLabel('结束日期').fill('2026-12-12')
  const type = page.getByLabel('筛选类型')
  await type.selectOption('Spend')
  await type.selectOption('Punish')
  const row = page.getByRole('listitem', { name: '记录 #31' })
  await row.getByText(/没按时睡觉/).waitFor()
  await page.getByRole('listitem', { name: '记录 #30' }).waitFor({ state: 'detached' })
  assert(state.filters.some(x => x.start === '2026-12-11T16:00:00.000Z' && x.end === '2026-12-12T15:59:59.999Z' && x.type === 'Punish'))
  assert.deepEqual(state.errors, [])
})

test('编辑及软删除已经生效但写入响应失败，核对后不会重写', async t => {
  for (const mode of ['edit-lost', 'delete-lost']) {
    const seed = [{ id: 42, type: 'Gain', date: '2026-12-12T02:00:00.000Z', reason: '阅读', starCount: 2, imagePath: null }]
    const { page, state } = await fixture(t, mode, seed)
    await enter(page)
    const row = page.getByRole('listitem', { name: '记录 #42' })
    if (mode === 'edit-lost') {
      await row.getByRole('button', { name: '编辑' }).click()
      await page.getByRole('heading', { name: '编辑记录 #42' }).waitFor()
      await page.getByLabel('备注').fill('刚更新')
      await page.getByRole('button', { name: '保存修改' }).click()
      await page.getByRole('heading', { name: '保存结果待确认' }).waitFor()
      assert.equal(state.records[0].notes, '刚更新')
    } else {
      await row.getByRole('button', { name: '删除' }).click()
      await page.getByRole('button', { name: '确认删除', exact: true }).click()
      await page.getByRole('heading', { name: '删除结果待确认' }).waitFor()
      assert.equal(state.records.length, 0)
    }
    await page.getByRole('button', { name: '按记录日期核对' }).click()
    await page.getByText(/2026-12-12 全部流水/).waitFor()
    await page.getByRole('button', { name: '我核对已完成，不再提交' }).click()
    await page.getByText('已按你的核对结果关闭待确认记录，没有再次提交。').waitFor()
    assert.equal(state.posts.length, 0)
    assert.equal(state.puts.length + state.deletes.length, 1)
    assert.deepEqual(state.errors, [])
    await page.close()
  }
})

test('401 on write logs out without retry; sign-in preserves the pending-write reconciliation guard', async t => {
  const { page, state } = await fixture(t, 'auth-write')
  const save = await enter(page)
  await save.click()
  await page.getByText('登录已过期，请重新登录。').waitFor()
  assert.equal(state.posts.length, 1)
  assert.equal((await page.evaluate(() => JSON.parse(localStorage.getItem('taye.records.unknown.v1')))).action, 'create')
  await loginFixture(page)
  await page.getByRole('heading', { name: '保存结果待确认' }).waitFor()
  assert(await save.isDisabled())
  assert.equal(state.posts.length, 1)
  assert.deepEqual(state.errors, [])
})


test('Android 流水只能读取旧图和详情，核对旧版编辑不会重试，仍可带图新增', async t => {
  const seed = [{ id: 21, type: 'Gain', date: '2026-12-12T02:00:00.000Z', reason: '阅读', starCount: 2, notes: '旧备注', imagePath: 'star-images/mock.png' }]
  const { page, state } = await fixture(t, 'ok', seed, true)
  await page.addInitScript(() => {
    window.androidBridge = {}
    window.Capacitor = {
      PluginHeaders: [{ name: 'Camera', methods: [{ name: 'getPhoto', rtype: 'promise' }] }],
      nativePromise: async (plugin, method) => {
        if (plugin !== 'Camera' || method !== 'getPhoto') throw new Error('Unexpected plugin')
        return { webPath: '/fixture-camera/mock.png', format: 'png' }
      },
    }
    localStorage.setItem('taye.records.unknown.v1', JSON.stringify({
      action: 'edit', id: 21, at: '2026-12-12T10:00', reason: '阅读',
    }))
  })
  await signedInGoto(page, origin.replace('http:', 'https:') + '/records?edit=21')
  const row = page.getByRole('listitem', { name: '记录 #21' })
  await row.getByText('旧备注').waitFor()
  await page.getByText('已保存的记录和照片仅供查看，不能编辑或删除。').waitFor()
  assert.equal(await row.getByRole('button', { name: '编辑', exact: true }).count(), 0)
  assert.equal(await row.getByRole('button', { name: '删除', exact: true }).count(), 0)
  await row.getByRole('button', { name: '查看照片' }).click()
  await page.getByAltText('记录大图').evaluate(img => img.decode())
  await page.getByRole('button', { name: '关闭照片' }).click()
  await page.getByRole('button', { name: '按记录日期核对' }).click()
  await page.getByRole('button', { name: '我核对未完成，解锁表单' }).click()
  await page.getByText('已关闭旧版待确认操作，没有修改记录。').waitFor()
  assert.equal(await page.getByRole('heading', { name: '编辑记录 #21' }).count(), 0)
  await page.getByRole('button', { name: '吃饭光盘快捷填入' }).click()
  await page.getByRole('button', { name: '拍照', exact: true }).click()
  await page.getByAltText('待上传照片').waitFor()
  await page.getByRole('button', { name: '保存光盘记录' }).click()
  await page.getByText('已保存：吃饭光盘 #22。').waitFor()
  assert.equal(state.posts.length, 1)
  assert.equal(state.posts[0].get('ImageFile').name, 'meal.png')
  assert.deepEqual(state.records[0], seed[0])
  assert.deepEqual(state.puts, [])
  assert.deepEqual(state.deletes, [])
  assert.deepEqual(state.errors, [])
})

test('Android 升级不会恢复旧相机编辑草稿或把它当作新提交', async t => {
  const { page, state } = await fixture(t)
  await page.addInitScript(() => {
    window.androidBridge = {}
    window.Capacitor = {
      PluginHeaders: [{ name: 'App', methods: [{ name: 'addListener', rtype: 'callback' }] }],
      nativeCallback: async (plugin, method, options, cb) => {
        if (plugin !== 'App' || method !== 'addListener' || options.eventName !== 'appRestoredResult') throw new Error('Unexpected listener')
        window.restoreCamera = cb
        return 'test-callback'
      },
    }
    const at = '2026-12-12T13:30'
    localStorage.setItem('taye.meal.camera-draft.v1', JSON.stringify({
      at, started: Date.now(),
      draft: { at, editId: 21, type: 'Gain', magnitude: 3, reason: '不应恢复的记录', notes: '' },
    }))
  })
  await signedInGoto(page, origin + '/records')
  await page.waitForFunction(() => typeof window.restoreCamera === 'function')
  await page.evaluate(() => window.restoreCamera({
    pluginId: 'Camera', methodName: 'getPhoto', success: true,
    data: { webPath: '/fixture-camera/mock.png', format: 'png' },
  }))
  await page.getByRole('heading', { name: '新增记录' }).waitFor()
  assert.equal(await page.getByLabel('原因', { exact: true }).inputValue(), '吃饭光盘')
  assert.equal(await page.getByAltText('待上传照片').count(), 0)
  assert.equal(await page.evaluate(() => localStorage.getItem('taye.meal.camera-draft.v1')), null)
  assert.deepEqual(state.posts, [])
  assert.deepEqual(state.puts, [])
  assert.deepEqual(state.deletes, [])
  assert.deepEqual(state.errors, [])
})
