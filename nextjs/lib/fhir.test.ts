import { afterEach, describe, expect, it, vi } from 'vitest'
import { getPatient, isAbnormal, listPatients, listResults } from './fhir'
import { alpha, bundle, json, results } from './sample'

const stub = (body: unknown, status = 200) => {
  const fetch = vi.fn(async (_url: string, _init?: RequestInit) => json(body, status))
  vi.stubGlobal('fetch', fetch)
  return fetch
}

afterEach(() => {
  vi.unstubAllGlobals()
  vi.unstubAllEnvs()
})

describe('fhir', () => {
  it('marks only non-N interpretations abnormal', () => {
    expect(['L', 'H', 'N', null].map(isAbnormal)).toEqual([true, true, false, false])
  })

  it('orders results newest first', async () => {
    stub(bundle(results))
    const rows = await listResults(alpha.id)
    expect(rows.map((r) => r.display)).toEqual(['Glucose', 'Hemoglobin', 'Leukocytes', 'Platelets'])
  })

  it('sends the patient id as the patient query parameter', async () => {
    const fetch = stub(bundle([]))
    await listResults('a b&c')
    const url = new URL(fetch.mock.calls[0]![0])
    expect(url.pathname).toBe('/fhir/Observation')
    expect([...url.searchParams]).toEqual([['patient', 'a b&c']])
  })

  it('reads the gateway URL at call time', async () => {
    vi.stubEnv('GATEWAY_URL', 'http://gateway.test:9999//')
    const fetch = stub(bundle([alpha]))
    await listPatients()
    expect(fetch.mock.calls[0]![0]).toBe('http://gateway.test:9999/fhir/Patient')
    expect(fetch.mock.calls[0]![1]?.cache).toBe('no-store')
  })

  it('returns null for an unknown patient', async () => {
    stub({ resourceType: 'OperationOutcome' }, 404)
    await expect(getPatient('pat-nope')).resolves.toBeNull()
  })

  it('does not fetch an id that would change the path', async () => {
    const fetch = stub(alpha)
    for (const id of ['.', '..', 'a/b', '%2e%2e', '']) await expect(getPatient(id)).resolves.toBeNull()
    expect(fetch).not.toHaveBeenCalled()
  })

  it('throws on a gateway error', async () => {
    stub({}, 502)
    await expect(listPatients()).rejects.toThrow('502')
  })
})
