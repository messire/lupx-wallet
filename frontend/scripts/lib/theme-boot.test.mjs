// The pre-paint boot and the theme bundles must stay in sync with src/app/themes/themes.json (ADR-0015 §3).
// Fails CI (`npm run check:boundaries:test`) when src/index.html or angular.json were not regenerated — fix with
// `npm run theme:boot`. Also runs the generated script against a fake document to check its behaviour.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { existsSync, readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import vm from 'node:vm';
import { applyBootToIndexHtml, applyStylesToAngularJson, renderBootScript, validateCatalog } from './theme-boot.mjs';

const frontendRoot = resolve(import.meta.dirname, '..', '..');
const catalog = JSON.parse(readFileSync(resolve(frontendRoot, 'src/app/themes/themes.json'), 'utf8'));

test('themes.json is a valid registry', () => {
  assert.deepEqual(validateCatalog(catalog), []);
});

test('src/index.html contains the boot block generated from themes.json (run `npm run theme:boot`)', () => {
  const html = readFileSync(resolve(frontendRoot, 'src/index.html'), 'utf8');
  assert.equal(html, applyBootToIndexHtml(html, catalog));
});

test('angular.json builds one non-injected bundle per theme (run `npm run theme:boot`)', () => {
  const angularJson = JSON.parse(readFileSync(resolve(frontendRoot, 'angular.json'), 'utf8'));
  assert.deepEqual(angularJson, applyStylesToAngularJson(angularJson, catalog));
});

test('every registry theme has its folder with theme.definition.ts and theme.scss', () => {
  for (const theme of catalog.themes) {
    for (const file of ['theme.definition.ts', 'theme.scss']) {
      assert.ok(existsSync(resolve(frontendRoot, 'src/app/themes', theme.id, file)), `src/app/themes/${theme.id}/${file} is missing`);
    }
  }
});

test('validateCatalog rejects a broken registry', () => {
  const broken = {
    storageKey: 'k',
    defaultTheme: 'draft',
    migrations: { gone: 'missing', draft: 'draft' },
    themes: [{ id: 'Draft', label: '', description: 'x', colorScheme: 'sepia', statusBarColor: 'red', released: 'yes' }],
  };
  const problems = validateCatalog(broken).join('\n');
  assert.match(problems, /not kebab-case/);
  assert.match(problems, /colorScheme/);
  assert.match(problems, /statusBarColor/);
  assert.match(problems, /released must be a boolean/);
  assert.match(problems, /label and description/);
  assert.match(problems, /defaultTheme "draft" must be a released theme/);
  assert.match(problems, /migration target "missing"/);
});

// ---- behaviour of the generated script -------------------------------------------------------------------------

const TEST_CATALOG = {
  storageKey: 'lw.theme.v2',
  defaultTheme: 'indigo-glass',
  migrations: { 'premium-fintech': 'indigo-glass' },
  themes: [
    { id: 'indigo-glass', label: 'I', description: 'i', colorScheme: 'dark', statusBarColor: '#1c2147', released: true },
    { id: 'solarpunk', label: 'S', description: 's', colorScheme: 'light', statusBarColor: '#f4f1e6', released: true },
    { id: 'noir', label: 'N', description: 'n', colorScheme: 'dark', statusBarColor: '#111111', released: false },
  ],
};

function runBoot({ storage = {}, storageThrows = false, reducedMotion = false } = {}) {
  const attributes = {};
  const style = {};
  const meta = { content: '#1c2147', setAttribute: (name, value) => (meta[name] = value) };
  const appended = [];
  const store = { ...storage };
  const localStorage = {
    getItem: (key) => {
      if (storageThrows) throw new Error('blocked');
      return key in store ? store[key] : null;
    },
    setItem: (key, value) => {
      if (storageThrows) throw new Error('blocked');
      store[key] = String(value);
    },
  };
  const makeLink = () => {
    const link = { attrs: {}, setAttribute: (name, value) => (link.attrs[name] = value) };
    return link;
  };
  const document = {
    documentElement: { setAttribute: (name, value) => (attributes[name] = value), style },
    querySelector: (selector) => (selector === 'meta[name="theme-color"]' ? meta : null),
    createElement: () => makeLink(),
    head: { appendChild: (node) => appended.push(node) },
  };
  const window = { matchMedia: (query) => ({ matches: reducedMotion && query === '(prefers-reduced-motion: reduce)' }) };
  vm.runInNewContext(renderBootScript(TEST_CATALOG), { document, localStorage, window });
  return { attributes, style, meta, link: appended[0], store };
}

test('boot: no stored value → default theme, its colours, its stylesheet, motion full', () => {
  const { attributes, style, meta, link } = runBoot();
  assert.equal(attributes['data-theme'], 'indigo-glass');
  assert.equal(attributes['data-motion'], 'full');
  assert.equal(style.colorScheme, 'dark');
  assert.equal(meta.content, '#1c2147');
  assert.equal(link.id, 'lw-theme-css');
  assert.equal(link.href, 'theme-indigo-glass.css');
  assert.equal(link.attrs['data-theme-id'], 'indigo-glass');
  assert.equal(link.attrs.blocking, 'render');
});

test('boot: a stored released theme is applied with its colour scheme and status bar', () => {
  const { attributes, style, meta, link } = runBoot({ storage: { 'lw.theme.v2': 'solarpunk' } });
  assert.equal(attributes['data-theme'], 'solarpunk');
  assert.equal(style.colorScheme, 'light');
  assert.equal(meta.content, '#f4f1e6');
  assert.equal(link.href, 'theme-solarpunk.css');
});

test('boot: premium-fintech migrates to indigo-glass and the stored value is rewritten', () => {
  const { attributes, store } = runBoot({ storage: { 'lw.theme.v2': 'premium-fintech' } });
  assert.equal(attributes['data-theme'], 'indigo-glass');
  assert.equal(store['lw.theme.v2'], 'indigo-glass');
});

test('boot: unknown and unreleased ids give the default; unreleased is allowed in preview mode', () => {
  assert.equal(runBoot({ storage: { 'lw.theme.v2': 'neon' } }).attributes['data-theme'], 'indigo-glass');
  assert.equal(runBoot({ storage: { 'lw.theme.v2': 'noir' } }).attributes['data-theme'], 'indigo-glass');
  assert.equal(runBoot({ storage: { 'lw.theme.v2': 'noir', 'lw.theme.preview': '1' } }).attributes['data-theme'], 'noir');
  assert.equal(runBoot({ storage: { 'lw.theme.v2': 'toString' } }).attributes['data-theme'], 'indigo-glass');
});

test('boot: storage failure → default theme without an error', () => {
  const { attributes, link } = runBoot({ storageThrows: true });
  assert.equal(attributes['data-theme'], 'indigo-glass');
  assert.equal(link.href, 'theme-indigo-glass.css');
});

test('boot: stylesheet error falls back to the default theme and marks the link', () => {
  const { attributes, link, meta } = runBoot({ storage: { 'lw.theme.v2': 'solarpunk' } });
  link.onerror();
  assert.equal(link.attrs['data-state'], 'error');
  assert.equal(attributes['data-theme'], 'indigo-glass');
  assert.equal(meta.content, '#1c2147');
});

test('boot: motion level from storage; prefers-reduced-motion forces off', () => {
  assert.equal(runBoot({ storage: { 'lw.motion.v1': 'full' } }).attributes['data-motion'], 'full');
  assert.equal(runBoot({ storage: { 'lw.motion.v1': 'bogus' } }).attributes['data-motion'], 'full');
  assert.equal(runBoot({ storage: { 'lw.motion.v1': 'min' } }).attributes['data-motion'], 'full');
  assert.equal(runBoot({ storage: { 'lw.motion.v1': 'off' } }).attributes['data-motion'], 'off');
  assert.equal(runBoot({ storage: { 'lw.motion.v1': 'full' }, reducedMotion: true }).attributes['data-motion'], 'off');
});
