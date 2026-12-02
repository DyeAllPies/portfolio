// Loads the built WebAssembly module and holds it to the shared fixture table.
// Build first: wasm-pack build rust-hl7 --target web --release --out-dir pkg --out-name hl7_validator
import { test } from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { initSync, validate_oru } from "../pkg/hl7_validator.js";

const wasmBytes = readFileSync(
  new URL("../pkg/hl7_validator_bg.wasm", import.meta.url),
);
initSync({ module: wasmBytes });

const cases = JSON.parse(
  readFileSync(
    new URL(
      "../../gateway/tests/LabGateway.Tests/Fixtures/validator-cases.json",
      import.meta.url,
    ),
    "utf8",
  ),
);

function expected(c) {
  if (c.parseError !== null && c.parseError !== undefined) {
    return {
      code: "AR",
      issues: [{ location: "message", message: c.parseError }],
    };
  }
  return { code: c.issues.length === 0 ? "AA" : "AE", issues: c.issues };
}

for (const c of cases) {
  test(c.name, () => {
    assert.deepEqual(JSON.parse(validate_oru(c.message)), expected(c));
  });
}
