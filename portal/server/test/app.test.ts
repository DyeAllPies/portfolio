import { createServer, type Server } from "node:http";
import type { AddressInfo } from "node:net";
import { fileURLToPath } from "node:url";
import request from "supertest";
import { afterEach, describe, expect, it } from "vitest";
import { createApp } from "../src/app.js";
import { loadConfig } from "../src/config.js";
import { GatewayError, HttpGateway } from "../src/gateway.js";
import { toResult } from "../src/results.js";
import { seed } from "../src/seed.js";
import { MemoryStore } from "../src/store.js";
import { ALPHA, enrol, makeHarness, rowsFor } from "./helpers/harness.js";

const webDist = fileURLToPath(new URL("./fixtures/web", import.meta.url));

describe("config", () => {
  it("has defaults and treats an empty value as unset", () => {
    const c = loadConfig({ PORT: "", WEB_DIST: "", PORTAL_TEST_RESET: "", SESSION_TTL_MIN: "abc" });
    expect(c).toMatchObject({
      port: 3000,
      gatewayUrl: "http://localhost:8080",
      rpId: "localhost",
      rpOrigin: "http://localhost:3000",
      rpName: "Lab portal",
      enrolCode: "synthetic-demo-code",
      webDist: undefined,
      sessionTtlMin: 30,
      testReset: false,
    });
  });

  it("reads overrides, and the reset flag only when exactly 1", () => {
    const c = loadConfig({ PORT: "4000", GATEWAY_URL: "http://gateway:8080/", WEB_DIST: "dist", PORTAL_TEST_RESET: "1" });
    expect(c).toMatchObject({ port: 4000, gatewayUrl: "http://gateway:8080", webDist: "dist", testReset: true });
    expect(loadConfig({ PORTAL_TEST_RESET: "true" }).testReset).toBe(false);
  });
});

describe("test reset route", () => {
  it("the test reset route exists only when enabled", async () => {
    const off = makeHarness();
    expect((await request(off.app).post("/api/test/reset")).status).toBe(404);
    expect(makeHarness({ PORTAL_TEST_RESET: "" }).config.testReset).toBe(false);

    const on = makeHarness({ PORTAL_TEST_RESET: "1" });
    const alpha = await enrol(on, "alpha");
    const beta = await enrol(on, "beta");
    await beta.agent.post("/api/consents").send({ clinicianId: "u-drsilva" });
    await alpha.agent.get("/api/results");
    expect(on.store.credentials.size).toBe(2);
    expect(on.store.consents).toHaveLength(1);
    expect(on.store.audit.length).toBeGreaterThan(0);

    expect((await request(on.app).post("/api/test/reset")).status).toBe(204);
    expect(on.store.credentials.size).toBe(0);
    expect(on.store.consents).toHaveLength(0);
    expect(on.store.audit).toHaveLength(0);
    expect(on.store.sessions.size).toBe(0);
    expect(on.store.users.size).toBe(4);
    await alpha.agent.get("/api/me").expect(401);
  });
});

describe("request handling", () => {
  it("answers health without a session", async () => {
    const h = makeHarness();
    const res = await request(h.app).get("/api/health");
    expect(res.body).toEqual({ status: "ok" });
    expect(h.store.audit).toHaveLength(0);
  });

  it("refuses a body that is not JSON with 415", async () => {
    const h = makeHarness();
    const bad = await request(h.app).post("/api/auth/login/options").set("content-type", "text/plain").send("x=1");
    expect(bad.status).toBe(415);
    const form = await request(h.app).post("/api/consents").type("form").send({ clinicianId: "u-drsilva" });
    expect(form.status).toBe(415);
    expect((await request(h.app).post("/api/auth/login/options")).status).toBe(200);
    expect((await request(h.app).delete("/api/consents/x").set("content-type", "text/plain").send("zz")).status).toBe(415);
  });

  it("serves the web build and falls back to index.html outside /api", async () => {
    const h = makeHarness({ WEB_DIST: webDist });
    expect((await request(h.app).get("/asset.txt")).text).toBe("asset body\n");
    const spa = await request(h.app).get("/consents/deep/link");
    expect(spa.status).toBe(200);
    expect(spa.text).toContain("synthetic portal");
    expect((await request(h.app).get("/api/nothing")).status).toBe(404);
    expect((await request(h.app).get("/api/health")).status).toBe(200);
    // without WEB_DIST nothing is served
    expect((await request(makeHarness().app).get("/")).status).toBe(404);
  });
});

describe("HttpGateway", () => {
  let server: Server | undefined;
  afterEach(async () => {
    if (server?.listening) await new Promise((r) => server!.close(r));
    server = undefined;
  });

  const listen = async (handler: Parameters<typeof createServer>[1]) => {
    server = createServer(handler);
    await new Promise<void>((r) => server!.listen(0, "127.0.0.1", r));
    return `http://127.0.0.1:${(server.address() as AddressInfo).port}`;
  };
  const closePort = async (handler: Parameters<typeof createServer>[1]) => {
    const url = await listen(handler);
    await new Promise((r) => server!.close(r));
    return url;
  };

  it("asks /fhir/Observation?patient=<id> and unwraps the Bundle", async () => {
    const seen: string[] = [];
    const url = await listen((req, res) => {
      seen.push(`${req.method} ${req.url}`);
      res.setHeader("content-type", "application/fhir+json");
      res.end(JSON.stringify({ resourceType: "Bundle", type: "searchset", entry: [{ resource: rowsFor(ALPHA)[0] }, {}] }));
    });
    const got = await new HttpGateway(url + "/").observationsFor(ALPHA);
    expect(seen).toEqual([`GET /fhir/Observation?patient=${ALPHA}`]);
    expect(got).toHaveLength(1);
    expect(got[0]!.id).toBe("MSG00001-1-1");
  });

  it("returns nothing for a Bundle without entries", async () => {
    const url = await listen((_req, res) => res.end("{}"));
    expect(await new HttpGateway(url).observationsFor("x")).toEqual([]);
  });

  it("fails with GatewayError on a 500, on a body that is not JSON and on a closed port", async () => {
    const fail = await listen((_req, res) => {
      res.statusCode = 500;
      res.end("no");
    });
    await expect(new HttpGateway(fail).observationsFor("x")).rejects.toBeInstanceOf(GatewayError);
    await expect(new HttpGateway(fail).observationsFor("x")).rejects.toThrow(/500/);
    await new Promise((r) => server!.close(r));

    const junk = await listen((_req, res) => res.end("<html>"));
    await expect(new HttpGateway(junk).observationsFor("x")).rejects.toThrow(/not a FHIR bundle/);
    await new Promise((r) => server!.close(r));

    const closed = await closePort((_req, res) => res.end("{}"));
    await expect(new HttpGateway(closed).observationsFor("x")).rejects.toBeInstanceOf(GatewayError);
  });

  it("the route answers 502 when the gateway is down", async () => {
    const down = await closePort((_req, res) => res.end("{}"));
    const store = new MemoryStore();
    seed(store);
    const config = loadConfig({});
    const app = createApp({ config, store, gateway: new HttpGateway(down) });
    const { agent } = await enrol({ app, store, config } as unknown as Parameters<typeof enrol>[0], "alpha");
    const res = await agent.get("/api/results");
    expect(res.status).toBe(502);
    expect(res.body.error).toMatch(/not reachable/);
  });
});

describe("toResult", () => {
  it("reads a quantity with its range and flag", () => {
    const r = toResult(rowsFor(ALPHA)[2]!);
    expect(r).toMatchObject({
      id: "MSG00001-1-3",
      value: 452,
      unit: "10*3/uL",
      low: 150,
      high: 450,
      flag: "H",
      status: "final",
      effective: "2026-11-30T12:00:00-03:00",
    });
    expect(r.loinc).toBeTruthy();
    expect(r.test).toBeTruthy();
  });

  it("reads a string value", () => {
    const r = toResult({ id: "s", status: "final", code: { text: "Culture" }, valueString: "no growth" });
    expect(r).toMatchObject({ test: "Culture", loinc: null, value: "no growth", unit: "", low: null, high: null, flag: null });
  });

  it("reads a codeable concept value, by text and by coding display", () => {
    expect(toResult({ valueCodeableConcept: { text: "Positive" } }).value).toBe("Positive");
    expect(toResult({ valueCodeableConcept: { coding: [{ display: "Negative" }] } }).value).toBe("Negative");
  });

  it("copes with a missing range, value and code", () => {
    const r = toResult({ id: "x", valueQuantity: { value: 1, unit: "u" }, referenceRange: [{}] });
    expect(r).toMatchObject({ test: "Unknown test", value: 1, low: null, high: null, status: "unknown", effective: null });
    expect(toResult({}).value).toBeNull();
    expect(toResult({}).id).toBe("");
  });
});
