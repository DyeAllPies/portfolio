import type { NextFunction, Request, Response } from "express";
import type { MemoryStore } from "./store.js";
import type { Role, User } from "./types.js";

export function currentUser(res: Response): User | undefined {
  return res.locals.user as User | undefined;
}

/** 401 without a session, 403 for a role not listed. A route may set res.locals.onDeny to audit the 403. */
export function requireRole(...roles: Role[]) {
  return (_req: Request, res: Response, next: NextFunction): void => {
    const user = currentUser(res);
    if (!user) {
      res.status(401).json({ error: "Sign in required" });
      return;
    }
    if (!roles.includes(user.role)) {
      (res.locals.onDeny as (() => void) | undefined)?.();
      res.status(403).json({ error: "Forbidden" });
      return;
    }
    next();
  };
}

/** Evaluated on every request, never cached. */
export function consentActive(store: MemoryStore, patientId: string, clinicianId: string): boolean {
  return store.consents.some(
    (c) => c.patientId === patientId && c.clinicianId === clinicianId && c.revokedAt === null,
  );
}
