// In-browser pre-upload check for the panel's Send page.
//
// The page loads the Rust validator (rust-hl7/, built to WebAssembly) and runs
// it on the message when the form is submitted. A rejected message shows its
// issues in the page and is not posted. The gateway's own check stays the
// authority: whenever the module cannot be loaded or throws, the form posts as
// it did before this file existed.
//
// Plain ES module: the browser runs it through <script type="module">, and
// tests/js/precheck.test.mjs imports it under node with fake objects.

const CODES = ['AA', 'AE', 'AR'];

export function formatIssue(issue) {
  return `${issue.location}: ${issue.message}`;
}

// validate: text -> JSON string, {"code":"AA|AE|AR","issues":[{location,message}]}.
// The text is trimmed first, as the server's TrimStrings middleware trims the
// message before the gateway sees it. Anything that is not a verdict (a throw,
// bad JSON, an unknown code) counts as no check: ok, skipped.
export function precheck(text, validate) {
  let verdict;
  try {
    verdict = JSON.parse(validate(String(text).trim()));
  } catch {
    return { ok: true, issues: [], skipped: true };
  }
  if (!verdict || !CODES.includes(verdict.code) || !Array.isArray(verdict.issues)) {
    return { ok: true, issues: [], skipped: true };
  }
  return { ok: verdict.code === 'AA', issues: verdict.issues };
}

// The wasm-bindgen "web" glue: default export starts the module (it fetches
// the .wasm that sits beside the glue), validate_oru is the check.
export async function loadValidator(glueUrl) {
  try {
    const mod = await import(glueUrl);
    await mod.default();
    return (text) => mod.validate_oru(text);
  } catch {
    return null;
  }
}

function show(box, issues) {
  const doc = box.ownerDocument;
  const n = issues.length;
  const heading = doc.createElement('strong');
  heading.textContent = `The browser check found ${n} problem${n === 1 ? '' : 's'}. Nothing was sent.`;
  const list = doc.createElement('ul');
  for (const issue of issues) {
    const li = doc.createElement('li');
    li.textContent = formatIssue(issue);
    list.append(li);
  }
  box.textContent = '';
  box.append(heading, list);
  box.hidden = false;
}

export function attach(form, textarea, box, validate) {
  form.addEventListener('submit', (event) => {
    const result = precheck(textarea.value, validate);
    if (result.ok) {
      box.textContent = '';
      box.hidden = true;
      return;
    }
    event.preventDefault();
    show(box, result.issues);
  });
}

export async function start(doc) {
  const form = doc.querySelector('form[data-hl7-precheck]');
  const textarea = form && form.querySelector('textarea[name="message"]');
  const box = doc.getElementById('hl7-precheck');
  if (!form || !textarea || !box) return null;
  const validate = await loadValidator(form.dataset.glue);
  if (!validate) return null;
  attach(form, textarea, box, validate);
  return validate;
}

if (typeof document !== 'undefined') start(document);
