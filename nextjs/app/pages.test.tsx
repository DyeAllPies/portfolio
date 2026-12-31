import { renderToStaticMarkup } from 'react-dom/server'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { alpha, bundle, json, results } from '../lib/sample'
import GatewayError from './error'
import Loading from './loading'
import NotFound from './patients/[id]/not-found'
import PatientList from './page'
import PatientResults from './patients/[id]/page'

const stubGateway = () =>
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: string) => {
      const { pathname, searchParams } = new URL(input)
      if (pathname === '/fhir/Patient') return json(bundle([alpha]))
      if (pathname === `/fhir/Patient/${alpha.id}`) return json(alpha)
      if (pathname === '/fhir/Observation')
        return json(bundle(searchParams.get('patient') === alpha.id ? results : []))
      return json({ resourceType: 'OperationOutcome' }, 404)
    }),
  )

const resultsPage = (id: string) => PatientResults({ params: Promise.resolve({ id }) })

afterEach(() => vi.unstubAllGlobals())

describe('pages', () => {
  it('lists the patients', async () => {
    stubGateway()
    const html = renderToStaticMarkup(await PatientList())
    expect(html).toContain('<td>TESTPATIENT</td><td>ALPHA</td><td>SYN000123</td>')
    expect(html).toContain(`href="/patients/${alpha.id}"`)
  })

  it('writes the flag in text', async () => {
    stubGateway()
    const html = renderToStaticMarkup(await resultsPage(alpha.id))
    const badges = [...html.matchAll(/<span data-testid="flag" class="badge">(.*?)<\/span>/g)]
    expect(badges.map((m) => m[1]!.replaceAll('<!-- -->', ''))).toEqual(['L abnormal', 'H abnormal'])
    expect(html.match(/data-testid="result-row"/g)).toHaveLength(4)
    expect(html.match(/class="abnormal"/g)).toHaveLength(2)
  })

  it('raises not found for an unknown patient', async () => {
    stubGateway()
    await expect(resultsPage('pat-nope')).rejects.toMatchObject({
      digest: 'NEXT_HTTP_ERROR_FALLBACK;404',
    })
  })

  it('states say what happened', () => {
    expect(renderToStaticMarkup(<Loading />)).toContain('role="status"')
    expect(renderToStaticMarkup(<GatewayError />)).toContain('role="alert"')
    expect(renderToStaticMarkup(<NotFound />)).toContain('<h2>Patient not found</h2>')
  })
})
