import { Routes } from '@angular/router';
import { PatientList } from './patient-list';
import { PatientResults } from './patient-results';

export const routes: Routes = [
  { path: '', component: PatientList },
  { path: 'patients/:id', component: PatientResults },
];
