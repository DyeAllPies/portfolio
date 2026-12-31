// Smoke test against the composed stack: docker compose up -d --build gateway angular
// It posts the synthetic sample to the gateway, then drives the client on :8082.
import { readFileSync } from 'node:fs'
import { dirname, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'
import { request, test, expect, type APIRequestContext, type Page } from '@playwright/test'

const GATEWAY_URL = process.env.GATEWAY_URL ?? 'http://localhost:8080'
const SAMPLE = resolve(
  dirname(fileURLToPath(import.meta.url)),
  '../../gateway/samples/oru_r01_cbc_glucose.hl7',
)
const PATIENT_HASH = '#/patients/pat-SYNTHMRN-SYN000123'

let ctx: APIRequestContext

// By MRN: the full compose stack holds other TESTPATIENT rows.
const postedRow = (page: Page) => page.getByTestId('patient-row').filter({ hasText: 'SYN000123' })

test.beforeAll(async () => {
  ctx = await request.newContext()
  const sample = readFileSync(SAMPLE, 'utf8')
  // A second TESTPATIENT, so a row picked by family name alone would be ambiguous.
  const other = sample
    .replaceAll('SYN000123', 'SYN000007')
    .replaceAll('ALPHA', 'HOTEL')
    .replaceAll('MSG00001', 'MSG00002')
  // Ids are deterministic, so posting again is idempotent.
  for (const data of [sample, other]) {
    const res = await ctx.post(`${GATEWAY_URL}/hl7/oru`, {
      data,
      headers: { 'Content-Type': 'x-application/hl7-v2+er7' },
    })
    expect(res.ok()).toBe(true)
  }
})

test.afterAll(async () => {
  await ctx.dispose()
})

test.describe('smoke', () => {
  test('lists the posted patient', async ({ page }) => {
    await page.goto('/')
    await expect(postedRow(page)).toBeVisible()
  })

  test('flags abnormal results', async ({ page }) => {
    await page.goto('/')
    const row = postedRow(page)
    await row.getByRole('link', { name: 'Results' }).click()
    await expect(page).toHaveURL(new RegExp(`${PATIENT_HASH}$`))
    await expect(page.getByTestId('result-row')).toHaveCount(4)
    await expect(page.getByTestId('flag')).toHaveCount(2)
    // Which rows: hemoglobin (L) and platelets (H) are flagged; leukocytes and glucose (N) are not.
    const result = (name: string) => page.getByTestId('result-row').filter({ hasText: name })
    await expect(result('Hemoglobin').getByTestId('flag')).toHaveCount(1)
    await expect(result('Platelets').getByTestId('flag')).toHaveCount(1)
    await expect(result('Leukocytes').getByTestId('flag')).toHaveCount(0)
    await expect(result('Glucose').getByTestId('flag')).toHaveCount(0)
  })

  test('abnormal only narrows the results', async ({ page }) => {
    await page.goto(`/${PATIENT_HASH}`)
    await expect(page.getByTestId('result-row')).toHaveCount(4)
    await page.getByTestId('abnormal-only').check()
    await expect(page.getByTestId('result-row')).toHaveCount(2)
  })

  test('runs on the FHIR API alone', async ({ page }) => {
    const paths: string[] = []
    page.on('request', (req) => {
      if (['fetch', 'xhr'].includes(req.resourceType())) paths.push(new URL(req.url()).pathname)
    })
    await page.goto('/')
    await postedRow(page)
      .getByRole('link', { name: 'Results' }).click()
    await expect(page.getByTestId('result-row').first()).toBeVisible()
    expect(paths.length).toBeGreaterThan(0)
    expect(paths.every((p) => p.startsWith('/fhir/'))).toBe(true)
  })
})
