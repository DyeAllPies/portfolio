import { readFileSync } from 'node:fs'
import { dirname, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'
import { test, expect, type Page } from '@playwright/test'

const SAMPLE = resolve(dirname(fileURLToPath(import.meta.url)), '../../../gateway/samples/oru_r01_cbc_glucose.hl7')
// A textarea turns every line break into \n, so the message is joined that way.
const lines = (t: string) => t.trim().split(/\r\n|\r|\n/).join('\n')
const GOOD = lines(readFileSync(SAMPLE, 'utf8'))
const BAD = GOOD.replace('SYN000123^^^SYNTHMRN^MR', '')   // no patient identifier

// Records each POST to /upload and answers it, so no gateway is needed.
async function trackPosts(page: Page) {
  const posts: string[] = []
  await page.route('**/upload', (route) => {
    if (route.request().method() !== 'POST') return route.continue()
    posts.push(route.request().postData() ?? '')
    return route.fulfill({ status: 200, contentType: 'text/html', body: '<p>posted</p>' })
  })
  return posts
}

// The check attaches after the module has loaded: wait for the .wasm, then for the network to settle.
async function openSendPage(page: Page) {
  const wasm = page.waitForResponse((r) => r.url().endsWith('/wasm/hl7_validator_bg.wasm'))
  await page.goto('/upload')
  await wasm
  await page.waitForLoadState('networkidle')
}

test("a rejected message lists the validator's errors and is not posted", async ({ page }) => {
  const posts = await trackPosts(page)
  await openSendPage(page)
  await page.locator('textarea[name="message"]').fill(BAD)
  await page.getByRole('button', { name: 'Send' }).click()
  const box = page.locator('#hl7-precheck')
  await expect(box).toBeVisible()
  await expect(box).toContainText('The browser check found 1 problem. Nothing was sent.')
  await expect(box.locator('li')).toHaveText('PID-3: A patient identifier is required.')
  expect(posts).toHaveLength(0)
  await expect(page).toHaveURL(/\/upload$/)
})

test('a message the validator accepts is posted', async ({ page }) => {
  const posts = await trackPosts(page)
  await openSendPage(page)
  await page.locator('textarea[name="message"]').fill(GOOD)
  await page.getByRole('button', { name: 'Send' }).click()
  await expect.poll(() => posts.length).toBe(1)
  expect(posts[0]).toContain('message=MSH')
})

test('the panel serves the WebAssembly files', async ({ request }) => {
  expect((await request.get('/wasm/hl7_validator.js')).ok()).toBe(true)
  expect((await request.get('/wasm/hl7_validator_bg.wasm')).ok()).toBe(true)
})
