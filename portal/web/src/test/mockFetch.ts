import { vi } from "vitest";
import type { AuditEntry, Consent, Result, User } from "../types";

export interface Reply {
  status?: number;
  body?: unknown;
  /** A raw (possibly non-JSON) body. */
  raw?: string;
}
type Route = Reply | Reply[] | (() => Reply);

function toResponse(r: Reply): Response {
  const status = r.status ?? 200;
  if (status === 204) return new Response(null, { status });
  const text = r.raw ?? JSON.stringify(r.body ?? {});
  return new Response(text, { status, headers: { "Content-Type": "application/json" } });
}

/** Answers `fetch` by "METHOD /api/path". An array is consumed in order, the last entry repeating. */
export function mockFetch(routes: Record<string, Route>) {
  const queues = new Map<string, Reply[]>();
  const fn = vi.fn(async (url: string, init: RequestInit = {}) => {
    const key = `${init.method ?? "GET"} ${url}`;
    const route = routes[key];
    if (route === undefined) return toResponse({ status: 404, body: { error: `unrouted ${key}` } });
    if (typeof route === "function") return toResponse(route());
    if (!Array.isArray(route)) return toResponse(route);
    const q = queues.get(key) ?? [...route];
    queues.set(key, q);
    return toResponse(q.length > 1 ? q.shift()! : q[0]);
  });
  vi.stubGlobal("fetch", fn);
  return fn;
}

/** The "METHOD path" of every call made so far. */
export const calls = (fn: ReturnType<typeof mockFetch>) =>
  fn.mock.calls.map(([url, init]) => `${(init as RequestInit | undefined)?.method ?? "GET"} ${url}`);

export const patientUser: User = {
  id: "u-alpha",
  username: "alpha",
  displayName: "Alpha Patient (synthetic)",
  role: "patient",
  patientId: "p-alpha",
};
export const clinicianUser: User = {
  id: "u-drsilva",
  username: "drsilva",
  displayName: "Dr. Silva (synthetic)",
  role: "clinician",
  patientId: null,
};
export const adminUser: User = {
  id: "u-admin",
  username: "admin",
  displayName: "Admin (synthetic)",
  role: "admin",
  patientId: null,
};

export const results: Result[] = [
  { id: "r-1", test: "Potassium", loinc: "2823-3", value: 5.9, unit: "mmol/L", low: 3.5, high: 5.1, flag: "H", status: "final", effective: "2026-03-01T08:30:00Z" },
  { id: "r-2", test: "Hemoglobin", loinc: "718-7", value: 9.8, unit: "g/dL", low: 12, high: 16, flag: "L", status: "final", effective: "2026-03-01T08:31:00Z" },
  { id: "r-3", test: "Sodium", loinc: "2951-2", value: 140, unit: "mmol/L", low: 135, high: 145, flag: "N", status: "final", effective: "2026-03-01T08:32:00Z" },
];

export const consent = (over: Partial<Consent> = {}): Consent => ({
  id: "c-1",
  patientId: "p-alpha",
  clinicianId: "u-drsilva",
  purpose: "care",
  grantedAt: "2026-03-02T10:00:00Z",
  revokedAt: null,
  ...over,
});

export const audit = (over: Partial<AuditEntry> = {}): AuditEntry => ({
  id: "a-1",
  at: "2026-03-03T09:15:00Z",
  actorId: "u-drsilva",
  actorRole: "clinician",
  action: "patient.results.read",
  patientId: "p-alpha",
  outcome: "allowed",
  ...over,
});

export const clinicians = [{ id: "u-drsilva", displayName: "Dr. Silva (synthetic)" }];
