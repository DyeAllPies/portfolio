import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { Bundle, FhirObservation, FhirPatient } from './fhir.models';
import { FhirService } from './fhir.service';

const PATIENT_ID = 'pat-SYNTHMRN-SYN000123';

const alpha: FhirPatient = {
  id: PATIENT_ID,
  identifier: [{ system: 'SYNTHMRN', value: 'SYN000123' }],
  name: [{ family: 'TESTPATIENT', given: ['ALPHA'] }],
  birthDate: '1985-04-12',
  gender: 'female',
};

const obs = (
  id: string,
  code: string,
  display: string,
  value: number,
  unit: string,
  range: string,
  flag: string,
  effective: string,
): FhirObservation => ({
  id,
  status: 'final',
  code: { coding: [{ code, display }] },
  valueQuantity: { value, unit },
  referenceRange: [{ text: range }],
  interpretation: [{ coding: [{ code: flag }] }],
  effectiveDateTime: effective,
});

// The four synthetic sample results, deliberately out of order.
const results: FhirObservation[] = [
  obs('obs-plt', '777-3', 'Platelets', 452, '10*3/uL', '150-450', 'H', '2026-11-30T12:00:00-03:00'),
  obs('obs-glu', '2345-7', 'Glucose', 98, 'mg/dL', '70-99', 'N', '2026-11-30T12:05:00-03:00'),
  obs('obs-wbc', '6690-2', 'Leukocytes', 7.2, '10*3/uL', '4.5-11.0', 'N', '2026-11-30T12:00:00-03:00'),
  obs('obs-hb', '718-7', 'Hemoglobin', 10.9, 'g/dL', '12.0-15.5', 'L', '2026-11-30T12:00:00-03:00'),
];

const bundle = <T>(resources: T[]): Bundle<T> => ({
  total: resources.length,
  entry: resources.map((resource) => ({ resource })),
});

describe('FhirService', () => {
  let service: FhirService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    service = TestBed.inject(FhirService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('lists patients with mrn and name', () => {
    let rows: unknown;
    service.patients().subscribe((r) => (rows = r));
    http.expectOne('/fhir/Patient').flush(bundle([alpha]));
    expect(rows).toEqual([
      {
        id: PATIENT_ID,
        mrn: 'SYN000123',
        family: 'TESTPATIENT',
        given: 'ALPHA',
        birthDate: '1985-04-12',
        gender: 'female',
      },
    ]);
  });

  it('sends the patient id as the patient query parameter', () => {
    service.observations(PATIENT_ID).subscribe();
    // Drain with match so a wrong parameter fails this case alone, not the next one's setup.
    const sent = http.match((r) => r.url === '/fhir/Observation');
    sent.forEach((r) => r.flush(bundle<FhirObservation>([])));
    expect(sent.map((r) => r.request.params.get('patient'))).toEqual([PATIENT_ID]);
  });

  it('marks only non-N interpretations abnormal', () => {
    let flags: Record<string, boolean> = {};
    service.observations(PATIENT_ID).subscribe((rows) => {
      flags = Object.fromEntries(rows.map((r) => [r.display, r.abnormal]));
    });
    http.expectOne((r) => r.url === '/fhir/Observation').flush(bundle(results));
    expect(flags).toEqual({ Hemoglobin: true, Leukocytes: false, Platelets: true, Glucose: false });
  });

  it('orders results newest first', () => {
    let names: string[] = [];
    service.observations(PATIENT_ID).subscribe((rows) => (names = rows.map((r) => r.display)));
    http.expectOne((r) => r.url === '/fhir/Observation').flush(bundle(results));
    expect(names).toEqual(['Glucose', 'Hemoglobin', 'Leukocytes', 'Platelets']);
  });
});
