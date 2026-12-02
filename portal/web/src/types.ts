export type Role = "patient" | "clinician" | "admin";

export interface User {
  id: string;
  username: string;
  displayName: string;
  role: Role;
  patientId: string | null;
}

export interface Consent {
  id: string;
  patientId: string;
  clinicianId: string;
  purpose: "care";
  grantedAt: string;
  revokedAt: string | null;
}

export interface AuditEntry {
  id: string;
  at: string;
  actorId: string;
  actorRole: Role | "anonymous";
  action: string;
  patientId: string | null;
  outcome: "allowed" | "denied";
  detail?: string;
}

export interface Result {
  id: string;
  test: string;
  loinc: string | null;
  value: number | string | null;
  unit: string;
  low: number | null;
  high: number | null;
  flag: string | null;
  status: string;
  effective: string | null;
}

export interface ConsentableClinician {
  id: string;
  displayName: string;
}

export interface PatientSummary {
  patientId: string;
  displayName: string;
  consentId: string;
  grantedAt: string;
}
