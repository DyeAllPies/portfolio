import { readFileSync } from "node:fs";
import request from "supertest";
import { createApp } from "../../src/app.js";
import { loadConfig, type Config } from "../../src/config.js";
import type { FhirGateway, Observation } from "../../src/gateway.js";
import { seed } from "../../src/seed.js";
import { MemoryStore } from "../../src/store.js";
import { SoftAuthenticator } from "./softAuthenticator.js";

export const ALPHA = "pat-SYNTHMRN-SYN000123";
export const BETA = "pat-SYNTHMRN-SYN000456";

const bundle = JSON.parse(
  readFileSync(new URL("../fixtures/observations.json", import.meta.url), "utf8"),
) as { entry: { resource: Observation }[] };

export function rowsFor(patientId: string): Observation[] {
  return bundle.entry.map((e) => ({ ...e.resource, subject: { reference: `Patient/${patientId}` } }));
}

export class FakeGateway implements FhirGateway {
  calls: string[] = [];
  /** also answer with another patient's rows, as a faulty gateway might */
  leakFrom: string | null = null;
  failure: Error | null = null;

  async observationsFor(patientId: string): Promise<Observation[]> {
    this.calls.push(patientId);
    if (this.failure) throw this.failure;
    return [...rowsFor(patientId), ...(this.leakFrom ? rowsFor(this.leakFrom) : [])];
  }
}

export interface Harness {
  app: ReturnType<typeof createApp>;
  store: MemoryStore;
  gateway: FakeGateway;
  config: Config;
  clock: { t: number };
}

export function makeHarness(env: Record<string, string> = {}): Harness {
  const config = loadConfig(env);
  const store = new MemoryStore();
  seed(store);
  const gateway = new FakeGateway();
  const clock = { t: Date.parse("2026-12-01T10:00:00Z") };
  const app = createApp({ config, store, gateway, now: () => clock.t });
  return { app, store, gateway, config, clock };
}

export const handleOf = (userId: string) => Buffer.from(userId, "utf8").toString("base64url");

/** Enrols a seeded user with a software passkey and returns the signed-in agent. */
export async function enrol(h: Harness, username: string) {
  const agent = request.agent(h.app);
  const auth = new SoftAuthenticator(h.config.rpOrigin, h.config.rpId);
  const opts = await agent
    .post("/api/auth/register/options")
    .send({ username, enrolmentCode: h.config.enrolCode })
    .expect(200);
  const res = await agent
    .post("/api/auth/register/verify")
    .send({ challengeId: opts.body.challengeId, response: auth.register(opts.body.options) });
  if (res.status !== 201) throw new Error(`enrol failed: ${res.status} ${JSON.stringify(res.body)}`);
  return { agent, auth, user: res.body.user as { id: string }, res };
}

/** Signs in with an existing passkey on a fresh agent. */
export async function login(h: Harness, auth: SoftAuthenticator, userId: string) {
  const agent = request.agent(h.app);
  const opts = await agent.post("/api/auth/login/options").send({}).expect(200);
  const body = { challengeId: opts.body.challengeId, response: auth.authenticate(opts.body.options, handleOf(userId)) };
  const res = await agent.post("/api/auth/login/verify").send(body);
  return { agent, res, body };
}
