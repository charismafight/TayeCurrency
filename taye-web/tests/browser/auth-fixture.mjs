import assert from 'node:assert/strict'

export const fixtureUsername = 'demo-family-account'
export const fixturePassword = 'fixture-password-not-a-real-secret'
export const fixtureToken = 'fixture-access-token'

export function fulfillLogin(route, expiresIn = 1800) {
  assert.equal(route.request().method(), 'POST')
  assert.deepEqual(route.request().postDataJSON(), { username: fixtureUsername, password: fixturePassword })
  assert.equal(route.request().headers().authorization, undefined)
  return route.fulfill({ json: { tokenType: 'Bearer', accessToken: fixtureToken, expiresIn, refreshToken: 'ignored-fixture' } })
}

export function expectAuthenticatedRequest(route) {
  assert.equal(route.request().headers().authorization, 'Bearer ' + fixtureToken)
}

export async function loginFixture(page) {
  await page.getByLabel('账号', { exact: true }).fill(fixtureUsername)
  await page.getByLabel('密码', { exact: true }).fill(fixturePassword)
  await page.getByRole('button', { name: '登录', exact: true }).click()
  await page.getByRole('button', { name: '退出登录' }).waitFor()
}

export async function signedInGoto(page, url) {
  await page.goto(url)
  await loginFixture(page)
}

/** Serve the exact candidate dist from its production immutable asset prefix. */
export function fixtureAssetPath(path) {
  const release = process.env.VITE_RELEASE_SHA
  const prefix = release && /^[0-9a-f]{40}$/.test(release) ? '/_taye_release/' + release : ''
  return prefix && path.startsWith(prefix + '/') ? path.slice(prefix.length) : path
}
