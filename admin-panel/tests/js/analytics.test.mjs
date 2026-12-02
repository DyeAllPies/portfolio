import { test } from 'node:test';
import assert from 'node:assert/strict';
import { createAnalytics, boot, CONSENT_KEY, VARIANT_KEY } from '../../public/js/analytics.js';

const ID = 'G-TEST123456';

function fakeStorage(initial = {}) {
  const m = new Map(Object.entries(initial));
  return {
    getItem: (k) => (m.has(k) ? m.get(k) : null),
    setItem: (k, v) => { m.set(k, String(v)); },
    dump: () => Object.fromEntries(m),
  };
}

function fakeWorld(storageInit) {
  const appended = [];
  const doc = {
    createElement: (tag) => ({ tag }),
    head: { appendChild: (el) => appended.push(el) },
  };
  return { doc, win: {}, appended, storage: fakeStorage(storageInit) };
}

// what a real gtag pushes is the arguments object; compare it as an array
const sent = (win) => (win.dataLayer || []).map((a) => Array.from(a));
const sentEvents = (win) => sent(win).filter((a) => a[0] === 'event').map((a) => a[1]);

function make(storageInit, extra = {}) {
  const w = fakeWorld(storageInit);
  const a = createAnalytics({ id: ID, doc: w.doc, win: w.win, storage: w.storage, ...extra });
  return { a, ...w };
}

test('no valid measurement id: inert, touches nothing', () => {
  for (const id of ['', undefined, 'UA-1234', 'G-"><script>', 'G-ab']) {
    const w = fakeWorld();
    const a = createAnalytics({ id, doc: w.doc, win: w.win, storage: w.storage });
    a.init();
    a.track('patient_opened');
    a.setConsent(true);
    assert.equal(a.enabled, false);
    assert.equal(w.appended.length, 0);
    assert.equal(w.win.dataLayer, undefined);
    assert.deepEqual(w.storage.dump(), {});
    assert.equal(a.pending().length, 0);
  }
});

test('before consent: events are queued, nothing is sent or loaded', () => {
  const { a, win, appended } = make();
  a.init();
  a.track('patient_opened');
  a.track('message_uploaded');
  a.track('upload_rejected', { issue_count: 2 });
  assert.equal(a.consent(), null);
  assert.deepEqual(a.pending().map((e) => e.name), ['patient_opened', 'message_uploaded', 'upload_rejected']);
  assert.equal(win.gtag, undefined);
  assert.equal(win.dataLayer, undefined);
  assert.equal(appended.length, 0);
});

test('accept: the tag loads, then the queued events are sent in order', () => {
  const { a, win, appended, storage } = make();
  a.track('patient_opened');
  a.track('upload_rejected', { issue_count: 2 });
  a.setConsent(true);
  assert.equal(appended.length, 1);
  assert.equal(appended[0].src, `https://www.googletagmanager.com/gtag/js?id=${ID}`);
  assert.equal(sent(win)[0][0], 'js');
  assert.equal(sent(win).find((x) => x[0] === 'config')[1], ID);
  assert.deepEqual(sentEvents(win), ['patient_opened', 'upload_rejected']);
  assert.deepEqual(sent(win).at(-1), ['event', 'upload_rejected', { issue_count: 2 }]);
  assert.equal(a.pending().length, 0);
  assert.equal(storage.dump()[CONSENT_KEY], 'granted');
  a.track('message_uploaded');
  assert.deepEqual(sentEvents(win), ['patient_opened', 'upload_rejected', 'message_uploaded']);
});

test('decline: the queue is dropped, later events are ignored, no tag', () => {
  const { a, win, appended, storage } = make();
  a.track('patient_opened');
  a.setConsent(false);
  a.track('message_uploaded');
  assert.equal(a.pending().length, 0);
  assert.equal(appended.length, 0);
  assert.equal(win.gtag, undefined);
  assert.equal(win[`ga-disable-${ID}`], true);
  assert.equal(storage.dump()[CONSENT_KEY], 'denied');
});

test('a stored choice is honoured on the next page', () => {
  const denied = make({ [CONSENT_KEY]: 'denied' });
  denied.a.init();
  denied.a.track('patient_opened');
  assert.equal(denied.a.pending().length, 0);
  assert.equal(denied.appended.length, 0);

  const granted = make({ [CONSENT_KEY]: 'granted' });
  granted.a.track('patient_opened');
  granted.a.init();
  assert.equal(granted.appended.length, 1);
  assert.deepEqual(sentEvents(granted.win), ['patient_opened']);
});

test('only the three named events are accepted', () => {
  const { a } = make();
  a.track('purchase');
  a.track('page_view');
  assert.equal(a.pending().length, 0);
});

test('variant: control without consent, sticky 50/50 split with it', () => {
  const none = make({}, { random: () => 0.99 });
  assert.equal(none.a.variant(), 'A');
  assert.equal(VARIANT_KEY in none.storage.dump(), false);

  const b = make({ [CONSENT_KEY]: 'granted' }, { random: () => 0.7 });
  assert.equal(b.a.variant(), 'B');
  assert.equal(b.storage.dump()[VARIANT_KEY], 'B');
  const again = createAnalytics({ id: ID, doc: b.doc, win: b.win, storage: b.storage, random: () => 0.1 });
  assert.equal(again.variant(), 'B');

  const a = make({ [CONSENT_KEY]: 'granted' }, { random: () => 0.2 });
  assert.equal(a.a.variant(), 'A');
});

test('the variant goes to GA4 as a user property, once consent is given', () => {
  const { a, win } = make({}, { random: () => 0.9 });
  a.setConsent(true);
  assert.deepEqual(sent(win).find((x) => x[0] === 'set'), ['set', 'user_properties', { upload_variant: 'B' }]);
});

test('a forced variant shows the layout, and only A or B is taken', () => {
  assert.equal(make({}, { forcedVariant: 'B' }).a.variant(), 'B');
  assert.equal(make({}, { forcedVariant: 'C' }).a.variant(), 'A');
});

test('blocked storage does not break the wrapper', () => {
  const w = fakeWorld();
  const storage = { getItem() { throw new Error('blocked'); }, setItem() { throw new Error('blocked'); } };
  const a = createAnalytics({ id: ID, doc: w.doc, win: w.win, storage });
  a.track('patient_opened');
  a.setConsent(true);
  assert.deepEqual(sentEvents(w.win), ['patient_opened']);
});

function fakePage({ cfg, storageInit, search = '' }) {
  const w = fakeWorld(storageInit);
  const listeners = {};
  const buttons = ['granted', 'denied'].map((choice) => ({
    dataset: { analyticsChoice: choice },
    addEventListener: (ev, fn) => { listeners[choice] = fn; },
  }));
  const banner = { hidden: true, querySelectorAll: () => buttons };
  const form = { attrs: {}, setAttribute(k, v) { this.attrs[k] = v; } };
  const reopen = { addEventListener: (ev, fn) => { listeners.reopen = fn; } };
  const doc = {
    ...w.doc,
    getElementById: (id) => ({
      'analytics-config': cfg === null ? null : { textContent: JSON.stringify(cfg) },
      'analytics-banner': banner,
    })[id] || null,
    querySelector: (sel) => ({ '[data-upload-form]': form, '[data-analytics-reopen]': reopen })[sel] || null,
  };
  const win = { localStorage: w.storage, location: { search } };
  return { doc, win, banner, form, listeners, appended: w.appended, storage: w.storage };
}

const cfg = { id: ID, events: [{ name: 'patient_opened', params: {} }, { name: 'bogus' }] };

test('boot: first visit shows the banner and sends nothing', () => {
  const p = fakePage({ cfg });
  const a = boot(p.doc, p.win);
  assert.equal(p.banner.hidden, false);
  assert.deepEqual(a.pending().map((e) => e.name), ['patient_opened']);
  assert.equal(p.appended.length, 0);
  assert.equal(p.win.dataLayer, undefined);
  assert.equal(p.form.attrs['data-variant'], 'A');
});

test('boot: accept hides the banner, sends the queue and applies the variant', () => {
  const p = fakePage({ cfg });
  boot(p.doc, p.win);
  p.listeners.granted();
  assert.equal(p.banner.hidden, true);
  assert.deepEqual(sentEvents(p.win), ['patient_opened']);
  assert.match(p.form.attrs['data-variant'], /^[AB]$/);
});

test('boot: decline hides the banner and sends nothing; reopen shows it again', () => {
  const p = fakePage({ cfg });
  boot(p.doc, p.win);
  p.listeners.denied();
  assert.equal(p.banner.hidden, true);
  assert.equal(p.win.dataLayer, undefined);
  p.listeners.reopen();
  assert.equal(p.banner.hidden, false);
});

test('boot: no config element, or no id, leaves the page alone', () => {
  const none = fakePage({ cfg: null });
  assert.equal(boot(none.doc, none.win), null);
  const p = fakePage({ cfg: { id: '', events: [] } });
  boot(p.doc, p.win);
  assert.equal(p.banner.hidden, true);
  assert.equal(p.form.attrs['data-variant'], undefined);
});

test('boot: ?variant=B previews the layout without consent', () => {
  const p = fakePage({ cfg, search: '?variant=B' });
  boot(p.doc, p.win);
  assert.equal(p.form.attrs['data-variant'], 'B');
  assert.equal(p.win.dataLayer, undefined);
});

test('boot: a stored choice keeps the banner hidden', () => {
  const p = fakePage({ cfg, storageInit: { [CONSENT_KEY]: 'granted' } });
  boot(p.doc, p.win);
  assert.equal(p.banner.hidden, true);
  assert.deepEqual(sentEvents(p.win), ['patient_opened']);
});
