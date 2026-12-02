// Consent-gated GA4 wrapper for the clinic panel.
//
// Nothing is sent, and the Google tag is not even loaded, until the visitor
// accepts the banner. Before that, events wait in an in-memory queue; on
// "Decline" the queue is dropped. With no valid measurement id the wrapper is
// inert: no banner, no storage access, no script.
//
// Plain ES module: the browser runs it through <script type="module">, and
// tests/js/analytics.test.mjs imports it under node with fake objects.

export const EVENTS = ['message_uploaded', 'upload_rejected', 'patient_opened'];
export const CONSENT_KEY = 'analytics.consent';
export const VARIANT_KEY = 'analytics.variant';
const ID_RE = /^G-[A-Z0-9]{6,12}$/;
const GTAG_SRC = 'https://www.googletagmanager.com/gtag/js?id=';

export function validId(id) {
  return typeof id === 'string' && ID_RE.test(id);
}

function read(storage, key) {
  try { return storage ? storage.getItem(key) : null; } catch { return null; }
}

function write(storage, key, value) {
  try { if (storage) storage.setItem(key, value); } catch { /* storage blocked: the choice lasts one page */ }
}

export function createAnalytics({ id, doc, win, storage, random = Math.random, forcedVariant = null }) {
  const enabled = validId(id);
  let queue = [];
  let loaded = false;
  let consent = null;
  if (enabled) {
    const stored = read(storage, CONSENT_KEY);
    consent = stored === 'granted' || stored === 'denied' ? stored : null;
  }

  function variant() {
    if (forcedVariant === 'A' || forcedVariant === 'B') return forcedVariant;
    if (!enabled || consent !== 'granted') return 'A';
    const stored = read(storage, VARIANT_KEY);
    if (stored === 'A' || stored === 'B') return stored;
    const assigned = random() < 0.5 ? 'A' : 'B';
    write(storage, VARIANT_KEY, assigned);
    return assigned;
  }

  function flush() {
    const batch = queue;
    queue = [];
    for (const e of batch) win.gtag('event', e.name, e.params);
  }

  function load() {
    if (loaded) return;
    loaded = true;
    win.dataLayer = win.dataLayer || [];
    win.gtag = function gtag() { win.dataLayer.push(arguments); };
    const script = doc.createElement('script');
    script.async = true;
    script.src = GTAG_SRC + id;
    doc.head.appendChild(script);
    win.gtag('js', new Date());
    win.gtag('set', 'user_properties', { upload_variant: variant() });
    win.gtag('config', id, { allow_google_signals: false, allow_ad_personalization_signals: false });
    flush();
  }

  return {
    enabled,
    consent: () => consent,
    variant,
    pending: () => queue.slice(),
    track(name, params = {}) {
      if (!enabled || consent === 'denied' || !EVENTS.includes(name)) return;
      queue.push({ name, params });
      if (consent === 'granted' && loaded) flush();
    },
    init() {
      if (enabled && consent === 'granted') load();
    },
    setConsent(granted) {
      if (!enabled) return;
      consent = granted ? 'granted' : 'denied';
      write(storage, CONSENT_KEY, consent);
      if (granted) {
        load();
      } else {
        queue = [];
        win['ga-disable-' + id] = true;
      }
    },
  };
}

export function boot(doc, win) {
  const el = doc.getElementById('analytics-config');
  if (!el) return null;
  let cfg;
  try { cfg = JSON.parse(el.textContent); } catch { return null; }
  let storage = null;
  try { storage = win.localStorage; } catch { /* blocked */ }
  const forced = new URLSearchParams(win.location.search).get('variant');
  const a = createAnalytics({ id: cfg.id, doc, win, storage, forcedVariant: forced });
  if (!a.enabled) return a;

  const banner = doc.getElementById('analytics-banner');
  const form = doc.querySelector('[data-upload-form]');
  const applyVariant = () => { if (form) form.setAttribute('data-variant', a.variant()); };

  for (const e of Array.isArray(cfg.events) ? cfg.events : []) a.track(e.name, e.params || {});
  a.init();
  applyVariant();

  const show = () => { if (banner) banner.hidden = false; };
  if (a.consent() === null) show();
  if (banner) {
    for (const b of banner.querySelectorAll('[data-analytics-choice]')) {
      b.addEventListener('click', () => {
        a.setConsent(b.dataset.analyticsChoice === 'granted');
        banner.hidden = true;
        applyVariant();
      });
    }
  }
  const reopen = doc.querySelector('[data-analytics-reopen]');
  if (reopen) reopen.addEventListener('click', show);
  return a;
}

if (typeof document !== 'undefined') boot(document, window);
