import type { AuditEntry, Consent, ConsentableClinician, PatientSummary, Result, User } from "./types";

export class ApiError extends Error {
  status: number;
  constructor(status: number, message: string) {
    super(message);
    this.name = "ApiError";
    this.status = status;
  }
}

async function request<T>(method: string, path: string, body?: unknown): Promise<T> {
  const init: RequestInit = {
    method,
    credentials: "same-origin",
    headers: { "Content-Type": "application/json" },
  };
  if (body !== undefined) init.body = JSON.stringify(body);
  const res = await fetch(`/api${path}`, init);
  if (!res.ok) {
    const json = (await res.json().catch(() => null)) as { error?: string } | null;
    throw new ApiError(res.status, json?.error ?? res.statusText);
  }
  if (res.status === 204) return undefined as T;
  return (await res.json()) as T;
}

export interface Challenge {
  challengeId: string;
  // eslint-disable-next-line @typescript-eslint/no-explicit-any
  options: any;
}

export const api = {
  async me(): Promise<User | null> {
    try {
      return await request<User>("GET", "/me");
    } catch (e) {
      if (e instanceof ApiError && e.status === 401) return null;
      throw e;
    }
  },
  loginOptions: () => request<Challenge>("POST", "/auth/login/options", {}),
  loginVerify: (challengeId: string, response: unknown) =>
    request<{ user: User }>("POST", "/auth/login/verify", { challengeId, response }),
  registerOptions: (username: string, enrolmentCode: string) =>
    request<Challenge>("POST", "/auth/register/options", { username, enrolmentCode }),
  registerVerify: (challengeId: string, response: unknown) =>
    request<{ user: User }>("POST", "/auth/register/verify", { challengeId, response }),
  logout: () => request<void>("POST", "/auth/logout"),
  results: () => request<{ patientId: string; results: Result[] }>("GET", "/results"),
  clinicians: () => request<ConsentableClinician[]>("GET", "/clinicians"),
  consents: () => request<Consent[]>("GET", "/consents"),
  grantConsent: (clinicianId: string) => request<Consent>("POST", "/consents", { clinicianId }),
  revokeConsent: (id: string) => request<Consent>("DELETE", `/consents/${encodeURIComponent(id)}`),
  exportData: () => request<unknown>("GET", "/export"),
  auditMine: () => request<AuditEntry[]>("GET", "/audit/mine"),
  patients: () => request<PatientSummary[]>("GET", "/patients"),
  patientResults: (patientId: string) =>
    request<{ patientId: string; displayName: string; results: Result[] }>(
      "GET",
      `/patients/${encodeURIComponent(patientId)}/results`,
    ),
  audit: () => request<AuditEntry[]>("GET", "/audit"),
};
