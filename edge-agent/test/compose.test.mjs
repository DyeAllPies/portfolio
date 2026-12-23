// Integration test: drop an HL7 file in the edge agent's folder, read the FHIR result from the
// composed gateway. Needs Docker; runs only with EDGE_COMPOSE_TEST=1.
import { test } from "node:test";
import assert from "node:assert/strict";
import { execFileSync, spawnSync } from "node:child_process";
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

      // Read both streams of the agent's logs.
      const logs = spawnSync("docker", [...compose, "logs", "--no-color", "edge-agent"], {
        cwd: root, env: { ...process.env, GATEWAY_PORT: "18080" }, encoding: "utf8", maxBuffer: 64 * 1024 * 1024,
      });
      const agentLog = `${logs.stdout}\n${logs.stderr}`;
      const handshake = agentLog.split("\n").find((l) => l.includes("tls handshake"));
      console.log(`agent log: ${handshake}`);
      assert.ok(handshake, `no tls handshake line in the agent log: ${agentLog}`);
      assert.match(handshake, /server_cert_sig=ML-DSA-65/);
      assert.match(handshake, /pq=required/);
      assert.match(handshake, /groups_offered=X25519MLKEM768/);

      // Independent readings taken in the agent container against the live gateway.
      const sclient = docker(["exec", "-T", "edge-agent", "sh", "-c",
        "echo | openssl s_client -connect gateway:5001 -tls1_3 -alpn h2 -groups X25519MLKEM768 " +
        "-CAfile /certs/ca.crt -cert /certs/agent.crt -key /certs/agent.key 2>&1"]);
      assert.match(sclient, /Negotiated TLS1\.3 group: X25519MLKEM768/);
      assert.match(sclient, /Peer signature type: mldsa65/);
      assert.match(sclient, /Verification: OK/);
      for (const name of ["ca", "gateway", "agent"]) {
        const text = docker(["exec", "-T", "edge-agent", "openssl", "x509", "-in", `/certs/${name}.crt`, "-noout", "-text"]);
        const first = text.split("\n").find((l) => l.includes("Signature Algorithm:"));
        assert.match(first ?? "", /Signature Algorithm: ML-DSA-65/, `${name}.crt: ${first}`);
      }
      const verify = docker(["exec", "-T", "edge-agent", "openssl", "verify", "-CAfile", "/certs/ca.crt",
        "/certs/gateway.crt", "/certs/agent.crt"]);
      assert.equal(verify.split("\n").filter((l) => /: OK$/.test(l.trim())).length, 2, verify);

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
