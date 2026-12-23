// User flows against the composed stack: docker compose up -d --build gateway web
// Error states are simulated by routing /graphql, so the compose gateway stays up.
import { readFileSync } from 'node:fs'
import { dirname, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'
import { request, test, expect, type APIRequestContext } from '@playwright/test'

const GATEWAY_URL = process.env.GATEWAY_URL ?? 'http://localhost:8080'
const SAMPLE = resolve(
  dirname(fileURLToPath(import.meta.url)),
  '../../gateway/samples/oru_r01_cbc_glucose.hl7',
)
const PATIENT_HASH = '#/patients/pat-SYNTHMRN-SYN000123'

let ctx: APIRequestContext

test.beforeAll(async () => {
  ctx = await request.newContext()
  // Ids are deterministic, so posting again is idempotent.
  const res = await ctx.post(`${GATEWAY_URL}/hl7/oru`, {
    data: readFileSync(SAMPLE),
    headers: { 'Content-Type': 'x-application/hl7-v2+er7' },
  })
  expect(res.ok()).toBe(true)
})

test.afterAll(async () => {
  await ctx.dispose()
})

test.describe('flows', () => {
  test('filters the list by family name', async ({ page }) => {
    await page.goto('/')
    await page.getByTestId('family-filter').fill('TESTPATIENT')
    await expect(page.getByTestId('patient-row').filter({ hasText: 'TESTPATIENT' })).toBeVisible()
    await page.getByTestId('family-filter').fill('NOSUCHFAMILY')
    await expect(page.getByText('No patients found.')).toBeVisible()
    await expect(page.getByTestId('patient-row')).toHaveCount(0)
  })

  test('goes back from results to the list', async ({ page }) => {
    await page.goto(`/${PATIENT_HASH}`)
    await page.getByRole('link', { name: 'Back to patients' }).click()
    await expect(page).toHaveURL(/\/#\/$/)
    await expect(page.getByTestId('patient-row').filter({ hasText: 'TESTPATIENT' })).toBeVisible()
  })

  test('unchecking abnormal only restores every result', async ({ page }) => {
    await page.goto(`/${PATIENT_HASH}`)
    await expect(page.getByTestId('result-row')).toHaveCount(4)
    await page.getByTestId('abnormal-only').check()
    await expect(page.getByTestId('result-row')).toHaveCount(2)
    await page.getByTestId('abnormal-only').uncheck()
    await expect(page.getByTestId('result-row')).toHaveCount(4)
  })

  test('shows an alert when the gateway answers 502', async ({ page }) => {
    await page.route('**/graphql', (route) => route.fulfill({ status: 502, body: '' }))
    await page.goto('/')
    await expect(page.getByRole('alert')).toHaveText('HTTP 502')
  })

  test('shows an alert when the gateway is unreachable on the results page', async ({ page }) => {
    await page.route('**/graphql', (route) => route.abort())
    await page.goto(`/${PATIENT_HASH}`)
    await expect(page.getByRole('alert')).toBeVisible()
    await expect(page.getByTestId('result-row')).toHaveCount(0)
  })

  test('shows the GraphQL error message', async ({ page }) => {
    await page.route('**/graphql', (route) =>
      route.fulfill({
        status: 200,
        contentType: 'application/json',
        body: '{"errors":[{"message":"boom"}]}',
      }),
    )
    await page.goto('/')
    await expect(page.getByRole('alert')).toHaveText('boom')
  })

  test('says patient not found for an unknown id', async ({ page }) => {
    await page.goto('/#/patients/pat-NOPE')
    await expect(page.getByText('Patient not found')).toBeVisible()
  })
})
