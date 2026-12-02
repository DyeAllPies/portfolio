import { api, ApiError } from "./api";
import { mockFetch } from "./test/mockFetch";

describe("api", () => {
  it("api (a) sends credentials same-origin, a JSON header and a body only when given", async () => {
    const fetchMock = mockFetch({
      "GET /api/consents": { body: [] },
      "POST /api/consents": { status: 201, body: { id: "c-1" } },
    });
    await api.consents();
    await api.grantConsent("u-drsilva");
    const [, get] = fetchMock.mock.calls[0];
    const [, post] = fetchMock.mock.calls[1];
    expect(get).toMatchObject({ credentials: "same-origin", headers: { "Content-Type": "application/json" } });
    expect(get).not.toHaveProperty("body");
    expect(post).toMatchObject({ credentials: "same-origin" });
    expect(post?.body).toBe(JSON.stringify({ clinicianId: "u-drsilva" }));
  });

  it("api (b) me() returns null on 401 and rethrows a 500", async () => {
    mockFetch({ "GET /api/me": { status: 401, body: { error: "Sign in required" } } });
    expect(await api.me()).toBeNull();
    mockFetch({ "GET /api/me": { status: 500, body: { error: "boom" } } });
    await expect(api.me()).rejects.toMatchObject({ status: 500, message: "boom" });
  });

  it("api (c) a non-2xx throws ApiError with the server's error text, else the status text", async () => {
    mockFetch({ "GET /api/results": { status: 403, body: { error: "Forbidden here" } } });
    const err = await api.results().catch((e) => e);
    expect(err).toBeInstanceOf(ApiError);
    expect(err).toMatchObject({ status: 403, message: "Forbidden here" });

    mockFetch({ "GET /api/results": { status: 502, raw: "<html>bad gateway</html>" } });
    const plain = await api.results().catch((e) => e);
    expect(plain).toBeInstanceOf(ApiError);
    expect(plain.status).toBe(502);
    expect(plain.message).not.toContain("html");
  });

  it("api (d) a 204 resolves undefined", async () => {
    mockFetch({ "POST /api/auth/logout": { status: 204 } });
    await expect(api.logout()).resolves.toBeUndefined();
  });

  it("api (e) patientResults URL-encodes the id", async () => {
    const fetchMock = mockFetch({ "GET /api/patients/p%2Fa%20b/results": { body: { patientId: "p/a b", displayName: "X", results: [] } } });
    await api.patientResults("p/a b");
    expect(fetchMock.mock.calls[0][0]).toBe("/api/patients/p%2Fa%20b/results");
  });

  it("api (f) the remaining calls hit their paths with the right method and body", async () => {
    const fetchMock = mockFetch({
      "POST /api/auth/login/options": { body: { challengeId: "ch-1", options: {} } },
      "POST /api/auth/login/verify": { body: { user: {} } },
      "POST /api/auth/register/options": { body: { challengeId: "ch-2", options: {} } },
      "POST /api/auth/register/verify": { status: 201, body: { user: {} } },
      "GET /api/clinicians": { body: [] },
      "DELETE /api/consents/c-1": { body: {} },
      "GET /api/export": { body: { a: 1 } },
      "GET /api/audit/mine": { body: [] },
      "GET /api/patients": { body: [] },
      "GET /api/audit": { body: [] },
    });
    await api.loginOptions();
    await api.loginVerify("ch-1", { id: "x" });
    await api.registerOptions("alpha", "code");
    await api.registerVerify("ch-2", { id: "y" });
    await api.clinicians();
    await api.revokeConsent("c-1");
    expect(await api.exportData()).toEqual({ a: 1 });
    await api.auditMine();
    await api.patients();
    await api.audit();
    const bodies = fetchMock.mock.calls.map(([, init]) => init?.body);
    expect(bodies[0]).toBe("{}");
    expect(bodies[1]).toBe(JSON.stringify({ challengeId: "ch-1", response: { id: "x" } }));
    expect(bodies[2]).toBe(JSON.stringify({ username: "alpha", enrolmentCode: "code" }));
    expect(fetchMock).toHaveBeenCalledTimes(10);
  });
});
