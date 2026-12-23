import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { finalize } from 'rxjs';
import { PatientRow } from './fhir.models';
import { FhirService } from './fhir.service';

@Component({
  selector: 'app-patient-list',
  imports: [RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section>
      <h2>Patients</h2>
      <form (submit)="$event.preventDefault()">
        <label>
          Family name
          <input
            type="search"
            data-testid="family-filter"
            [value]="family()"
            (input)="family.set($any($event.target).value)"
          />
        </label>
      </form>
      @if (error()) {
        <p role="alert" class="error">{{ error() }}</p>
      }
      @if (loading()) {
        <p>Loading…</p>
      } @else if (!error() && rows().length === 0) {
        <p>No patients found.</p>
      }
      @if (filtered().length > 0) {
        <table>
          <thead>
            <tr><th>Family</th><th>Given</th><th>MRN</th><th>Born</th><th>Gender</th><th></th></tr>
          </thead>
          <tbody>
            @for (p of filtered(); track p.id) {
              <tr data-testid="patient-row">
                <td>{{ p.family }}</td>
                <td>{{ p.given }}</td>
                <td>{{ p.mrn }}</td>
                <td>{{ p.birthDate }}</td>
                <td>{{ p.gender }}</td>
                <td><a [routerLink]="['/patients', p.id]">Results</a></td>
              </tr>
            }
          </tbody>
        </table>
      }
      <p>Total: {{ filtered().length }}</p>
    </section>
  `,
  styles: `
    .error { color: #b00020; }
    form { margin-bottom: 1rem; }
  `,
})
export class PatientList implements OnInit {
  private readonly fhir = inject(FhirService);

  readonly rows = signal<PatientRow[]>([]);
  readonly error = signal<string | null>(null);
  readonly loading = signal(true);
  readonly family = signal('');

  readonly filtered = computed(() =>
    this.rows().filter((p) =>
      p.family.toLowerCase()
        .includes(this.family().trim().toLowerCase()),
    ),
  );

  ngOnInit(): void {
    this.fhir
      .patients()
      .pipe(finalize(() => this.loading.set(false)))
      .subscribe({
        next: (rows) => this.rows.set(rows),
        error: (e: HttpErrorResponse) => this.error.set(e.message),
      });
  }
}
