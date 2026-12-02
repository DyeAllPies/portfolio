import { randomUUID } from "node:crypto";
import type { MemoryStore } from "./store.js";
import type { AuditEntry, User } from "./types.js";

export type Actor = Pick<User, "id" | "role"> | null;

export function record(
  store: MemoryStore,
  actor: Actor,
  action: string,
  patientId: string | null,
  outcome: AuditEntry["outcome"],
  detail?: string,
  at: Date = new Date(),
): AuditEntry {
  const entry: AuditEntry = {
    id: randomUUID(),
    at: at.toISOString(),
    actorId: actor?.id ?? "anonymous",
    actorRole: actor?.role ?? "anonymous",
    action,
    patientId,
    outcome,
    ...(detail === undefined ? {} : { detail }),
  };
  store.audit.push(entry);
  return entry;
}
