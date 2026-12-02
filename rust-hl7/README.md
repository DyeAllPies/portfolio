# rust-hl7

An HL7 v2 parser and ORU^R01 validator in Rust. It gives the verdicts of the
C# lab gateway's validator, and compiles to WebAssembly so a browser can run it.

The C# gateway is the authority. One fixture table,
`gateway/tests/LabGateway.Tests/Fixtures/validator-cases.json` (an array of
`{name, message, parseError, issues}`), is read by the gateway's C# test, by
`cargo test` here and by the Node test of the built WebAssembly module, so the
three give the same answers on every case in it. The table is a regression
guard over its cases, not a proof of parity beyond them.

## Commands

From the repository root:

```
cd rust-hl7 && cargo test
wasm-pack build rust-hl7 --target web --release --out-dir pkg --out-name hl7_validator
node --test "rust-hl7/js/*.test.mjs"
```

The build needs the `wasm32-unknown-unknown` target and `wasm-pack`. `pkg/` is
build output and is not committed.

## JSON shape

The module exports one function, `validate_oru(text)`, and returns a JSON
string:

```
{"code":"AE","issues":[{"location":"MSH-9","message":"..."}]}
```

`code` is `AA` (accepted), `AE` (validation issues) or `AR` (parse error, with
one issue at location `message`). `issues` is always present and is `[]` when
empty. The same string comes from `verdict_json` in the Rust crate.

All sample data is synthetic.
