// Integration test: drop an HL7 file in the edge agent's folder, read the FHIR result from the
// composed gateway. Needs Docker; runs only with EDGE_COMPOSE_TEST=1.
import { test } from "node:test";
import assert from "node:assert/strict";
import { execFileSync } from "node:child_process";
import { readFileSync } from "node:fs";
import { fileURLToPath } from "node:url";

const root = fileURLToPath(new URL("../..", import.meta.url));
const base = "http://127.0.0.1:18080";
const patient = "pat-SYNTHMRN-SYN000123";
const compose = ["compose", "-p", "edge-it", "-f", "compose.yaml"];

function docker(args, input) {
  return execFileSync("docker", [...compose, ...args], {
    cwd: root,
    env: { ...process.env, GATEWAY_PORT: "18080" },
    maxBuffer: 256 * 1024 * 1024,
    input,
    encoding: "utf8",
  });
}

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

async function get(path) {
  // A ref'd timer keeps the event loop alive and bounds a request the proxy accepted but nobody answers.
  const ctl = new AbortController();
  const timer = setTimeout(() => ctl.abort(), 5000);
  try {
    const res = await fetch(base + path, { signal: ctl.signal });
    return { status: res.status, body: await res.text() };
  } catch (e) {
    return { status: 0, body: String(e) };
  } finally {
    clearTimeout(timer);
  }
}

// Polls until ok(res) holds; fails with the last status and body after capMs.
async function poll(label, path, ok, capMs) {
  const t0 = Date.now();
  let last;
  for (;;) {
    last = await get(path);
    const elapsed = Date.now() - t0;
    console.log(`${label}: ${last.status} after ${elapsed} ms`);
    if (ok(last)) return last;
    if (elapsed >= capMs) assert.fail(`${label} timed out: last status ${last.status}, body ${last.body}`);
    await sleep(1000);
  }
}

test("agent forwards a dropped HL7 message to the gateway over mTLS",
  { skip: !process.env.EDGE_COMPOSE_TEST, timeout: 900000 }, async () => {
    const sample = readFileSync(new URL("../../gateway/samples/oru_r01_cbc_glucose.hl7", import.meta.url));
    let failed = true;
    try {
      docker(["down", "-v", "--remove-orphans"]);
      docker(["up", "-d", "--build", "edge-agent"]);

      await poll("health", "/health", (r) => r.status === 200, 90000);

      const before = await get(`/fhir/Patient/${patient}`);
      assert.equal(before.status, 404, `patient present before the drop: ${before.body}`);

      docker(["exec", "-T", "edge-agent", "sh", "-c",
        "cat > /drop/.incoming && mv /drop/.incoming /drop/edge-it.hl7"], sample);

      const obs = await poll("observations", `/fhir/Observation?patient=${patient}`,
        (r) => r.status === 200 && JSON.parse(r.body).total === 4, 45000);
      const bundle = JSON.parse(obs.body);
      assert.equal(bundle.total, 4);

      const pat = await get(`/fhir/Patient/${patient}`);
      assert.equal(pat.status, 200, pat.body);
      assert.equal(JSON.parse(pat.body).resourceType, "Patient");

      const resources = (bundle.entry ?? []).map((e) => e.resource);
      const hb = resources.find((o) => o.code?.coding?.[0]?.code === "718-7");
      assert.ok(hb, "no Observation with code 718-7");
      assert.equal(hb.valueQuantity.value, 10.9);

      const t0 = Date.now();
      let status = "";
      while (Date.now() - t0 <= 10000) {
        status = docker(["exec", "-T", "edge-agent", "edge-agent", "status", "-spool", "/spool"]);
        console.log(`status: ${status.trim()} after ${Date.now() - t0} ms`);
        if (status.includes("pending=0 rejected=0")) break;
        await sleep(1000);
      }
      assert.match(status, /pending=0 rejected=0/);
      failed = false;
    } finally {
      if (failed) {
        try { console.log(docker(["logs", "--no-color", "gateway", "edge-agent"])); } catch (e) { console.log(String(e)); }
      }
      docker(["down", "-v", "--remove-orphans"]);
    }
  });
