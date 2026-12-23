import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { Bundle, FhirObservation, FhirPatient } from './fhir.models';
import { PatientResults } from './patient-results';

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

const results: Bundle<FhirObservation> = {
  total: 4,
  entry: [
    obs('obs-hb', '718-7', 'Hemoglobin', 10.9, 'g/dL', '12.0-15.5', 'L', '2026-11-30T12:00:00-03:00'),
    obs('obs-wbc', '6690-2', 'Leukocytes', 7.2, '10*3/uL', '4.5-11.0', 'N', '2026-11-30T12:00:00-03:00'),
    obs('obs-plt', '777-3', 'Platelets', 452, '10*3/uL', '150-450', 'H', '2026-11-30T12:00:00-03:00'),
    obs('obs-glu', '2345-7', 'Glucose', 98, 'mg/dL', '70-99', 'N', '2026-11-30T12:05:00-03:00'),
  ].map((resource) => ({ resource })),
};

describe('PatientResults', () => {
  let fixture: ComponentFixture<PatientResults>;
  let http: HttpTestingController;

  const el = () => fixture.nativeElement as HTMLElement;
  const rows = () => el().querySelectorAll('[data-testid="result-row"]');

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(PatientResults);
    fixture.componentRef.setInput('id', PATIENT_ID);
    fixture.detectChanges();
  });

  afterEach(() => http.verify());

  const load = async () => {
    http.expectOne(`/fhir/Patient/${PATIENT_ID}`).flush(alpha);
    http.expectOne((r) => r.url === '/fhir/Observation').flush(results);
    await fixture.whenStable();
  };

  it('highlights abnormal rows', async () => {
    await load();
    const flagged = Array.from(rows()).filter((r) => r.classList.contains('abnormal'));
    expect(flagged.length).toBe(2);
    expect(flagged.map((r) => r.textContent).join(' ')).toContain('Hemoglobin');
    expect(flagged.map((r) => r.textContent).join(' ')).toContain('Platelets');
  });

  it('shows one flag badge per abnormal result', async () => {
    await load();
    const badges = el().querySelectorAll('[data-testid="flag"]');
    expect(rows().length).toBe(4);
    expect(badges.length).toBe(2);
    expect(Array.from(badges).map((b) => b.textContent?.trim())).toEqual(['L abnormal', 'H abnormal']);
  });

  it('abnormal only narrows the rows', async () => {
    await load();
    expect(rows().length).toBe(4);
    const box = el().querySelector<HTMLInputElement>('[data-testid="abnormal-only"]')!;
    box.checked = true;
    box.dispatchEvent(new Event('change'));
    await fixture.whenStable();
    expect(rows().length).toBe(2);
    expect(el().textContent).toContain('Total: 2');
  });

  it('says when the patient is not found', async () => {
    http
      .expectOne(`/fhir/Patient/${PATIENT_ID}`)
      .flush({ resourceType: 'OperationOutcome' }, { status: 404, statusText: 'Not Found' });
    // forkJoin cancels the sibling request once the patient lookup fails.
    http.match((r) => r.url === '/fhir/Observation');
    await fixture.whenStable();
    expect(el().querySelector('[role="alert"]')!.textContent).toContain('Patient not found');
    expect(el().textContent).not.toContain('Loading');
  });
});
