import { randomUUID } from "node:crypto";
import { Router, type Request, type RequestHandler, type Response } from "express";
import { publicUser, type Ctx } from "./auth.js";
import type { FhirGateway } from "./gateway.js";
import { consentActive, currentUser, requireRole } from "./rbac.js";
import { resultsFor } from "./results.js";
import type { Consent, Role, User } from "./types.js";

type Handler = (user: User, req: Request, res: Response) => Promise<void> | void;

export function apiRouter(ctx: Ctx, gateway: FhirGateway): Router {
  const { store } = ctx;
  const r = Router();
  const iso = () => new Date(ctx.now()).toISOString();

  /** An audited GET: a role 403 writes one denied entry, a handler writes its own entry. */
  const read = (
    path: string,
    action: string,
    role: Role | Role[],
    targetPatient: (user: User, req: Request) => string | null,
    handler: Handler,
  ) => {
    const deny: RequestHandler = (req, res, next) => {
      const user = currentUser(res);
      res.locals.onDeny = () => ctx.log(user ?? null, action, user ? targetPatient(user, req) : null, "denied", "role");
      next();
    };
    r.get(path, deny, requireRole(...[role].flat()), async (req, res, next) => {
      try {
        await handler(currentUser(res)!, req, res);
      } catch (e) {
        next(e);
      }
    });
  };
  const own = (u: User) => u.patientId;

  r.get("/health", (_req, res) => {
    res.json({ status: "ok" });
  });

  r.get("/me", (_req, res) => {
    const user = currentUser(res);
    if (!user) {
      res.status(401).json({ error: "Sign in required" });
      return;
    }
    res.json(publicUser(user));
  });

  // ---- patient ----
  read("/results", "results.read", "patient", own, async (user, _req, res) => {
    const patientId = user.patientId!;
    ctx.log(user, "results.read", patientId, "allowed");
    res.json({ patientId, results: await resultsFor(gateway, patientId) });
  });

  read("/clinicians", "clinicians.list", "patient", own, (user, _req, res) => {
    ctx.log(user, "clinicians.list", user.patientId, "allowed");
    res.json([...store.users.values()].filter((u) => u.role === "clinician").map((u) => ({ id: u.id, displayName: u.displayName })));
  });

  read("/consents", "consents.list", "patient", own, (user, _req, res) => {
    ctx.log(user, "consents.list", user.patientId, "allowed");
    res.json(store.consents.filter((c) => c.patientId === user.patientId));
  });

  r.post("/consents", requireRole("patient"), (req, res) => {
    const user = currentUser(res)!;
    const body = typeof req.body === "object" && req.body !== null ? (req.body as Record<string, unknown>) : {};
    const clinician = typeof body.clinicianId === "string" ? store.users.get(body.clinicianId) : undefined;
    if (!clinician || clinician.role !== "clinician") {
      res.status(400).json({ error: "clinicianId must name a clinician" });
      return;
    }
    const existing = store.consents.find(
      (c) => c.patientId === user.patientId && c.clinicianId === clinician.id && c.revokedAt === null,
    );
    if (existing) {
      res.status(200).json(existing);
      return;
    }
    const consent: Consent = {
      id: `c-${randomUUID()}`,
      patientId: user.patientId!,
      clinicianId: clinician.id,
      purpose: "care",
      grantedAt: iso(),
      revokedAt: null,
    };
    store.consents.push(consent);
    ctx.log(user, "consent.grant", user.patientId, "allowed", clinician.id);
    res.status(201).json(consent);
  });

  r.delete("/consents/:id", requireRole("patient"), (req, res) => {
    const user = currentUser(res)!;
    const consent = store.consents.find((c) => c.id === req.params.id && c.patientId === user.patientId);
    if (!consent) {
      res.status(404).json({ error: "Consent not found" });
      return;
    }
    if (consent.revokedAt === null) {
      consent.revokedAt = iso();
      ctx.log(user, "consent.revoke", user.patientId, "allowed", consent.clinicianId);
    }
    res.json(consent);
  });

  read("/export", "export.read", "patient", own, async (user, _req, res) => {
    const patientId = user.patientId!;
    const results = await resultsFor(gateway, patientId);
    const body = {
      generatedAt: iso(),
      subject: { id: user.id, username: user.username, displayName: user.displayName, patientId },
      passkeys: store.credentialsFor(user.id).map((c) => ({ id: c.id, createdAt: c.createdAt, transports: c.transports })),
      consents: store.consents.filter((c) => c.patientId === patientId),
      accessLog: store.audit.filter((a) => a.patientId === patientId),
      results,
    };
    ctx.log(user, "export.read", patientId, "allowed");
    res.setHeader("Content-Disposition", 'attachment; filename="my-data.json"');
    res.json(body);
  });

  read("/audit/mine", "audit.mine.read", "patient", own, (user, _req, res) => {
    ctx.log(user, "audit.mine.read", user.patientId, "allowed");
    res.json(store.audit.filter((a) => a.patientId === user.patientId).reverse());
  });

  // ---- clinician ----
  read("/patients", "patients.list", "clinician", () => null, (user, _req, res) => {
    ctx.log(user, "patients.list", null, "allowed");
    res.json(
      store.consents
        .filter((c) => c.clinicianId === user.id && c.revokedAt === null)
        .map((c) => ({
          patientId: c.patientId,
          displayName: store.userByPatientId(c.patientId)?.displayName ?? c.patientId,
          consentId: c.id,
          grantedAt: c.grantedAt,
        })),
    );
  });

  read(
    "/patients/:patientId/results",
    "patient.results.read",
    "clinician",
    (_u, req) => String(req.params.patientId),
    async (user, req, res) => {
      const patientId = String(req.params.patientId);
      const patient = store.userByPatientId(patientId);
      if (!patient || !consentActive(store, patientId, user.id)) {
        ctx.log(user, "patient.results.read", patientId, "denied", "no active consent");
        res.status(403).json({ error: "No active consent" });
        return;
      }
      ctx.log(user, "patient.results.read", patientId, "allowed");
      res.json({ patientId, displayName: patient.displayName, results: await resultsFor(gateway, patientId) });
    },
  );

  // ---- admin ----
  read("/audit", "audit.read", "admin", () => null, (user, _req, res) => {
    ctx.log(user, "audit.read", null, "allowed");
    res.json([...store.audit].reverse());
  });

  return r;
}
