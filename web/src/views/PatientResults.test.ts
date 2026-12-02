import { afterEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount, RouterLinkStub } from '@vue/test-utils'
import PatientResults from './PatientResults.vue'

// All fixtures are synthetic (TESTPATIENT, ALPHA, SYN000123).
const ID = 'pat-SYNTHMRN-SYN000123'
const alpha = { id: ID, mrn: 'SYN000123', family: 'TESTPATIENT', given: 'ALPHA', birthDate: '1980-01-01', gender: 'female' }
const obs = (id: string, display: string, value: string, flag: string | null, abnormal: boolean) => ({
  id, patientId: ID, code: '718-7', display, value, unit: 'g/dL', referenceRange: '12-16', status: 'final',
  effective: '2026-01-01T00:00:00Z', flag, abnormal,
})
const low = obs('o1', 'Hemoglobin', '9.1', 'L', true)
const normal = obs('o2', 'Glucose', '90', 'N', false)

const ok = (data: unknown) => ({ ok: true, status: 200, json: async () => ({ data }) })
const conn = (nodes: unknown[]) => ({ observations: { totalCount: nodes.length, pageInfo: { hasNextPage: false, endCursor: null }, nodes } })

// Route by query text so the order of the two parallel requests does not matter.
function stub(patient: unknown, ...obsPages: unknown[][]) {
  const pages = [...obsPages]
  const fn = vi.fn(async (_url: string, init: { body: string }) => {
    const { query } = JSON.parse(init.body)
    if (query.includes('patient(id')) return ok({ patient })
    return ok(conn(pages.length > 1 ? pages.shift()! : pages[0]))
  })
  vi.stubGlobal('fetch', fn)
  return fn
}

const obsCalls = (fn: ReturnType<typeof vi.fn>) =>
  fn.mock.calls.map((c) => JSON.parse(c[1].body)).filter((b) => b.query.includes('observations(')).map((b) => b.variables)

function mountResults() {
  return mount(PatientResults, { props: { id: ID }, global: { stubs: { RouterLink: RouterLinkStub } } })
}

afterEach(() => vi.unstubAllGlobals())

describe('PatientResults', () => {
  it('flags abnormal rows', async () => {
    stub(alpha, [low, normal])
    const w = mountResults()
    await flushPromises()
    expect(w.text()).toContain('ALPHA TESTPATIENT')
    const rows = w.findAll('[data-testid="result-row"]')
    expect(rows).toHaveLength(2)
    expect(rows[0].classes()).toContain('abnormal')
    const badge = rows[0].find('[data-testid="flag"]')
    expect(badge.text()).toMatch(/^L\b/)
    expect(badge.text()).toContain('abnormal')
    expect(rows[1].classes()).not.toContain('abnormal')
    expect(rows[1].find('[data-testid="flag"]').exists()).toBe(false)
  })

  it('abnormal-only toggle re-queries', async () => {
    const fn = stub(alpha, [low, normal], [low])
    const w = mountResults()
    await flushPromises()
    expect(obsCalls(fn)[0].abnormalOnly).toBe(false)
    await w.find('[data-testid="abnormal-only"]').setValue(true)
    await flushPromises()
    const calls = obsCalls(fn)
    expect(calls[calls.length - 1]).toMatchObject({ patientId: ID, abnormalOnly: true })
    expect(w.findAll('[data-testid="result-row"]')).toHaveLength(1)
  })

  it('load more appends the next page using endCursor and shows the total', async () => {
    const pageOf = (nodes: unknown[], hasNextPage: boolean, endCursor: string | null) => ({
      observations: { totalCount: 3, pageInfo: { hasNextPage, endCursor }, nodes },
    })
    const third = obs('o3', 'Platelets', '250', 'N', false)
    const bodies = [pageOf([low, normal], true, 'c2'), pageOf([third], false, null)]
    const fn = vi.fn(async (_url: string, init: { body: string }) => {
      const { query } = JSON.parse(init.body)
      if (query.includes('patient(id')) return ok({ patient: alpha })
      return ok(bodies.shift())
    })
    vi.stubGlobal('fetch', fn)
    const w = mountResults()
    await flushPromises()
    expect(w.text()).toContain('Total: 3')
    expect(w.findAll('[data-testid="result-row"]')).toHaveLength(2)
    await w.find('button').trigger('click')
    await flushPromises()
    const calls = obsCalls(fn)
    expect(calls[calls.length - 1].after).toBe('c2')
    expect(w.findAll('[data-testid="result-row"]')).toHaveLength(3)
    expect(w.find('button').exists()).toBe(false)
  })

  // A stub whose next-page observations request (after set) stays pending until released.
  function stubHeldNextPage() {
    const third = obs('o3', 'Platelets', '250', 'N', false)
    const pageOf = (nodes: unknown[], hasNextPage: boolean, endCursor: string | null) => ({
      observations: { totalCount: 3, pageInfo: { hasNextPage, endCursor }, nodes },
    })
    let release: () => void = () => {}
    const held = new Promise<void>((r) => (release = r))
    const fn = vi.fn(async (_url: string, init: { body: string }) => {
      const { query, variables } = JSON.parse(init.body)
      if (query.includes('patient(id')) return ok({ patient: alpha })
      if (variables.after) {
        await held
        return ok(pageOf([third], false, null))
      }
      return ok(pageOf([low, normal], true, 'c2'))
    })
    vi.stubGlobal('fetch', fn)
    return { fn, release }
  }

  it('load more ignores a second click while the next page is pending', async () => {
    const { fn, release } = stubHeldNextPage()
    const w = mountResults()
    await flushPromises()
    await w.find('button').trigger('click')
    await w.find('button').trigger('click')
    expect(obsCalls(fn).filter((v) => v.after === 'c2')).toHaveLength(1)
    release()
    await flushPromises()
    expect(w.findAll('[data-testid="result-row"]')).toHaveLength(3)
  })

  it('a patient change while load more is pending leaves load more enabled', async () => {
    const { release } = stubHeldNextPage()
    const w = mountResults()
    await flushPromises()
    await w.find('button').trigger('click')
    await w.setProps({ id: 'pat-SYNTHMRN-SYN000124' })
    release()
    await flushPromises()
    const button = w.find('button')
    expect(button.exists()).toBe(true)
    expect(button.attributes('disabled')).toBeUndefined()
  })

  it('shows not found', async () => {
    stub(null, [])
    const w = mountResults()
    await flushPromises()
    expect(w.text()).toContain('Patient not found')
  })
})
