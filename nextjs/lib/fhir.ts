// Server only: the server components read the gateway, the browser never does,
// so no client component imports this module.

/** Minimal FHIR R4 subset the gateway serves. */
interface Bundle<T> {
  entry?: { resource: T }[]
}

interface FhirPatient {
  id: string
  identifier?: { system?: string; value?: string }[]
  name?: { family?: string; given?: string[] }[]
  birthDate?: string
  gender?: string
}

interface FhirCoding {
  code?: string
  display?: string
}

interface FhirObservation {
  id: string
  status: string
  code: { coding?: FhirCoding[]; text?: string }
  valueQuantity?: { value?: number; unit?: string }
  valueString?: string
  valueCodeableConcept?: { coding?: FhirCoding[] }
  referenceRange?: { text?: string }[]
  interpretation?: { coding?: FhirCoding[] }[]
  effectiveDateTime?: string
}

export interface PatientRow {
  id: string
  mrn: string
  family: string
  given: string
  birthDate: string
  gender: string
}

export interface ResultRow {
  id: string
  code: string
  display: string
  value: string
  unit: string
  range: string
  status: string
  effective: string | null
  flag: string | null
  abnormal: boolean
}

/** Read on each call: the value is set on the running container, not at build. */
export const gatewayUrl = (): string =>
  (process.env.GATEWAY_URL || 'http://localhost:8080').replace(/\/+$/, '')

export const isAbnormal = (flag: string | null): boolean => flag !== null && flag !== 'N'

const patientRow = (p: FhirPatient): PatientRow => {
  const name = p.name?.[0]
  return {
    id: p.id,
    mrn: p.identifier?.[0]?.value ?? '',
    family: name?.family ?? '',
    given: (name?.given ?? []).join(' '),
    birthDate: p.birthDate ?? '',
    gender: p.gender ?? '',
  }
}

const observationRow = (o: FhirObservation): ResultRow => {
  const coding = o.code.coding?.[0]
  const q = o.valueQuantity
  const concept = o.valueCodeableConcept?.coding?.[0]
  const value = q?.value ?? o.valueString ?? concept?.display ?? concept?.code ?? ''
  const flag = o.interpretation?.[0]?.coding?.[0]?.code ?? null
  return {
    id: o.id,
    code: coding?.code ?? '',
    display: coding?.display ?? o.code.text ?? '',
    value: String(value),
    unit: q?.unit ?? '',
    range: o.referenceRange?.[0]?.text ?? '',
    status: o.status,
    effective: o.effectiveDateTime ?? null,
    flag,
    abnormal: isAbnormal(flag),
  }
}

/** Returns null only for a 404 the caller allows; any other non-OK status throws. */
async function get<T>(path: string, allowNotFound = false): Promise<T | null> {
  const res = await fetch(`${gatewayUrl()}${path}`, {
    cache: 'no-store',
    signal: AbortSignal.timeout(10000),
  })
  if (allowNotFound && res.status === 404) return null
  if (!res.ok) throw new Error(`The gateway answered ${res.status} for ${path}`)
  return (await res.json()) as T
}

export async function listPatients(): Promise<PatientRow[]> {
  const bundle = await get<Bundle<FhirPatient>>('/fhir/Patient')
  return (bundle?.entry ?? []).map((e) => patientRow(e.resource))
}

export async function getPatient(id: string): Promise<PatientRow | null> {
  // encodeURIComponent leaves "." and "..", which the URL parser would resolve.
  if (id === '.' || id === '..' || !/^[A-Za-z0-9._-]+$/.test(id)) return null
  const patient = await get<FhirPatient>(`/fhir/Patient/${encodeURIComponent(id)}`, true)
  return patient && patientRow(patient)
}

export async function listResults(patientId: string): Promise<ResultRow[]> {
  const bundle = await get<Bundle<FhirObservation>>(
    `/fhir/Observation?patient=${encodeURIComponent(patientId)}`,
  )
  return (bundle?.entry ?? [])
    .map((e) => observationRow(e.resource))
    .sort(
      (a, b) =>
        (b.effective ?? '').localeCompare(a.effective ?? '') || a.display.localeCompare(b.display),
    )
}
