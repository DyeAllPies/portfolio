import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map } from 'rxjs';
import { Bundle, FhirObservation, FhirPatient, PatientRow, ResultRow } from './fhir.models';

const FHIR = '/fhir';

export const isAbnormal = (flag: string | null): boolean => flag !== null && flag !== 'N';

const patientRow = (p: FhirPatient): PatientRow => {
  const name = p.name?.[0];
  return {
    id: p.id,
    mrn: p.identifier?.[0]?.value ?? '',
    family: name?.family ?? '',
    given: (name?.given ?? []).join(' '),
    birthDate: p.birthDate ?? '',
    gender: p.gender ?? '',
  };
};

const observationRow = (o: FhirObservation): ResultRow => {
  const coding = o.code.coding?.[0];
  const q = o.valueQuantity;
  const concept = o.valueCodeableConcept?.coding?.[0];
  const value = q?.value ?? o.valueString ?? concept?.display ?? concept?.code ?? '';
  const flag = o.interpretation?.[0]?.coding?.[0]?.code ?? null;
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
  };
};

@Injectable({ providedIn: 'root' })
export class FhirService {
  private readonly http = inject(HttpClient);

  patients(): Observable<PatientRow[]> {
    return this.http
      .get<Bundle<FhirPatient>>(`${FHIR}/Patient`)
      .pipe(map((b) => (b.entry ?? []).map((e) => patientRow(e.resource))));
  }

  patient(id: string): Observable<PatientRow> {
    return this.http.get<FhirPatient>(`${FHIR}/Patient/${encodeURIComponent(id)}`).pipe(map(patientRow));
  }

  observations(patientId: string): Observable<ResultRow[]> {
    return this.http
      .get<Bundle<FhirObservation>>(`${FHIR}/Observation`, { params: { patient: patientId } })
      .pipe(
        map((b) =>
          (b.entry ?? [])
            .map((e) => observationRow(e.resource))
            .sort((a, b) => (b.effective ?? '').localeCompare(a.effective ?? '') || a.display.localeCompare(b.display)),
        ),
      );
  }
}
