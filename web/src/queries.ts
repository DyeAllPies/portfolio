export interface PageInfo {
  hasNextPage: boolean
  endCursor: string | null
}

export interface Patient {
  id: string
  mrn: string
  family: string
  given: string
  birthDate: string | null
  gender: string
}

export interface Observation {
  id: string
  patientId: string
  code: string
  display: string
  value: string | null
  unit: string | null
  referenceRange: string | null
  status: string
  effective: string | null
  flag: string | null
  abnormal: boolean
}

export interface Connection<T> {
  totalCount: number
  pageInfo: PageInfo
  nodes: T[]
}

export const PATIENTS_QUERY = `
query Patients($first: Int, $after: String, $family: String) {
  patients(first: $first, after: $after, family: $family) {
    totalCount
    pageInfo { hasNextPage endCursor }
    nodes { id mrn family given birthDate gender }
  }
}`

export const PATIENT_QUERY = `
query Patient($id: ID!) {
  patient(id: $id) { id mrn family given birthDate gender }
}`

export const OBSERVATIONS_QUERY = `
query Observations($patientId: ID!, $abnormalOnly: Boolean, $first: Int, $after: String) {
  observations(patientId: $patientId, abnormalOnly: $abnormalOnly, first: $first, after: $after) {
    totalCount
    pageInfo { hasNextPage endCursor }
    nodes { id patientId code display value unit referenceRange status effective flag abnormal }
  }
}`

export type PatientsData = { patients: Connection<Patient> }
export type PatientData = { patient: Patient | null }
export type ObservationsData = { observations: Connection<Observation> }
