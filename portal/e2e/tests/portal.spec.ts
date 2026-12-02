// Passkey end-to-end test against the composed stack:
//   docker compose up -d --build gateway portal-api portal-web
// It posts the synthetic sample to the gateway, then drives the portal on :8083 with a
// virtual WebAuthn authenticator per user.
import { readFileSync } from 'node:fs'
import { dirname, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'
import {
  expect,
  request,
  test,
  type Browser,
  type BrowserContext,
  type Page,
} from '@playwright/test'

const GATEWAY_URL = process.env.GATEWAY_URL ?? 'http://localhost:8080'
const ENROL_CODE = process.env.PORTAL_ENROL_CODE ?? 'synthetic-demo-code'
const SAMPLE = resolve(
  dirname(fileURLToPath(import.meta.url)),
  '../../../gateway/samples/oru_r01_cbc_glucose.hl7',
)
const ALPHA_PATIENT = 'pat-SYNTHMRN-SYN000123'
const BETA_PATIENT = 'pat-SYNTHMRN-SYN000456'

let contexts: BrowserContext[] = []

test.beforeAll(async () => {
  const ctx = await request.newContext()
  // Ids are deterministic, so posting again is idempotent.
  const res = await ctx.post(`${GATEWAY_URL}/hl7/oru`, {
    data: readFileSync(SAMPLE),
    headers: { 'Content-Type': 'x-application/hl7-v2+er7' },
  })
  expect(res.ok()).toBe(true)
  await ctx.dispose()
})

// Reseeds the users and clears passkeys, consents, sessions and the audit log.
test.beforeEach(async ({ request: api }) => {
  const res = await api.post('/api/test/reset')
  expect(res.status()).toBe(204)
})

test.afterEach(async () => {
  await Promise.all(contexts.map((c) => c.close()))
  contexts = []
})

// One browser context per user, each with its own virtual authenticator: sign-in is
// usernameless, so two resident credentials for one origin would raise an account chooser.
async function persona(browser: Browser): Promise<Page> {
  const context = await browser.newContext()
  contexts.push(context)
  const page = await context.newPage()
  const cdp = await context.newCDPSession(page)
  await cdp.send('WebAuthn.enable')
  await cdp.send('WebAuthn.addVirtualAuthenticator', {
    options: {
      protocol: 'ctap2',
      transport: 'internal',
      hasResidentKey: true,
      hasUserVerification: true,
      isUserVerified: true,
      automaticPresenceSimulation: true,
    },
  })
  return page
}

// Enrolment starts a session, so the role's landing view appears.
async function enrol(page: Page, username: string): Promise<void> {
  await page.goto('/')
  await page.getByLabel('Username').fill(username)
  await page.getByLabel('Enrolment code').fill(ENROL_CODE)
  await page.getByRole('button', { name: 'Create passkey' }).click()
}

const row = (page: Page, name: RegExp) => page.getByRole('row', { name })

test('a patient enrols a passkey, signs out, signs back in and sees only their own results', async ({ browser }) => {
  const page = await persona(browser)
  await enrol(page, 'alpha')
  await expect(page.getByRole('heading', { name: 'My results' })).toBeVisible()
  await expect(row(page, /Hemoglobin/)).toContainText('Low')
  await expect(row(page, /Platelets/)).toContainText('High')

  await page.getByRole('button', { name: 'Sign out' }).click()
  await expect(page.getByRole('heading', { name: 'Sign in' })).toBeVisible()
  await page.getByRole('button', { name: 'Sign in with a passkey' }).click()
  await expect(page.getByRole('heading', { name: 'My results' })).toBeVisible()
  await expect(row(page, /Hemoglobin/)).toBeVisible()
})

test("a patient never sees another patient's results", async ({ browser }) => {
  const page = await persona(browser)
  await enrol(page, 'beta')
  await expect(page.getByText('No results yet.')).toBeVisible()
  await expect(page.getByText(/Hemoglobin/)).toHaveCount(0)

  // A patient is not a clinician.
  const other = await page.request.get(`/api/patients/${ALPHA_PATIENT}/results`)
  expect(other.status()).toBe(403)
  const mine = await page.request.get('/api/results')
  const body = await mine.json()
  expect(body.patientId).toBe(BETA_PATIENT)
  expect(body.results).toHaveLength(0)
})

test("revoking consent removes a clinician's access", async ({ browser }) => {
  const patient = await persona(browser)
  await enrol(patient, 'alpha')
  await patient.getByRole('button', { name: 'Grant access to Dr. Silva (synthetic)' }).click()
  await expect(patient.getByText(/^Access granted/)).toBeVisible()

  const clinician = await persona(browser)
  await enrol(clinician, 'drsilva')
  await expect(clinician.getByRole('heading', { name: 'My patients' })).toBeVisible()
  await clinician.getByRole('button', { name: 'Alpha Synthetic' }).click()
  await expect(clinician.getByRole('heading', { name: 'Results for Alpha Synthetic' })).toBeVisible()
  await expect(row(clinician, /Hemoglobin/)).toBeVisible()
  expect((await clinician.request.get(`/api/patients/${ALPHA_PATIENT}/results`)).status()).toBe(200)

  await patient.getByRole('button', { name: 'Revoke access to Dr. Silva (synthetic)' }).click()
  // Exact: the audit section can read "No access recorded yet.".
  await expect(patient.getByText('No access', { exact: true })).toBeVisible()

  expect((await clinician.request.get(`/api/patients/${ALPHA_PATIENT}/results`)).status()).toBe(403)
  await clinician.getByRole('button', { name: 'Alpha Synthetic' }).click()
  await expect(clinician.getByRole('alert')).toContainText('Access withdrawn')
  await clinician.reload()
  await expect(clinician.getByText('No patients have shared their results with you.')).toBeVisible()
})
