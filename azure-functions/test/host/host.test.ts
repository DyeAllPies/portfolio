/** Runs against the real Functions host and gateway: `docker compose up -d --build` first. */
import { readFileSync } from "node:fs";
import { join } from "node:path";

const API = "http://127.0.0.1:17071/api";
const GATEWAY = "http://127.0.0.1:18080";
const PATIENT = "pat-SYNTHMRN-SYN000123";

async function waitForHealth(): Promise<void> {
  const deadline = Date.now() + 120_000;
  let last = "no answer";
  while (Date.now() < deadline) {
    try {
      const res = await fetch(`${API}/health`, { signal: AbortSignal.timeout(5000) });
      await res.body?.cancel();
      if (res.status === 200) return;
      last = `status ${res.status}`;
    } catch (e) {
      last = String(e);
    }
    await new Promise((resolve) => setTimeout(resolve, 1000));
  }
  throw new Error(`the Functions host did not become healthy: ${last}`);
}

async function send(message: string): Promise<void> {
  const res = await fetch(`${GATEWAY}/hl7/oru`, {
    method: "POST",
    headers: { "Content-Type": "x-application/hl7-v2+er7" },
    body: message,
  });
  const text = await res.text();
  if (!res.ok) throw new Error(`the gateway refused the message: ${res.status} ${text}`);
}

async function get(path: string): Promise<{ status: number; body: any }> {
  const res = await fetch(`${API}${path}`);
  return { status: res.status, body: await res.json() };
}

describe("Functions host", () => {
  beforeAll(async () => {
    await waitForHealth();
    const first = readFileSync(join(__dirname, "../../../gateway/samples/oru_r01_cbc_glucose.hl7"), "utf8");
    await send(first);
    await send(
      first
        .replace("MSG00001", "MSG00002")
        .replace("|10.9|", "|11.8|")
        .split("20261130120000")
        .join("20261207120000"),
    );
  });

  it("summarizes the patient's latest results", async () => {
    const { status, body } = await get(`/patients/${PATIENT}/summary`);
    expect(status).toBe(200);
    expect(body).toMatchObject({ resultCount: 8, analyteCount: 4, abnormalCount: 2, criticalCount: 0 });
  });

  it("gives the hemoglobin trend", async () => {
    const { status, body } = await get(`/patients/${PATIENT}/trends/718-7`);
    expect(status).toBe(200);
    expect(body.points.map((p: { value: number }) => p.value)).toEqual([10.9, 11.8]);
    expect(body).toMatchObject({ delta: 0.9, direction: "up" });
  });

  it("answers 404 for an unknown patient and 400 for a bad code", async () => {
    expect((await get("/patients/nobody/summary")).status).toBe(404);
    expect((await get(`/patients/${PATIENT}/trends/abc`)).status).toBe(400);
  });
});
