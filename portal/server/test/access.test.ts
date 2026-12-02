import request from "supertest";
import { describe, expect, it } from "vitest";
import { ALPHA, BETA, enrol, makeHarness, rowsFor, type Harness } from "./helpers/harness.js";

async function world() {
  const h = makeHarness();
  const alpha = await enrol(h, "alpha");
  const beta = await enrol(h, "beta");
  const doc = await enrol(h, "drsilva");
  const admin = await enrol(h, "admin");
  return { h, alpha: alpha.agent, beta: beta.agent, doc: doc.agent, admin: admin.agent };
}

const grant = (agent: request.Agent, clinicianId = "u-drsilva") => agent.post("/api/consents").send({ clinicianId });
const actions = (h: Harness) => h.store.audit.map((a) => a.action);

describe("results", () => {
  it("a patient sees only their own results", async () => {
    const { h, alpha } = await world();
    const mine = await alpha.get("/api/results");
    expect(mine.status).toBe(200);
    expect(mine.body.patientId).toBe(ALPHA);
    expect(mine.body.results).toHaveLength(4);
    expect(mine.body.results[0]).toMatchObject({ loinc: "718-7", value: 10.9, unit: "g/dL", low: 12, high: 15.5, flag: "L", status: "final" });

    const sneaky = await alpha.get(`/api/results?patient=${BETA}`);
    expect(sneaky.body.patientId).toBe(ALPHA);
    expect(h.gateway.calls.every((p) => p === ALPHA)).toBe(true);
  });

  it("observations of another patient from the gateway are dropped", async () => {
    const { h, alpha } = await world();
    h.gateway.leakFrom = BETA;
    const res = await alpha.get("/api/results");
    expect(res.body.results).toHaveLength(4);
    expect(rowsFor(BETA)).toHaveLength(4);
  });

  it("a gateway failure is a 502, other failures a 500, and both are audited once", async () => {
    const { h, alpha } = await world();
    const { GatewayError } = await import("../src/gateway.js");
    h.gateway.failure = new GatewayError("down");
    const bad = await alpha.get("/api/results");
    expect(bad.status).toBe(502);
    h.gateway.failure = new Error("boom");
    expect((await alpha.get("/api/results")).status).toBe(500);
    expect(actions(h).filter((a) => a === "results.read")).toHaveLength(2);
  });

  it("an unknown API path is a JSON 404 and bad JSON a 400", async () => {
    const { alpha } = await world();
    const nf = await alpha.get("/api/nothing");
    expect(nf.status).toBe(404);
    expect(nf.body).toEqual({ error: "Not found" });
    const bad = await alpha.post("/api/consents").set("content-type", "application/json").send("{oops");
    expect(bad.status).toBe(400);
    expect(bad.body).toEqual({ error: "Bad request" });
  });
});

describe("clinician access", () => {
  it("a clinician without consent is denied", async () => {
    const { doc } = await world();
    const res = await doc.get(`/api/patients/${ALPHA}/results`);
    expect(res.status).toBe(403);
    expect(res.body).toEqual({ error: "No active consent" });
    expect((await doc.get("/api/patients")).body).toEqual([]);
    expect((await doc.get("/api/patients/pat-unknown/results")).status).toBe(403);
  });

  it("a clinician loses access when the patient revokes consent", async () => {
    const { alpha, doc } = await world();
    const granted = await grant(alpha);
    expect(granted.status).toBe(201);
    const read = await doc.get(`/api/patients/${ALPHA}/results`);
    expect(read.status).toBe(200);
    expect(read.body).toMatchObject({ patientId: ALPHA, displayName: "Alpha Synthetic" });
    expect(read.body.results).toHaveLength(4);
    const list = await doc.get("/api/patients");
    expect(list.body).toEqual([{ patientId: ALPHA, displayName: "Alpha Synthetic", consentId: granted.body.id, grantedAt: granted.body.grantedAt }]);

    const revoked = await alpha.delete(`/api/consents/${granted.body.id}`);
    expect(revoked.status).toBe(200);
    expect(revoked.body.revokedAt).not.toBeNull();

    expect((await doc.get(`/api/patients/${ALPHA}/results`)).status).toBe(403);
    expect((await doc.get("/api/patients")).body).toEqual([]);
  });

  it("consent for one patient does not open another", async () => {
    const { alpha, doc } = await world();
    await grant(alpha);
    expect((await doc.get(`/api/patients/${BETA}/results`)).status).toBe(403);
  });

  it("admin cannot read results", async () => {
    const { alpha, admin } = await world();
    await grant(alpha);
    // refused by the role gate itself, before any consent is looked at
    const viaClinicianRoute = await admin.get(`/api/patients/${ALPHA}/results`);
    expect(viaClinicianRoute.status).toBe(403);
    expect(viaClinicianRoute.body).toEqual({ error: "Forbidden" });
    expect((await admin.get("/api/results")).status).toBe(403);
  });

  it("a patient cannot read the audit log", async () => {
    const { alpha, doc, admin } = await world();
    expect((await alpha.get("/api/audit")).status).toBe(403);
    expect((await doc.get("/api/audit")).status).toBe(403);
    expect((await admin.get("/api/audit")).status).toBe(200);
  });

  it("an anonymous caller gets 401 and writes no audit entry", async () => {
    const h = makeHarness();
    for (const p of ["/api/results", "/api/me", "/api/audit", "/api/patients", "/api/export"]) {
      expect((await request(h.app).get(p)).status).toBe(401);
    }
    expect((await request(h.app).post("/api/consents").send({})).status).toBe(401);
    expect(h.store.audit).toHaveLength(0);
  });
});

describe("consents", () => {
  it("grants once, lists, validates and revokes only the caller's own", async () => {
    const { alpha, beta } = await world();
    const a = await grant(alpha);
    expect(a.status).toBe(201);
    expect(a.body).toMatchObject({ patientId: ALPHA, clinicianId: "u-drsilva", purpose: "care", revokedAt: null });
    const again = await grant(alpha);
    expect(again.status).toBe(200);
    expect(again.body.id).toBe(a.body.id);
    expect((await grant(alpha, "u-admin")).status).toBe(400);
    expect((await grant(alpha, "u-nobody")).status).toBe(400);
    expect((await alpha.post("/api/consents").send({})).status).toBe(400);
    expect((await alpha.post("/api/consents").send([1])).status).toBe(400);
    expect((await alpha.get("/api/consents")).body).toHaveLength(1);
    expect((await beta.get("/api/consents")).body).toHaveLength(0);
    expect((await alpha.get("/api/clinicians")).body).toEqual([{ id: "u-drsilva", displayName: "Dr. Silva (synthetic)" }]);

    expect((await beta.delete(`/api/consents/${a.body.id}`)).status).toBe(404);
    const rev = await alpha.delete(`/api/consents/${a.body.id}`);
    const rev2 = await alpha.delete(`/api/consents/${a.body.id}`);
    expect(rev2.status).toBe(200);
    expect(rev2.body).toEqual(rev.body);
    // a new grant after a revoke is a new consent
    expect((await grant(alpha)).status).toBe(201);
  });

  it("only a patient can grant", async () => {
    const { doc } = await world();
    expect((await doc.post("/api/consents").send({ clinicianId: "u-drsilva" })).status).toBe(403);
  });
});

describe("audit", () => {
  it("every read is audited", async () => {
    const { h, alpha, doc, admin } = await world();
    await grant(alpha);
    const table: [string, () => request.Test, string][] = [
      ["results.read", () => alpha.get("/api/results"), "allowed"],
      ["results.read", () => doc.get("/api/results"), "denied"],
      ["clinicians.list", () => alpha.get("/api/clinicians"), "allowed"],
      ["clinicians.list", () => admin.get("/api/clinicians"), "denied"],
      ["consents.list", () => alpha.get("/api/consents"), "allowed"],
      ["consents.list", () => doc.get("/api/consents"), "denied"],
      ["export.read", () => alpha.get("/api/export"), "allowed"],
      ["export.read", () => admin.get("/api/export"), "denied"],
      ["audit.mine.read", () => alpha.get("/api/audit/mine"), "allowed"],
      ["audit.mine.read", () => doc.get("/api/audit/mine"), "denied"],
      ["patients.list", () => doc.get("/api/patients"), "allowed"],
      ["patients.list", () => alpha.get("/api/patients"), "denied"],
      ["patient.results.read", () => doc.get(`/api/patients/${ALPHA}/results`), "allowed"],
      ["patient.results.read", () => doc.get(`/api/patients/${BETA}/results`), "denied"],
      ["patient.results.read", () => admin.get(`/api/patients/${ALPHA}/results`), "denied"],
      ["audit.read", () => admin.get("/api/audit"), "allowed"],
      ["audit.read", () => alpha.get("/api/audit"), "denied"],
    ];
    for (const [action, call, outcome] of table) {
      const before = h.store.audit.length;
      await call();
      const added = h.store.audit.slice(before);
      expect(added, `${action} ${outcome}`).toHaveLength(1);
      expect(added[0]).toMatchObject({ action, outcome });
    }
    const before = h.store.audit.length;
    await alpha.get("/api/me");
    await alpha.get("/api/health");
    expect(h.store.audit).toHaveLength(before);
  });

  it("writes entries for failed sign-in, grant and revoke", async () => {
    const { h, alpha } = await world();
    const c = await grant(alpha);
    await alpha.delete(`/api/consents/${c.body.id}`);
    await alpha.delete(`/api/consents/${c.body.id}`);
    await request(h.app).post("/api/auth/login/verify").send({});
    expect(actions(h).filter((a) => a === "consent.grant")).toHaveLength(1);
    expect(actions(h).filter((a) => a === "consent.revoke")).toHaveLength(1);
    expect(actions(h).filter((a) => a === "auth.login.failed")).toHaveLength(1);
  });

  it("shows a patient who looked, newest first, and admin everything", async () => {
    const { alpha, beta, doc, admin } = await world();
    await grant(alpha);
    await doc.get(`/api/patients/${ALPHA}/results`);
    await doc.get(`/api/patients/${BETA}/results`);
    const mine = (await alpha.get("/api/audit/mine")).body as { action: string; actorId: string; at: string }[];
    expect(mine[0]).toMatchObject({ action: "audit.mine.read" });
    expect(mine.some((e) => e.action === "patient.results.read" && e.actorId === "u-drsilva")).toBe(true);
    const betaView = (await beta.get("/api/audit/mine")).body as { actorId: string }[];
    expect(betaView.some((e) => e.actorId === "u-drsilva")).toBe(true);
    expect(betaView.every((e) => e.actorId !== "u-alpha")).toBe(true);
    const all = (await admin.get("/api/audit")).body as unknown[];
    expect(all.length).toBeGreaterThan(mine.length);
  });
});

describe("export", () => {
  it("export holds only the subject's data", async () => {
    const { h, alpha, beta, doc } = await world();
    const c = await grant(alpha);
    await alpha.delete(`/api/consents/${c.body.id}`);
    await grant(beta);
    await doc.get(`/api/patients/${BETA}/results`);
    const res = await alpha.get("/api/export");
    expect(res.status).toBe(200);
    expect(res.headers["content-disposition"]).toBe('attachment; filename="my-data.json"');
    const body = res.body;
    expect(Object.keys(body).sort()).toEqual(["accessLog", "consents", "generatedAt", "passkeys", "results", "subject"]);
    expect(body.subject).toEqual({ id: "u-alpha", username: "alpha", displayName: "Alpha Synthetic", patientId: ALPHA });
    expect(body.consents).toHaveLength(1);
    expect(body.consents[0].revokedAt).not.toBeNull();
    expect(body.results).toHaveLength(4);
    expect(body.passkeys).toHaveLength(1);
    expect(Object.keys(body.passkeys[0]).sort()).toEqual(["createdAt", "id", "transports"]);
    const text = JSON.stringify(body);
    expect(text).not.toContain(BETA);
    expect(text).not.toContain("u-beta");
    expect(text).not.toContain("publicKey");
    const key = Buffer.from(h.store.credentialsFor("u-alpha")[0]!.publicKey).toString("base64url");
    expect(text).not.toContain(key);
    expect(body.accessLog.every((e: { patientId: string }) => e.patientId === ALPHA)).toBe(true);
  });
});
