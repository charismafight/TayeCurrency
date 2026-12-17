import assert from 'node:assert/strict'
import { createServer } from 'node:http'
import { mkdir, readFile } from 'node:fs/promises'
import { extname, join, resolve, sep } from 'node:path'
import { after, before, test } from 'node:test'
import { chromium } from 'playwright'
import { fixtureAssetPath, expectAuthenticatedRequest, fulfillLogin, signedInGoto } from './auth-fixture.mjs'

const dist = resolve(process.env.TAYE_TEST_DIST || 'dist')
const screenshots = process.env.TAYE_UI_SCREENSHOT_DIR?.trim()
const mime = { '.html': 'text/html', '.js': 'text/javascript', '.css': 'text/css', '.svg': 'image/svg+xml' }
let server, browser, origin
before(async () => {
  server = createServer(async (request, response) => {
    try {
      const path = new URL(request.url, 'http://localhost').pathname
      const asset = resolve(dist, '.' + (extname(path) ? decodeURIComponent(fixtureAssetPath(path)) : '/index.html'))
      if (!asset.startsWith(dist + sep)) throw new Error('outside fixture')
      response.setHeader('Content-Type', mime[extname(asset)] || 'application/octet-stream')
      response.end(await readFile(asset))
    } catch { response.writeHead(404).end() }
  })
  await new Promise((done, fail) => server.once('error', fail).listen(0, '127.0.0.1', done))
  origin = 'http://127.0.0.1:' + server.address().port
  browser = await chromium.launch({ channel: process.env.TAYE_BROWSER_CHANNEL || 'msedge', headless: true })
  if (screenshots) await mkdir(resolve(screenshots), { recursive: true })
})
after(async () => {
  try { await browser?.close() } finally { server?.close() }
})

const date = Date.parse('2026-12-17T12:00:00+08:00')
const stats = { currentBalance: 138, totalSpend: 24, gameMinutes: 690, recentDays:
  [2, 0, 3, 0, 4, 6, 2].map((gain, i) => ({
    date: new Date(date - (6 - i) * 86_400_000).toISOString(), gain, spend: 0, net: gain,
  })) }
const profile = { starBalance: 138, levelNumber: 6, rank: '星航领队', nextRank: '守望先锋', expPercent: 64,
  weeklyEarned: 12, weeklySpent: 3, weeklyPunished: 1 }
const tasks = { date: '2026-12-17', bonusStars: 1, bonusEarned: false, tasks: [
  { id: 'clean_plate', name: '光盘行动', target: 2, current: 1, isCompleted: false },
  { id: 'reading', name: '阅读任务', target: 1, current: 1, isCompleted: true },
] }
const activity = [
  { id: 9, reason: '吃饭光盘', date: '2026-12-17T02:00:00Z', starCount: 2, imagePath: 'star-images/fixture.jpg' },
  { id: 8, reason: '专心阅读', date: '2026-12-16T09:30:00Z', starCount: 4 },
  { id: 7, reason: '兑换游戏时间', date: '2026-12-16T04:00:00Z', starCount: -3 },
]
const achievements = [
  { id: 'hidden', name: '不可见成就', isHidden: true, isUnlocked: true },
  { id: 'orbit', name: '连续打卡', isUnlocked: true, unlockedMilestoneIndex: 0, milestones: [{ title: '任务新星' }] },
  { id: 'home', name: '家务小帮手', isUnlocked: false, nextMilestoneCount: 10, currentCount: 4 },
]

async function fixtures(t, { android = true, width = 390, height = 844, reducedMotion = 'no-preference', partial = false } = {}) {
  const context = await browser.newContext({ serviceWorkers: 'block', viewport: { width, height }, reducedMotion })
  t.after(() => context.close())
  await context.addInitScript(({ date, android }) => {
    Date.now = () => date
    if (android) window.androidBridge = {}
  }, { date, android })
  const calls = new Map()
  const unexpected = []
  await context.route('**/*', async route => {
    const req = route.request()
    const url = new URL(req.url())
    if (url.origin !== origin) {
      unexpected.push(url.origin)
      return route.abort()
    }
    if (!url.pathname.toLowerCase().startsWith('/api/')) return route.continue()
    const path = url.pathname.toLowerCase()
    if (path === '/api/auth/login') return fulfillLogin(route)
    expectAuthenticatedRequest(route)
    calls.set(path, (calls.get(path) ?? 0) + 1)
    const ok = data => route.fulfill({ json: { success: true, data } })
    switch (path) {
      case '/api/dashboard/profile': return ok(profile)
      case '/api/dashboard/tasks': return ok(tasks)
      case '/api/starrecords/statistics': return partial ? route.fulfill({ status: 503 }) : ok(stats)
      case '/api/dashboard/activities':
        if (android) assert.equal(url.searchParams.get('pageSize'), '4')
        return ok({ items: partial ? [] : activity, totalCount: partial ? 0 : 3, page: 1, pageSize: 4 })
      case '/api/achievement': return ok(partial ? [] : achievements)
      case '/api/dashboard/crafting': return ok([])
      case '/api/starrecords/templates': return ok({ '吃饭光盘': 1 })
      case '/api/starrecords/paged': return ok({ items: activity, totalCount: 3 })
      default:
        unexpected.push(path)
        return route.fulfill({ status: 404 })
    }
  })
  const page = await context.newPage()
  await signedInGoto(page, origin + '/')
  return { page, calls, unexpected }
}

for (const viewport of [{ width: 390, height: 844, name: 'phone-portrait' }, { width: 1280, height: 800, name: 'pad-landscape' }]) {
  test('Android ' + viewport.name + ' shows actual dashboard values without layout overflow or duplicate calls', async t => {
    const { page, calls, unexpected } = await fixtures(t, viewport)
    await page.getByRole('heading', { name: '星际任务控制台' }).waitFor()
    await page.getByTestId('native-star-balance').getByText('138', { exact: true }).waitFor()
    await page.getByTestId('native-streak').getByText('近 7 日连续获星 3 天').waitFor()
    await page.getByRole('progressbar', { name: '光盘行动进度' }).waitFor()
    assert.equal(await page.getByRole('progressbar', { name: '光盘行动进度' }).getAttribute('value'), '1')
    assert.match(await page.getByTestId('native-week-chart').innerText(), /本周获得\s+\+12/)
    assert.match(await page.getByTestId('native-recent').innerText(), /兑换游戏时间/)
    assert.match(await page.getByTestId('native-achievements').innerText(), /任务新星/)
    assert.equal(await page.getByText('不可见成就').count(), 0)
    assert.equal(await page.locator('.hero-profile-wrapper').count(), 0)
    assert.equal(calls.size, 5)
    assert([...calls.values()].every(value => value === 1))
    assert.equal(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), true)
    const cta = page.getByRole('link', { name: '快速记一笔' })
    assert.equal(await cta.getAttribute('href'), '/records?new=1')
    assert((await cta.boundingBox()).height >= 44)
    assert.deepEqual(unexpected, [])
    if (screenshots) await page.screenshot({ path: join(resolve(screenshots), 'dashboard-' + viewport.name + '.png'), fullPage: true, animations: 'disabled' })
    await cta.focus()
    await page.keyboard.press('Enter')
    await page.waitForURL(url => url.pathname === '/records' && url.searchParams.get('new') === '1')
  })
}

test('Android partial error distinguishes stale/loading from empty; respects reduced motion', async t => {
  const { page } = await fixtures(t, { partial: true, width: 320, reducedMotion: 'reduce' })
  await page.getByText('暂时无法读取星轨进度。').waitFor()
  await page.getByText('暂时没有成就，继续探索吧。').waitFor()
  await page.getByText('还没有星币记录，下一笔就从这里开始。').waitFor()
  assert.equal(await page.getByTestId('native-streak').count(), 0)
  assert.equal(await page.locator('.mission .hero').evaluate(element => getComputedStyle(element).animationName), 'none')
  assert.equal(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), true)
})

test('ordinary Web uses classic dashboard, not native mission visual', async t => {
  const { page } = await fixtures(t, { android: false })
  await page.locator('.hero-profile-wrapper').waitFor()
  assert.equal(await page.getByTestId('native-command-center').count(), 0)
})
