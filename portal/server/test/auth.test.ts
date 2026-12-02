import { generateAuthenticationOptions, generateRegistrationOptions, verifyAuthenticationResponse, verifyRegistrationResponse } from "@simplewebauthn/server";
import request from "supertest";
import { describe, expect, it } from "vitest";
import { ALPHA, enrol, handleOf, login, makeHarness } from "./helpers/harness.js";
import { SoftAuthenticator } from "./helpers/softAuthenticator.js";

describe("SoftAuthenticator", () => {
  it("SoftAuthenticator verifies against the real verifiers (register then authenticate)", async () => {
    const origin = "http://localhost:3000";
    const rpID = "localhost";
    const auth = new SoftAuthenticator(origin, rpID);
    const regOptions = await generateRegistrationOptions({ rpName: "t", rpID, userName: "x", attestationType: "none" });
    const reg = await verifyRegistrationResponse({
      response: auth.register(regOptions),
      expectedChallenge: regOptions.challenge,
      expectedOrigin: origin,
      expectedRPID: rpID,
    });
    expect(reg.verified).toBe(true);
    const cred = reg.registrationInfo!.credential;
    const authOptions = await generateAuthenticationOptions({ rpID });
    const got = await verifyAuthenticationResponse({
      response: auth.authenticate(authOptions),
      expectedChallenge: authOptions.challenge,
      expectedOrigin: origin,
      expectedRPID: rpID,
      credential: cred,
    });
    expect(got.verified).toBe(true);
    expect(got.authenticationInfo.newCounter).toBe(1);
  });
});

describe("sign-in", () => {
  it("registers, signs out and signs in again with the passkey", async () => {
    const h = makeHarness();
    const { agent, auth, user } = await enrol(h, "alpha");
    expect((await agent.get("/api/me")).body).toMatchObject({ id: "u-alpha", role: "patient", patientId: ALPHA });
    await agent.post("/api/auth/logout").expect(204);
    await agent.get("/api/me").expect(401);
    const again = await login(h, auth, user.id);
    expect(again.res.status).toBe(200);
    expect((await again.agent.get("/api/me")).body.username).toBe("alpha");
    expect(h.store.credentialsFor("u-alpha")[0]!.counter).toBe(1);
    expect(h.store.audit.map((a) => a.action)).toContain("auth.login");
  });

  it("a challenge works once", async () => {
    const h = makeHarness();
    const { auth, user } = await enrol(h, "alpha");
    auth.counter = -1; // a passkey whose counter stays 0: only the challenge itself stops a replay
    const first = await login(h, auth, user.id);
    expect(first.res.status).toBe(200);
    const replay = await request(h.app).post("/api/auth/login/verify").send(first.body);
    expect(replay.status).toBe(401);

    // expired: the injected clock moves past the five minute lifetime
    const agent = request.agent(h.app);
    const opts = await agent.post("/api/auth/login/options").send({}).expect(200);
    const response = auth.authenticate(opts.body.options, handleOf(user.id));
    h.clock.t += 5 * 60 * 1000 + 1;
    const late = await agent.post("/api/auth/login/verify").send({ challengeId: opts.body.challengeId, response });
    expect(late.status).toBe(401);
    expect(h.store.audit.filter((a) => a.action === "auth.login.failed")).toHaveLength(2);
  });

  it("rejects a wrong challenge, an unknown credential, a bad handle and malformed input", async () => {
    const h = makeHarness();
    const { auth, user } = await enrol(h, "alpha");
    const post = (b: unknown) => request(h.app).post("/api/auth/login/verify").send(b as object);

    expect((await post({})).status).toBe(401);
    expect((await post({ challengeId: "nope", response: {} })).status).toBe(401);

    const o1 = (await request(h.app).post("/api/auth/login/options").send({})).body;
    expect((await post({ challengeId: o1.challengeId, response: "x" })).status).toBe(401);

    const o2 = (await request(h.app).post("/api/auth/login/options").send({})).body;
    const stranger = new SoftAuthenticator(h.config.rpOrigin, h.config.rpId);
    expect((await post({ challengeId: o2.challengeId, response: stranger.authenticate(o2.options) })).status).toBe(401);

    const o3 = (await request(h.app).post("/api/auth/login/options").send({})).body;
    expect((await post({ challengeId: o3.challengeId, response: auth.authenticate(o3.options, handleOf("u-beta")) })).status).toBe(401);

    // signed over a different challenge than the one issued
    const o4 = (await request(h.app).post("/api/auth/login/options").send({})).body;
    const o5 = (await request(h.app).post("/api/auth/login/options").send({})).body;
    expect((await post({ challengeId: o4.challengeId, response: auth.authenticate(o5.options, handleOf(user.id)) })).status).toBe(401);

    // a registration challenge is not a login challenge
    const reg = await request(h.app).post("/api/auth/register/options").send({ username: "beta", enrolmentCode: h.config.enrolCode });
    expect((await post({ challengeId: reg.body.challengeId, response: auth.authenticate(reg.body.options) })).status).toBe(401);

    // no user handle is accepted too (the credential id alone identifies the key)
    const o6 = (await request(h.app).post("/api/auth/login/options").send({})).body;
    expect((await post({ challengeId: o6.challengeId, response: auth.authenticate(o6.options) })).status).toBe(200);
  });

  it("enrolment needs the code", async () => {
    const h = makeHarness();
    const post = (b: object) => request(h.app).post("/api/auth/register/options").send(b);
    expect((await post({ username: "alpha", enrolmentCode: "wrong" })).status).toBe(403);
    expect((await post({ username: "alpha" })).status).toBe(403);
    expect((await post({ username: "nobody", enrolmentCode: h.config.enrolCode })).status).toBe(403);
    expect((await request(h.app).post("/api/auth/register/options").send([1])).status).toBe(403);
    expect((await post({ username: "alpha", enrolmentCode: h.config.enrolCode })).status).toBe(200);
  });

  it("a second passkey needs a session", async () => {
    const h = makeHarness();
    const { agent } = await enrol(h, "alpha");
    // signed out, the user already has a passkey, even with the right code
    const anon = await request(h.app)
      .post("/api/auth/register/options")
      .send({ username: "alpha", enrolmentCode: h.config.enrolCode });
    expect(anon.status).toBe(403);
    // with the session and no code
    const second = await agent.post("/api/auth/register/options").send({ username: "alpha" });
    expect(second.status).toBe(200);
    expect(second.body.options.excludeCredentials).toHaveLength(1);
    const auth2 = new SoftAuthenticator(h.config.rpOrigin, h.config.rpId);
    const done = await agent
      .post("/api/auth/register/verify")
      .send({ challengeId: second.body.challengeId, response: auth2.register(second.body.options) });
    expect(done.status).toBe(201);
    expect(h.store.credentialsFor("u-alpha")).toHaveLength(2);
    // a session cannot add a passkey to someone else
    expect((await agent.post("/api/auth/register/options").send({ username: "beta" })).status).toBe(403);
  });

  it("an enrolment challenge cannot add a passkey after the user has enrolled", async () => {
    const h = makeHarness();
    const attacker = request.agent(h.app);
    const mine = new SoftAuthenticator(h.config.rpOrigin, h.config.rpId);
    const early = (
      await attacker.post("/api/auth/register/options").send({ username: "alpha", enrolmentCode: h.config.enrolCode })
    ).body;
    await enrol(h, "alpha");
    const res = await attacker
      .post("/api/auth/register/verify")
      .send({ challengeId: early.challengeId, response: mine.register(early.options) });
    expect(res.status).toBe(403);
    expect(res.headers["set-cookie"]).toBeUndefined();
    expect(h.store.credentialsFor("u-alpha")).toHaveLength(1);
    expect(h.store.audit.map((a) => a.action)).toContain("auth.register.denied");
  });

  it("two enrolments in flight for one user leave one passkey", async () => {
    const h = makeHarness();
    const code = { username: "alpha", enrolmentCode: h.config.enrolCode };
    const a = (await request(h.app).post("/api/auth/register/options").send(code)).body;
    const b = (await request(h.app).post("/api/auth/register/options").send(code)).body;
    const authA = new SoftAuthenticator(h.config.rpOrigin, h.config.rpId);
    const authB = new SoftAuthenticator(h.config.rpOrigin, h.config.rpId);
    const [ra, rb] = await Promise.all([
      request(h.app).post("/api/auth/register/verify").send({ challengeId: a.challengeId, response: authA.register(a.options) }),
      request(h.app).post("/api/auth/register/verify").send({ challengeId: b.challengeId, response: authB.register(b.options) }),
    ]);
    expect([ra.status, rb.status].sort()).toEqual([201, 403]);
    expect(h.store.credentialsFor("u-alpha")).toHaveLength(1);
    expect(h.store.audit.map((e) => e.action)).toContain("auth.register.denied");
  });

  it("the sign counter must increase", async () => {
    const h = makeHarness();
    const { auth, user } = await enrol(h, "alpha");
    expect((await login(h, auth, user.id)).res.status).toBe(200);
    expect((await login(h, auth, user.id)).res.status).toBe(200);
    expect(h.store.credentialsFor("u-alpha")[0]!.counter).toBe(2);
    // a clone that signs with an older counter value
    auth.counter = 0;
    const stale = await login(h, auth, user.id);
    expect(stale.res.status).toBe(401);
    expect(h.store.credentialsFor("u-alpha")[0]!.counter).toBe(2);
    expect(h.store.audit.filter((a) => a.action === "auth.login.failed")).toHaveLength(1);
  });

  it("rejects a bad registration", async () => {
    const h = makeHarness();
    const agent = request.agent(h.app);
    const opts = (await agent.post("/api/auth/register/options").send({ username: "alpha", enrolmentCode: h.config.enrolCode })).body;
    const auth = new SoftAuthenticator(h.config.rpOrigin, h.config.rpId);
    expect((await agent.post("/api/auth/register/verify").send({ challengeId: "x", response: {} })).status).toBe(401);
    const other = (await agent.post("/api/auth/register/options").send({ username: "alpha", enrolmentCode: h.config.enrolCode })).body;
    // answered for the wrong challenge
    const bad = await agent.post("/api/auth/register/verify").send({ challengeId: opts.challengeId, response: auth.register(other.options) });
    expect(bad.status).toBe(401);
    // a registration challenge for one user cannot be finished inside another's session
    const { agent: betaAgent } = await enrol(h, "beta");
    const mixed = await betaAgent.post("/api/auth/register/verify").send({ challengeId: other.challengeId, response: auth.register(other.options) });
    expect(mixed.status).toBe(403);
    expect(h.store.credentials.size).toBe(1);
  });

  it("cookie flags", async () => {
    const h = makeHarness();
    const { res } = await enrol(h, "alpha");
    const cookie = (res.headers["set-cookie"] as unknown as string[])[0]!;
    expect(cookie).toMatch(/^portal_sid=[A-Za-z0-9_-]{43};/);
    expect(cookie).toContain("HttpOnly");
    expect(cookie).toContain("SameSite=Strict");
    expect(cookie).toContain("Path=/");
    expect(cookie).not.toContain("Secure");

    const s = makeHarness({ RP_ORIGIN: "https://portal.example.test", RP_ID: "portal.example.test" });
    const secure = await enrol(s, "alpha");
    expect((secure.res.headers["set-cookie"] as unknown as string[])[0]).toContain("Secure");
  });

  it("a session expires", async () => {
    const h = makeHarness({ SESSION_TTL_MIN: "10" });
    const { agent } = await enrol(h, "alpha");
    await agent.get("/api/me").expect(200);
    h.clock.t += 10 * 60_000 + 1;
    await agent.get("/api/me").expect(401);
    expect(h.store.sessions.size).toBe(0);
  });

  it("logout ends the session and clears the cookie", async () => {
    const h = makeHarness();
    const { agent } = await enrol(h, "alpha");
    const out = await agent.post("/api/auth/logout");
    expect(out.status).toBe(204);
    expect((out.headers["set-cookie"] as unknown as string[])[0]).toContain("portal_sid=;");
    expect(h.store.sessions.size).toBe(0);
    expect((await request(h.app).post("/api/auth/logout")).status).toBe(204);
  });
});
