import { test } from 'node:test';
import assert from 'node:assert/strict';
import { existsSync, readFileSync } from 'node:fs';
import { pathToFileURL } from 'node:url';
import { formatIssue, precheck, attach, loadValidator } from '../../public/js/hl7-precheck.js';

const here = (rel) => new URL(rel, import.meta.url);
const GLUE = here('../../public/wasm/hl7_validator.js');
const WASM = here('../../public/wasm/hl7_validator_bg.wasm');
const BUILT = existsSync(GLUE) && existsSync(WASM);
const SKIP = BUILT ? false : 'the WebAssembly build is absent: wasm-pack build rust-hl7 --target web --release --out-dir ../admin-panel/public/wasm --out-name hl7_validator';

const verdict = (code, issues = []) => () => JSON.stringify({ code, issues });
const ISSUE = { location: 'MSH-9', message: 'Message type must be ORU^R01.' };

// Fake DOM: an element keeps its text and children; setting innerHTML is a failure.
function el(tag) {
  return {
    tag, hidden: false, text: '', children: [],
    get textContent() { return this.text; },
    set textContent(v) { this.text = String(v); if (v === '') this.children = []; },
    set innerHTML(v) { throw new Error(`innerHTML used on <${tag}>: ${v}`); },
    append(...nodes) { this.children.push(...nodes); },
  };
}
function fakePage(value, validate) {
  const doc = { createElement: el };
  const box = el('div');
  box.ownerDocument = doc;
  box.hidden = true;
  const listeners = [];
  const form = { addEventListener: (type, fn) => listeners.push([type, fn]) };
  const textarea = { value };
  attach(form, textarea, box, validate);
  const submit = () => {
    let prevented = 0;
    for (const [type, fn] of listeners) if (type === 'submit') fn({ preventDefault: () => { prevented += 1; } });
    return prevented;
  };
  return { box, textarea, submit };
}
const liTexts = (box) => box.children[1].children.map((li) => li.textContent);

test('formatIssue joins the location and the message', () => {
  assert.equal(formatIssue(ISSUE), 'MSH-9: Message type must be ORU^R01.');
});

test('precheck: AA is ok with no issues', () => {
  assert.deepEqual(precheck('MSH|x', verdict('AA')), { ok: true, issues: [] });
});

test('precheck: AE is not ok and carries the issues', () => {
  assert.deepEqual(precheck('MSH|x', verdict('AE', [ISSUE])), { ok: false, issues: [ISSUE] });
});

test('precheck: AR is not ok with the one parse issue', () => {
  const parse = { location: 'message', message: 'empty' };
  assert.deepEqual(precheck('', verdict('AR', [parse])), { ok: false, issues: [parse] });
});

test('precheck: the validator gets the trimmed text', () => {
  let seen = null;
  precheck('  \r\nMSH|x\r\n\t ', (t) => { seen = t; return JSON.stringify({ code: 'AA', issues: [] }); });
  assert.equal(seen, 'MSH|x');
});

test('precheck: a validator that throws or returns no verdict is no check', () => {
  const skipped = { ok: true, issues: [], skipped: true };
  assert.deepEqual(precheck('MSH|x', () => { throw new Error('boom'); }), skipped);
  assert.deepEqual(precheck('MSH|x', () => 'not json'), skipped);
  assert.deepEqual(precheck('MSH|x', () => JSON.stringify({ code: 'ZZ', issues: [] })), skipped);
  assert.deepEqual(precheck('MSH|x', () => JSON.stringify({ code: 'AE' })), skipped);
});

test('attach: an AE verdict stops the submit and lists the issues', () => {
  const p = fakePage('MSH|x', verdict('AE', [ISSUE, { location: 'PID-3', message: 'A patient identifier is required.' }]));
  assert.equal(p.submit(), 1);
  assert.equal(p.box.hidden, false);
  assert.equal(p.box.children[0].textContent, 'The browser check found 2 problems. Nothing was sent.');
  assert.deepEqual(liTexts(p.box), ['MSH-9: Message type must be ORU^R01.', 'PID-3: A patient identifier is required.']);
});

test('attach: one problem reads in the singular', () => {
  const p = fakePage('MSH|x', verdict('AE', [ISSUE]));
  p.submit();
  assert.equal(p.box.children[0].textContent, 'The browser check found 1 problem. Nothing was sent.');
});

test('attach: an AA verdict lets the submit through and clears an earlier list', () => {
  const p = fakePage('MSH|x', verdict('AA'));
  p.box.hidden = false;
  p.box.textContent = 'old';
  assert.equal(p.submit(), 0);
  assert.equal(p.box.hidden, true);
  assert.equal(p.box.textContent, '');
});

test('attach: a second submit after a fix posts, and the box is hidden again', () => {
  let code = 'AE';
  const validate = () => JSON.stringify({ code, issues: code === 'AE' ? [ISSUE] : [] });
  const p = fakePage('MSH|x', validate);
  assert.equal(p.submit(), 1);
  assert.equal(p.box.hidden, false);
  code = 'AA';
  assert.equal(p.submit(), 0);
  assert.equal(p.box.hidden, true);
  assert.equal(p.box.children.length, 0);
});

test('attach: a validator that throws does not stop the post', () => {
  const p = fakePage('MSH|x', () => { throw new Error('boom'); });
  assert.equal(p.submit(), 0);
  assert.equal(p.box.hidden, true);
});

test('attach: markup in an issue lands as text, never as HTML', () => {
  const evil = '<script>alert(1)</script><img src=x onerror=alert(1)>';
  const p = fakePage('MSH|x', verdict('AE', [{ location: 'MSH-3', message: evil }]));
  assert.equal(p.submit(), 1);
  assert.deepEqual(liTexts(p.box), [`MSH-3: ${evil}`]);
});

test('loadValidator: a URL that does not exist gives null', async () => {
  assert.equal(await loadValidator(pathToFileURL('/no/such/dir/hl7_validator.js').href), null);
});

let real = null;
async function realValidator() {
  if (!real) {
    const mod = await import(GLUE.href);
    mod.initSync({ module: readFileSync(WASM) });
    real = mod.validate_oru;
  }
  return real;
}
const sample = (rel) => readFileSync(here(rel), 'utf8');

test('real module: the gateway sample is accepted', { skip: SKIP }, async () => {
  const r = precheck(sample('../../../gateway/samples/oru_r01_cbc_glucose.hl7'), await realValidator());
  assert.deepEqual(r, { ok: true, issues: [] });
});

test('real module: the same message as an ADT is refused at MSH-9', { skip: SKIP }, async () => {
  const text = sample('../../../gateway/samples/oru_r01_cbc_glucose.hl7').replace('ORU^R01', 'ADT^A01');
  const r = precheck(text, await realValidator());
  assert.equal(r.ok, false);
  assert.ok(r.issues.some((i) => i.location === 'MSH-9'), JSON.stringify(r.issues));
});

test('real module: the malformed sample is refused', { skip: SKIP }, async () => {
  const r = precheck(sample('../../../engine/samples/oru_malformed.hl7'), await realValidator());
  assert.equal(r.ok, false);
  console.log(r.issues.map(formatIssue).join('\n'));
});
