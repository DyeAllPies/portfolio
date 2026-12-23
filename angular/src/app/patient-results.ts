import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, OnInit, computed, inject, input, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { finalize, forkJoin } from 'rxjs';
import { PatientRow, ResultRow } from './fhir.models';
import { FhirService } from './fhir.service';

@Component({
  selector: 'app-patient-results',
  imports: [RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section>
      <p><a routerLink="/">Back to patients</a></p>
      @if (error()) {
        <p role="alert" class="error">{{ error() }}</p>
      }
      @if (loading()) {
        <p>Loading…</p>
      } @else if (patient(); as p) {
        <h2>{{ p.given }} {{ p.family }}</h2>
        <p class="muted">MRN {{ p.mrn }} · born {{ p.birthDate }} · {{ p.gender }}</p>
        <label>
          <input
            type="checkbox"
            data-testid="abnormal-only"
            [checked]="abnormalOnly()"
            (change)="abnormalOnly.set($any($event.target).checked)"
          />
          Abnormal only
        </label>
        @if (shown().length === 0) {
          <p>No results for this patient.</p>
        } @else {
          <table>
            <thead>
              <tr><th>Test</th><th>Code</th><th>Result</th><th>Reference</th><th>Flag</th><th>Status</th><th>Time</th></tr>
            </thead>
            <tbody>
              @for (o of shown(); track o.id) {
                <tr data-testid="result-row" [class.abnormal]="o.abnormal">
                  <td>{{ o.display }}</td>
                  <td class="muted">{{ o.code }}</td>
                  <td>{{ o.value }} {{ o.unit }}</td>
                  <td class="muted">{{ o.range }}</td>
                  <td>
                    @if (o.abnormal) {
                      <span class="badge" data-testid="flag">{{ o.flag }} abnormal</span>
                    }
                  </td>
                  <td>{{ o.status }}</td>
                  <td class="muted">{{ o.effective }}</td>
                </tr>
              }
            </tbody>
          </table>
        }
        <p>Total: {{ shown().length }}</p>
      }
    </section>
  `,
  styles: `
    .error { color: #b00020; }
    .muted { color: #666; }
    tr.abnormal { background: #fdecea; color: #8a1c10; }
    .badge { font-weight: bold; border: 1px solid #b00020; border-radius: 3px; padding: 0 0.3rem; }
  `,
})
export class PatientResults implements OnInit {
  private readonly fhir = inject(FhirService);

  readonly id = input.required<string>();
  readonly patient = signal<PatientRow | null>(null);
  readonly rows = signal<ResultRow[]>([]);
  readonly error = signal<string | null>(null);
  readonly loading = signal(true);
  readonly abnormalOnly = signal(false);

  readonly shown = computed(() =>
    this.abnormalOnly()
      ? this.rows().filter((r) => r.abnormal)
      : this.rows(),
  );

  ngOnInit(): void {
    const id = this.id();
    forkJoin({ patient: this.fhir.patient(id), rows: this.fhir.observations(id) })
      .pipe(finalize(() => this.loading.set(false)))
      .subscribe({
        next: ({ patient, rows }) => {
          this.patient.set(patient);
          this.rows.set(rows);
        },
        error: (e: HttpErrorResponse) => this.error.set(e.status === 404 ? 'Patient not found' : e.message),
      });
  }
}
