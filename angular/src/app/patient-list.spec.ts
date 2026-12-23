import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { Bundle, FhirPatient } from './fhir.models';
import { PatientList } from './patient-list';

const patients: Bundle<FhirPatient> = {
  total: 2,
  entry: [
    {
      resource: {
        id: 'pat-SYNTHMRN-SYN000123',
        identifier: [{ system: 'SYNTHMRN', value: 'SYN000123' }],
        name: [{ family: 'TESTPATIENT', given: ['ALPHA'] }],
        birthDate: '1985-04-12',
        gender: 'female',
      },
    },
    {
      resource: {
        id: 'pat-SYNTHMRN-SYN000456',
        identifier: [{ system: 'SYNTHMRN', value: 'SYN000456' }],
        name: [{ family: 'SAMPLEPERSON', given: ['BETA'] }],
        birthDate: '1990-01-01',
        gender: 'male',
      },
    },
  ],
};

describe('PatientList', () => {
  let fixture: ComponentFixture<PatientList>;
  let http: HttpTestingController;

  const el = () => fixture.nativeElement as HTMLElement;
  const rows = () => el().querySelectorAll('[data-testid="patient-row"]');

  beforeEach(async () => {
    TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(PatientList);
    fixture.detectChanges();
  });

  afterEach(() => http.verify());

  const load = async () => {
    http.expectOne('/fhir/Patient').flush(patients);
    await fixture.whenStable();
  };

  it('renders one row per patient and the total', async () => {
    await load();
    expect(rows().length).toBe(2);
    expect(el().textContent).toContain('Total: 2');
  });

  it('filters by family name', async () => {
    await load();
    const input = el().querySelector<HTMLInputElement>('[data-testid="family-filter"]')!;
    input.value = 'sample';
    input.dispatchEvent(new Event('input'));
    await fixture.whenStable();
    expect(rows().length).toBe(1);
    expect(rows()[0]!.textContent).toContain('SAMPLEPERSON');
    expect(el().textContent).toContain('Total: 1');
  });

  it('links each row to its results', async () => {
    await load();
    const link = rows()[0]!.querySelector('a')!;
    expect(link.getAttribute('href')).toBe('/patients/pat-SYNTHMRN-SYN000123');
  });

  it('shows the error when the gateway fails', async () => {
    http.expectOne('/fhir/Patient').flush('boom', { status: 500, statusText: 'Server Error' });
    await fixture.whenStable();
    const alert = el().querySelector('[role="alert"]');
    expect(alert).not.toBeNull();
    expect(alert!.textContent).toContain('500');
    expect(el().textContent).not.toContain('Loading');
  });
});
