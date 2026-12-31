// Synthetic test data: the gateway's sample patient and four results.
const PATIENT_ID = 'pat-SYNTHMRN-SYN000123'

export const alpha = {
  id: PATIENT_ID,
  identifier: [{ system: 'SYNTHMRN', value: 'SYN000123' }],
  name: [{ family: 'TESTPATIENT', given: ['ALPHA'] }],
  birthDate: '1985-04-12',
  gender: 'female',
}

const obs = (
  id: string,
  code: string,
  display: string,
  value: number,
  unit: string,
  range: string,
  flag: string,
  effective: string,
) => ({
  id,
  status: 'final',
  code: { coding: [{ code, display }] },
  valueQuantity: { value, unit },
  referenceRange: [{ text: range }],
  interpretation: [{ coding: [{ code: flag }] }],
  effectiveDateTime: effective,
})

// Deliberately out of order.
export const results = [
  obs('obs-plt', '777-3', 'Platelets', 452, '10*3/uL', '150-450', 'H', '2026-11-30T12:00:00-03:00'),
  obs('obs-glu', '2345-7', 'Glucose', 98, 'mg/dL', '70-99', 'N', '2026-11-30T12:05:00-03:00'),
  obs('obs-wbc', '6690-2', 'Leukocytes', 7.2, '10*3/uL', '4.5-11.0', 'N', '2026-11-30T12:00:00-03:00'),
  obs('obs-hb', '718-7', 'Hemoglobin', 10.9, 'g/dL', '12.0-15.5', 'L', '2026-11-30T12:00:00-03:00'),
]

export const bundle = <T>(resources: T[]) => ({
  total: resources.length,
  entry: resources.map((resource) => ({ resource })),
})

export const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/fhir+json' },
  })
