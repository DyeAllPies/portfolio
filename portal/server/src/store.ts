import type { AuditEntry, Consent, Credential, User } from "./types.js";

export const CHALLENGE_TTL_MS = 5 * 60 * 1000;

export interface Session {
  userId: string;
  expiresAt: number;
}

export interface Challenge {
  challenge: string;
  kind: "register" | "login";
  userId: string | null;
  expiresAt: number;
}

/** In memory on purpose: a restart resets passkeys, sessions, consents and the audit log. */
export class MemoryStore {
  users = new Map<string, User>();
  credentials = new Map<string, Credential>();
  consents: Consent[] = [];
  audit: AuditEntry[] = [];
  sessions = new Map<string, Session>();
  challenges = new Map<string, Challenge>();

  reset(): void {
    this.users.clear();
    this.credentials.clear();
    this.consents = [];
    this.audit = [];
    this.sessions.clear();
    this.challenges.clear();
  }

  credentialsFor(userId: string): Credential[] {
    return [...this.credentials.values()].filter((c) => c.userId === userId);
  }

  userByUsername(username: string): User | undefined {
    return [...this.users.values()].find((u) => u.username === username);
  }

  userByPatientId(patientId: string): User | undefined {
    return [...this.users.values()].find((u) => u.patientId === patientId);
  }

  putChallenge(id: string, c: Omit<Challenge, "expiresAt">, now: number): void {
    this.challenges.set(id, { ...c, expiresAt: now + CHALLENGE_TTL_MS });
  }

  /** Single use: reading removes it. Returns undefined when unknown or expired. */
  takeChallenge(id: string, now: number): Challenge | undefined {
    const c = this.challenges.get(id);
    this.challenges.delete(id);
    if (!c || c.expiresAt <= now) return undefined;
    return c;
  }
}
