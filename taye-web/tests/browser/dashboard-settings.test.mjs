import assert from 'node:assert/strict'
import { createServer } from 'node:http'
import { readFile } from 'node:fs/promises'
import { extname, resolve, sep } from 'node:path'
import { after, before, test } from 'node:test'
import { chromium } from 'playwright'
import { fixtureAssetPath, fulfillLogin, expectAuthenticatedRequest, signedInGoto } from './auth-fixture.mjs'

const dist = resolve(process.env.TAYE_TEST_DIST || 'dist')
const types = { '.html': 'text/html', '.js': 'text/javascript', '.css': 'text/css', '.svg': 'image/svg+xml' }
let server
let browser
let origin

before(async () => {
  server = createServer(async (req, res) => {
    try {
      const path = new URL(req.url, 'http://localhost').pathname
      const name = ['/', '/settings', '/achievements', '/records', '/login'].includes(path) ? '/index.html' : path
      const target = resolve(dist, '.' + decodeURIComponent(fixtureAssetPath(name)))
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

const player = {
  playerName: 'Taye', levelNumber: 7, totalStars: 1000, starBalance: 120, yesterdayBalance: 119,
  weeklyEarned: 12, weeklySpent: 3, weeklyPunished: 2, rank: '测试勇者', nextRank: '测试大师', expPercent: 40,
}
const sample = {
  id: 'reading', name: '阅读', icon: '📚', category: '学业', currentCount: 3,
  milestones: [{ count: 5, title: '书虫', bonus: 1 }], unlockedMilestoneIndex: -1,
  isUnlocked: false, isHidden: false, nextMilestoneTitle: '书虫', nextMilestoneCount: 5,
}
const achievementRows = [
  sample,
  ...Array.from({ length: 6 }, (_, i) => ({ ...sample, id: 'task-' + i, name: '生活成就-' + i, category: '生活' })),
  { ...sample, id: 'secret', name: '秘密测试成就', isHidden: true, category: '秘密分类' },
  {
    ...sample, id: 'champion', name: '冠军称号', currentCount: 6, unlockedMilestoneIndex: 0,
    isUnlocked: true, nextMilestoneTitle: null, nextMilestoneCount: null,
  },
]

async function fixtures(t, { achievements = achievementRows, failAchievementOnce = false, failStatisticsOnce = false } = {}) {
  const context = await browser.newContext({ serviceWorkers: 'block', viewport: { width: 850, height: 1200 } })
  t.after(() => context.close())
  const page = await context.newPage()
  const calls = new Map()
  const unexpected = []
  await context.route('**/*', async route => {
    const request = route.request()
    const url = new URL(request.url())
    if (url.origin !== origin) {
      unexpected.push('external request: ' + url.origin)
      return route.abort()
    }
    if (!url.pathname.startsWith('/api/')) return route.continue()
    const path = url.pathname.toLowerCase()
    if (path === '/api/auth/login') return fulfillLogin(route)
    expectAuthenticatedRequest(route)
    const seen = (calls.get(path) || 0) + 1
    calls.set(path, seen)
    if (request.method() !== 'GET' || url.searchParams.get('userId') !== 'Taye') {
      unexpected.push(request.method() + ' ' + path + ' ' + url.search)
      return route.fulfill({ status: 400 })
    }
    const ok = data => route.fulfill({ json: { success: true, data } })
    switch (path) {
      case '/api/dashboard/profile': return ok(player)
      case '/api/dashboard/tasks':
        return ok({ date: '2026-12-17', tasks: [], allCompleted: false, bonusStars: 1, bonusEarned: false })
      case '/api/dashboard/activities': return ok({ items: [], totalCount: 0, page: 1, pageSize: 20 })
      case '/api/dashboard/crafting': return ok([])
      case '/api/starrecords/statistics':
        if (failStatisticsOnce && seen === 1) return route.fulfill({ json: { success: false, data: {} } })
        return ok({ currentBalance: 120, totalSpend: 30, gameMinutes: 600 })
      case '/api/achievement':
        if (failAchievementOnce && seen === 1) return route.fulfill({ status: 503 })
        return ok(achievements)
      default:
        unexpected.push(request.method() + ' ' + path)
        return route.fulfill({ status: 404 })
    }
  })
  return { page, calls, unexpected }
}

test('dashboard shows server level, an actual local avatar, and statistics while refreshing without navigation', async t => {
  const { page, calls, unexpected } = await fixtures(t, { failStatisticsOnce: true })
  await signedInGoto(page, origin)
  await page.getByText('部分首页数据加载失败。').waitFor()
  assert.equal((await page.locator('.level-number').innerText()).trim(), '7')
  assert.match(await page.locator('.player-stats').first().innerText(), /本周 \+12/)
  await page.waitForFunction(() => document.querySelector('.avatar-image')?.naturalWidth > 0)
  assert.match(await page.locator('.avatar-image').getAttribute('src'), /\/avatar\/taye\.svg$/)
  await page.evaluate(() => { window.dashboardMarker = 42 })
  await page.getByRole('button', { name: '重试' }).click()
  await page.getByText('600 分钟').waitFor()
  const stats = await page.locator('.stats-strip').innerText()
  assert.match(stats, /120 星/)
  assert.match(stats, /30 星/)
  assert.equal(await page.evaluate(() => window.dashboardMarker), 42)
  assert.equal(calls.get('/api/dashboard/profile'), 2)
  assert.equal(await page.getByRole('link', { name: '快速记一笔' }).getAttribute('href'), '/records?new=1')
  assert.deepEqual(unexpected, [])
})

test('achievement preview caps at six, full list filters categories and never leaks hidden entries', async t => {
  const { page, unexpected } = await fixtures(t)
  await signedInGoto(page, origin)
  await page.getByRole('heading', { name: '阅读', exact: true }).waitFor()
  assert.equal(await page.locator('.achievement-card').count(), 6)
  await page.getByRole('link', { name: '查看全部成就' }).click()
  await page.getByRole('heading', { name: '冠军称号' }).waitFor()
  assert.equal(await page.locator('.achievement-card').count(), 8)
  assert.equal(await page.getByText('秘密测试成就').count(), 0)
  assert.equal(await page.getByRole('button', { name: '秘密分类' }).count(), 0)
  await page.getByRole('button', { name: '学业' }).click()
  assert.equal(await page.locator('.achievement-card').count(), 2)
  assert.equal(await page.getByText('🏆 已满级').count(), 1)
  await page.getByText('3 / 5').waitFor()
  await page.getByText('下一目标：书虫').waitFor()
  assert.deepEqual(unexpected, [])
})

test('achievement load errors can retry into an empty state', async t => {
  const { page, unexpected } = await fixtures(t, { achievements: [], failAchievementOnce: true })
  await signedInGoto(page, origin + '/achievements')
  await page.getByText('成就加载失败。').waitFor()
  await page.getByRole('button', { name: '重试' }).click()
  await page.getByText('暂无成就').waitFor()
  assert.deepEqual(unexpected, [])
})

test('settings clears only cache for current API and user; no network or write-journal deletion', async t => {
  const { page, calls, unexpected } = await fixtures(t)
  const removed = 'taye.cache:%2Fapi:Taye:read-cache'
  const kept = [
    'taye.cache:%2Fapi:DifferentUser:read-cache',
    'taye.cache:https%3A%2F%2Fother.invalid%2Fapi:Taye:read-cache',
    'taye.records.unknown.v1',
    'taye.meal.camera-draft.v1',
    'unrelated',
  ]
  await page.addInitScript(keys => keys.forEach(key => localStorage.setItem(key, 'fixture')), [removed, ...kept])
  await signedInGoto(page, origin + '/settings')
  await page.getByRole('heading', { name: '设置' }).waitFor()
  const settings = page.locator('.settings')
  assert.match(await settings.innerText(), /Taye/)
  assert.match(await settings.innerText(), /\/api/)
  assert.equal(await settings.locator('dd').count(), 3)
  assert.notEqual((await settings.locator('dd').nth(2).innerText()).trim(), '')
  await page.getByRole('button', { name: '清理本地缓存' }).click()
  await page.getByText('已清理本应用缓存。').waitFor()
  assert.equal(await page.evaluate(key => localStorage.getItem(key), removed), null)
  assert.deepEqual(await page.evaluate(keys => keys.map(key => localStorage.getItem(key)), kept), kept.map(() => 'fixture'))
  assert.equal(calls.size, 0)
  assert.deepEqual(unexpected, [])
})

test('reconnection re-reads the open dashboard and does not write', async t => {
  const { page, calls, unexpected } = await fixtures(t)
  await signedInGoto(page, origin)
  await page.getByText('600 分钟').waitFor()
  await page.getByText('阅读', { exact: true }).waitFor()
  await page.evaluate(() => window.dispatchEvent(new Event('offline')))
  await page.getByText('当前离线。', { exact: false }).waitFor()
  await page.evaluate(() => window.dispatchEvent(new Event('online')))
  await page.getByText('当前离线。', { exact: false }).waitFor({ state: 'hidden' })
  for (let i = 0; i < 50 && calls.get('/api/starrecords/statistics') !== 2; i++) {
    await new Promise(resolve => setTimeout(resolve, 20))
  }
  assert.equal(calls.get('/api/starrecords/statistics'), 2)
  assert.deepEqual(unexpected, [])
})
