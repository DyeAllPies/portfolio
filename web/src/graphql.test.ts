import { afterEach, describe, expect, it, vi } from 'vitest'
import { gql } from './graphql'

// All fixtures are synthetic (TESTPATIENT, ALPHA, SYN000123).
function respond(body: unknown, status = 200) {
  return vi.fn().mockResolvedValue({
    ok: status >= 200 && status < 300,
    status,
    json: async () => body,
  })
}

afterEach(() => vi.unstubAllGlobals())

describe('gql', () => {
  it('posts the query and variables as JSON to /graphql and returns data', async () => {
    const fetchMock = respond({ data: { patient: { mrn: 'SYN000123' } } })
    vi.stubGlobal('fetch', fetchMock)
    const data = await gql<{ patient: { mrn: string } }>('query($id: ID!) { patient(id: $id) { mrn } }', {
      id: 'pat-SYNTHMRN-SYN000123',
    })
    expect(data.patient.mrn).toBe('SYN000123')
    const [url, init] = fetchMock.mock.calls[0]
    expect(url).toBe('/graphql')
    expect(init.method).toBe('POST')
    const body = JSON.parse(init.body)
    expect(body.query).toContain('patient(id: $id)')
    expect(body.variables).toEqual({ id: 'pat-SYNTHMRN-SYN000123' })
  })

  it('throws the first GraphQL error message', async () => {
    vi.stubGlobal('fetch', respond({ data: null, errors: [{ message: 'first boom' }, { message: 'second' }] }))
    await expect(gql('{ x }')).rejects.toThrow('first boom')
  })

  it('throws on a non-2xx status', async () => {
    vi.stubGlobal('fetch', respond({}, 500))
    await expect(gql('{ x }')).rejects.toThrow('HTTP 500')
  })
})
