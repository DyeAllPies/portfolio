import { afterEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount, RouterLinkStub } from '@vue/test-utils'
import PatientList from './PatientList.vue'

// All fixtures are synthetic (TESTPATIENT, ALPHA, SYN000123).
const alpha = { id: 'pat-SYNTHMRN-SYN000123', mrn: 'SYN000123', family: 'TESTPATIENT', given: 'ALPHA', birthDate: '1980-01-01', gender: 'female' }
const other = { id: 'pat-SYNTHMRN-SYN000124', mrn: 'SYN000124', family: 'OTHER', given: 'BETA', birthDate: null, gender: 'male' }

function page(nodes: unknown[], totalCount: number, hasNextPage = false, endCursor: string | null = null) {
  return { data: { patients: { totalCount, pageInfo: { hasNextPage, endCursor }, nodes } } }
}

function stub(...bodies: unknown[]) {
  const fn = vi.fn()
  for (const b of bodies) fn.mockResolvedValueOnce({ ok: true, status: 200, json: async () => b })
  vi.stubGlobal('fetch', fn)
  return fn
}

const variablesOf = (fn: ReturnType<typeof vi.fn>, call: number) => JSON.parse(fn.mock.calls[call][1].body).variables

function mountList() {
  return mount(PatientList, { global: { stubs: { RouterLink: RouterLinkStub } } })
}

afterEach(() => vi.unstubAllGlobals())

describe('PatientList', () => {
  it('renders one row per patient and the total', async () => {
    stub(page([alpha, other], 2))
    const w = mountList()
    await flushPromises()
    expect(w.findAll('[data-testid="patient-row"]')).toHaveLength(2)
    expect(w.text()).toContain('Total: 2')
    expect(w.text()).toContain('TESTPATIENT')
  })

  it('load more appends the next page using endCursor', async () => {
    const fn = stub(page([alpha], 2, true, 'c1'), page([other], 2, false, null))
    const w = mountList()
    await flushPromises()
    expect(w.findAll('[data-testid="patient-row"]')).toHaveLength(1)
    await w.find('button').trigger('click')
    await flushPromises()
    expect(variablesOf(fn, 1).after).toBe('c1')
    expect(w.findAll('[data-testid="patient-row"]')).toHaveLength(2)
    expect(w.find('button').exists()).toBe(false)
  })

  it('passes the family filter', async () => {
    const fn = stub(page([alpha, other], 2), page([other], 1))
    const w = mountList()
    await flushPromises()
    await w.find('[data-testid="family-filter"]').setValue('oth')
    await flushPromises()
    expect(variablesOf(fn, 1).family).toBe('oth')
    expect(w.findAll('[data-testid="patient-row"]')).toHaveLength(1)
  })

  it('shows an error alert', async () => {
    stub({ data: null, errors: [{ message: 'gateway down' }] })
    const w = mountList()
    await flushPromises()
    expect(w.find('[role="alert"]').text()).toBe('gateway down')
  })
})
