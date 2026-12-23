/** Minimal FHIR R4 subset the gateway serves. */
export interface Bundle<T> {
  total?: number;
  entry?: { resource: T }[];
}

export interface FhirPatient {
  id: string;
  identifier?: { system?: string; value?: string }[];
  name?: { family?: string; given?: string[] }[];
  birthDate?: string;
  gender?: string;
}

export interface FhirCoding {
  code?: string;
  display?: string;
}

export interface FhirObservation {
  id: string;
  status: string;
  code: { coding?: FhirCoding[]; text?: string };
  valueQuantity?: { value?: number; unit?: string };
  valueString?: string;
  valueCodeableConcept?: { coding?: FhirCoding[] };
  referenceRange?: { text?: string }[];
  interpretation?: { coding?: FhirCoding[] }[];
  effectiveDateTime?: string;
}

export interface PatientRow {
  id: string;
  mrn: string;
  family: string;
  given: string;
  birthDate: string;
  gender: string;
}

export interface ResultRow {
  id: string;
  code: string;
  display: string;
  value: string;
  unit: string;
  range: string;
  status: string;
  effective: string | null;
  flag: string | null;
  abnormal: boolean;
}
