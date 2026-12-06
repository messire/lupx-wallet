// Visual capture of every screen on deterministic API fixtures (issue #21, stage B — density pass on all screens).
//
//   node scripts/visual/capture-screens.mjs --base http://localhost:4200 --out ../tmp/visual/b-after
//
// Options (all optional):
//   --base       app origin (default http://localhost:4200; a production build served with SPA fallback works too)
//   --out        output folder (default visual-screens)
//   --themes     comma list of registry ids, or `all` (default: the released themes of src/app/themes/themes.json)
//   --states     comma list of fixture states (default full,empty; see screens-fixtures.mjs)
//   --screens    comma list of screen ids to capture (default: all, see SCREENS / FORMS below)
//   --viewports  comma list of viewport ids (default desktop-1440,mobile-390)
//   --extra 1    also capture extra-320, extra-768, extra-1024, desktop-1920
//
// For each theme × viewport × state × screen it saves `${theme}_${viewport}_${state}_${screen}_viewport.png` and
// `_full.png` (100% scale, deviceScaleFactor 1, ru-RU, Europe/Belgrade, clock fixed to 2026-11-30) and appends the
// measured geometry to metrics.json. Form shots (`form-*`) open the screen's main create form/dialog; they are taken
// only in the `full` state and on desktop-1440 / mobile-390. The API is answered by screens-fixtures.mjs through
// request interception — no backend. Set PW_CHROMIUM to use a specific Chromium binary.

import { chromium } from '@playwright/test';
import { mkdir, writeFile } from 'node:fs/promises';
import path from 'node:path';
import { THEME_PREVIEW_STORAGE_KEY, THEME_STORAGE_KEY, captureThemes, needsPreview } from './themes.mjs';
import { STATES, TODAY, fixtureFor } from './screens-fixtures.mjs';

const args = Object.fromEntries(
  process.argv.slice(2).reduce((pairs, value, index, all) => (value.startsWith('--') ? [...pairs, [value.slice(2), all[index + 1]]] : pairs), []),
);
const base = (args.base ?? 'http://localhost:4200').replace(/\/$/, '');
const out = path.resolve(args.out ?? 'visual-screens');
const themes = captureThemes(args.themes);
const states = (args.states ?? Object.keys(STATES).join(',')).split(',');
const screenFilter = args.screens ? new Set(args.screens.split(',')) : null;

const ALL_VIEWPORTS = [
  { id: 'desktop-1440', width: 1440, height: 1000, mobile: false },
  { id: 'mobile-390', width: 390, height: 844, mobile: true },
  { id: 'extra-320', width: 320, height: 800, mobile: true, extra: true },
  { id: 'extra-768', width: 768, height: 1024, mobile: false, extra: true },
  { id: 'extra-1024', width: 1024, height: 900, mobile: false, extra: true },
  { id: 'desktop-1920', width: 1920, height: 1080, mobile: false, extra: true },
];
const viewports = ALL_VIEWPORTS.filter((v) =>
  args.viewports ? args.viewports.split(',').includes(v.id) : !v.extra || (args.extra && args.extra !== '0'),
);
const FORM_VIEWPORTS = new Set(['desktop-1440', 'mobile-390']);

// ------------------------------------------------------------------ screens

/** Picks an option of an app-select (custom combobox) inside `scope`. */
async function pickSelect(page, scope, value) {
  const trigger = page.locator(`${scope} .app-select__trigger`).first();
  if ((await trigger.count()) === 0) return false;
  await trigger.click();
  const option = page.locator(`.app-listbox__option[data-value="${value}"]`).first();
  try {
    await option.waitFor({ timeout: 5000 });
  } catch {
    process.stdout.write(`  ! option ${value} not found in ${scope}\n`);
    await page.keyboard.press('Escape');
    return false;
  }
  await option.click();
  return true;
}

async function waitForDialog(page) {
  await page.locator('dialog.app-dialog[open]').first().waitFor({ timeout: 5000 }).catch(() => process.stdout.write('  ! no open dialog\n'));
}

const SCREENS = [
  { id: 'dashboard', path: '/dashboard' },
  { id: 'liquidity', path: '/dashboard/liquidity' },
  { id: 'wallets', path: '/wallets' },
  {
    id: 'wallet-detail',
    path: '/wallets?wallet=w-main',
    states: ['full'],
    prepare: waitForDialog,
  },
  { id: 'operations', path: '/operations' },
  { id: 'transfers', path: '/operations/transfers' },
  { id: 'planning', path: '/planning' },
  { id: 'budgets', path: '/planning/budgets' },
  { id: 'loans', path: '/obligations/loans' },
  { id: 'creditors', path: '/obligations/creditors' },
  { id: 'funds', path: '/funds' },
  // Detail drawers opened by their query parameter (the loan one shows the payment schedule).
  { id: 'debt-fund-detail', path: '/funds?fundId=d-1', states: ['full'], prepare: waitForDialog },
  { id: 'loan-detail', path: '/obligations/loans?loanId=l-1', states: ['full'], prepare: waitForDialog },
  { id: 'fund-detail', path: '/funds?fundId=f-2', states: ['full'], prepare: waitForDialog },
  { id: 'forecast', path: '/analytics/forecast' },
  {
    id: 'balance-history',
    path: '/analytics/balance',
    prepare: async (page, state) => {
      if (state !== 'full') return;
      if (!(await pickSelect(page, '.wallet-picker', 'w-main'))) return;
      await settle(page);
      await page.getByRole('button', { name: 'Показать', exact: true }).click();
      await page.locator('.segmented.presets .segmented__item').nth(1).click(); // «30 дней»
    },
  },
  {
    id: 'total-on-date',
    path: '/analytics/total',
    prepare: async (page, state) => {
      if (state !== 'full') return;
      const input = page.locator('form.inline-form .app-date-input__text').first();
      await input.fill('31.10.2026');
      await input.press('Tab');
      await page.locator('form.inline-form button[type="submit"]').first().click();
    },
  },
  { id: 'settings-appearance', path: '/settings/appearance' },
  { id: 'reference-data', path: '/settings/reference-data' },
  { id: 'exchange-rates', path: '/settings/exchange-rates' },
  { id: 'audit', path: '/settings/audit?entityType=Wallet&entityId=w-main' },
  { id: 'login', path: '/login', auth: false },
];

/** Main create form of a screen: the page-heading button that opens it. */
const FORMS = [
  { id: 'form-wallet', path: '/wallets', button: 'Добавить кошелек' },
  { id: 'form-operation', path: '/operations', button: 'Добавить операцию' },
  { id: 'form-transfer', path: '/operations/transfers', button: 'Добавить перевод' },
  { id: 'form-plan', path: '/planning', button: 'Добавить план' },
  { id: 'form-budget', path: '/planning/budgets', button: 'Создать бюджет' },
  { id: 'form-loan', path: '/obligations/loans', button: 'Добавить кредит' },
  { id: 'form-fund', path: '/funds', button: 'Создать фонд' },
].map((form) => ({
  ...form,
  states: ['full'],
  viewports: FORM_VIEWPORTS,
  prepare: async (page) => {
    await page.getByRole('button', { name: form.button }).first().click();
    await page.locator('dialog.app-dialog[open]').first().waitFor({ timeout: 5000 });
  },
}));

const screens = [...SCREENS, ...FORMS].filter((s) => !screenFilter || screenFilter.has(s.id));

// ------------------------------------------------------------------ measuring

/** Geometry for the density pass, measured from the live DOM (runs in the page). */
function measure() {
  const px = (value) => Math.round(parseFloat(value) * 10) / 10;
  const boxOf = (el) => {
    if (!el) return null;
    const r = el.getBoundingClientRect();
    return { x: Math.round(r.x), y: Math.round(r.y + window.scrollY), width: Math.round(r.width), height: Math.round(r.height) };
  };
  const visible = (el) => {
    const r = el.getBoundingClientRect();
    const s = getComputedStyle(el);
    return r.width > 0 && r.height > 0 && s.visibility !== 'hidden' && s.display !== 'none';
  };
  const spacing = (s, prop) => ({
    top: px(s[`${prop}Top`]),
    right: px(s[`${prop}Right`]),
    bottom: px(s[`${prop}Bottom`]),
    left: px(s[`${prop}Left`]),
  });
  const heights = (selector, root = document, limit = 12) =>
    [...root.querySelectorAll(selector)].filter(visible).slice(0, limit).map((el) => Math.round(el.getBoundingClientRect().height));
  const summary = (list) => (list.length ? { count: list.length, min: Math.min(...list), max: Math.max(...list), values: list } : { count: 0 });

  const dialog = [...document.querySelectorAll('dialog.app-dialog[open]')].find(visible) ?? null;
  const root = dialog ?? document.querySelector('.page') ?? document.body;
  const pageEl = document.querySelector('.page');
  const pageStyle = pageEl ? getComputedStyle(pageEl) : null;
  const heading = [...root.querySelectorAll('h1, h2')].find(visible) ?? null;

  // Top-level card-like containers: shared app-card, v2 screen panels/metrics, journal table/filter cards,
  // feature cards. "Top-level" — not nested in another container of the same set.
  const CARD = '.app-card, .panel, .metric, .table-card, .filters-card, .wallet-card, .fund-card, .dash-cell, .quick-form, .total-panel';
  const all = [...root.querySelectorAll(CARD)].filter(visible);
  const top = all.filter((el) => !all.some((other) => other !== el && other.contains(el)));
  const cards = top.slice(0, 40).map((el) => {
    const s = getComputedStyle(el);
    const inner = el.matches('app-card') ? el.querySelector('.app-card') ?? el : el;
    const si = getComputedStyle(inner);
    const parent = el.parentElement ? getComputedStyle(el.parentElement) : null;
    return {
      kind: (el.className && typeof el.className === 'string' ? el.className.split(/\s+/).filter(Boolean).slice(0, 3).join('.') : '') || el.tagName.toLowerCase(),
      ...boxOf(el),
      padding: spacing(si, 'padding'),
      radius: px(si.borderTopLeftRadius),
      parentGap: parent ? { row: px(parent.rowGap) || 0, column: px(parent.columnGap) || 0, display: parent.display } : null,
      marginBottom: px(s.marginBottom),
    };
  });

  const viewportWidth = document.documentElement.clientWidth;
  return {
    window: { width: viewportWidth, height: window.innerHeight },
    horizontalOverflow: document.documentElement.scrollWidth > viewportWidth,
    scrollWidth: document.documentElement.scrollWidth,
    pageHeight: document.documentElement.scrollHeight,
    page: boxOf(pageEl),
    pagePadding: pageStyle ? spacing(pageStyle, 'padding') : null,
    pageGap: pageStyle ? { row: px(pageStyle.rowGap) || 0, display: pageStyle.display } : null,
    pageMaxWidth: pageStyle?.maxWidth ?? null,
    heading: heading ? { tag: heading.tagName.toLowerCase(), text: heading.textContent.trim().slice(0, 60), ...boxOf(heading), fontSize: px(getComputedStyle(heading).fontSize) } : null,
    dialog: dialog
      ? { ...boxOf(dialog), padding: spacing(getComputedStyle(dialog), 'padding'), drawer: dialog.classList.contains('app-dialog--drawer') }
      : null,
    cards,
    tableRows: summary(heights('tbody tr', root)),
    tableHeaderRows: summary(heights('thead tr', root, 4)),
    listRows: summary(heights('.row, .schedule-row, .unbudgeted-row, [role="row"], .list-row, .app-list__item', root)),
    buttons: summary(heights('.app-button', root, 20)),
    inputs: summary(heights('.app-field__input', root, 20)),
    fields: summary(heights('app-field', root, 20)),
    errorStates: [...document.querySelectorAll('app-error-state')].filter(visible).map((el) => el.textContent.trim().slice(0, 120)),
    loadingStates: document.querySelectorAll('app-loading-state').length,
    emptyStates: document.querySelectorAll('app-empty-state').length,
  };
}

async function settle(page) {
  await page.waitForLoadState('networkidle').catch(() => {});
  // The applied theme's CSS and every lazy renderer a slot waits for (shell layout included) are in place: core sets
  // `data-theme-ready="<theme>"` on <html> (ThemeService). The login screen has no slots, so it is ready at once.
  const theme = page.lwTheme;
  await page
    .waitForFunction((id) => document.documentElement.getAttribute('data-theme-ready') === id, theme, { timeout: 15000 })
    .catch(() => process.stdout.write(`  ! theme ${theme} not ready after 15 s\n`));
  await page
    .waitForFunction(() => document.querySelectorAll('app-loading-state').length === 0, null, { timeout: 15000 })
    .catch(() => process.stdout.write('  ! loading state still visible after 15 s\n'));
  await page.evaluate(() => document.fonts.ready);
  await page.waitForTimeout(250);
}

// ------------------------------------------------------------------ run

const browser = await chromium.launch(process.env.PW_CHROMIUM ? { executablePath: process.env.PW_CHROMIUM } : {});
const metrics = [];
const problems = [];
let shots = 0;
await mkdir(out, { recursive: true });

for (const theme of themes) {
  for (const viewport of viewports) {
    for (const state of states) {
      for (const screen of screens) {
        if (screen.states && !screen.states.includes(state)) continue;
        if (screen.viewports && !screen.viewports.has(viewport.id)) continue;
        const auth = screen.auth !== false;
        const context = await browser.newContext({
          viewport: { width: viewport.width, height: viewport.height },
          deviceScaleFactor: 1,
          isMobile: viewport.mobile,
          hasTouch: viewport.mobile,
          locale: 'ru-RU',
          timezoneId: 'Europe/Belgrade',
          reducedMotion: 'reduce',
          // The production build registers the Angular service worker; requests it makes are invisible to page.route,
          // so the fixtures would be bypassed (the SPA server answers index.html) once it takes control.
          serviceWorkers: 'block',
        });
        await context.addInitScript(
          ([themeKey, themeId, preview, previewKey, withToken]) => {
            if (withToken) {
              localStorage.setItem('lupexwallet.auth.token', 'visual-capture');
              localStorage.setItem('lupexwallet.auth.expiresAt', '2099-01-01T00:00:00Z');
            }
            localStorage.setItem(themeKey, themeId);
            if (preview) localStorage.setItem(previewKey, '1');
          },
          [THEME_STORAGE_KEY, theme, needsPreview(theme), THEME_PREVIEW_STORAGE_KEY, auth],
        );
        const page = await context.newPage();
        page.lwTheme = theme;
        const unknown = new Set();
        const pageErrors = [];
        page.on('pageerror', (error) => pageErrors.push(String(error.message).slice(0, 200)));
        // Angular's ErrorHandler logs template/runtime errors with console.error instead of throwing them to the page.
        page.on('console', (message) => {
          if (message.type() === 'error' && !/Failed to load resource/.test(message.text())) pageErrors.push(message.text().slice(0, 200));
        });
        await page.clock.setFixedTime(new Date(`${TODAY}T09:00:00Z`));
        await page.route('**/api/v1/**', async (route) => {
          const url = new URL(route.request().url());
          const apiPath = url.pathname.replace(/^.*\/api\/v1/, '');
          const method = route.request().method();
          const body = method === 'GET' ? fixtureFor(state, apiPath, url.searchParams) : undefined;
          if (body === undefined) {
            unknown.add(`${method} ${apiPath}`);
            return route.fulfill({ status: 404, body: '' });
          }
          if (body && body.status === 404 && Object.keys(body).length === 1) {
            return route.fulfill({ status: 404, body: '' });
          }
          return route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(body) });
        });

        const name = `${theme}_${viewport.id}_${state}_${screen.id}`;
        try {
          await page.goto(`${base}${screen.path}`);
          await settle(page);
          if (screen.prepare) {
            await screen.prepare(page, state);
            await settle(page);
          }
          await page.screenshot({ path: path.join(out, `${name}_viewport.png`) });
          await page.screenshot({ path: path.join(out, `${name}_full.png`), fullPage: true });
          shots += 2;
          const measured = await page.evaluate(measure);
          metrics.push({ theme, viewport: viewport.id, state, screen: screen.id, url: page.url().replace(base, ''), unknownApi404: [...unknown], pageErrors, ...measured });
          const flags = [
            measured.horizontalOverflow ? 'overflow-x' : '',
            measured.errorStates.length ? `errors:${measured.errorStates.length}` : '',
            measured.loadingStates ? `loading:${measured.loadingStates}` : '',
            unknown.size ? `404:${[...unknown].join('|')}` : '',
            pageErrors.length ? `js:${pageErrors.length}` : '',
          ].filter(Boolean);
          if (flags.length) problems.push(`${name}: ${flags.join(' ')}`);
          process.stdout.write(`${name}${flags.length ? `  [${flags.join(' ')}]` : ''}\n`);
        } catch (error) {
          problems.push(`${name}: FAILED ${error.message.split('\n')[0]}`);
          process.stdout.write(`${name}  FAILED ${error.message.split('\n')[0]}\n`);
        }
        await context.close();
      }
    }
  }
}

await browser.close();
await writeFile(path.join(out, 'metrics.json'), JSON.stringify(metrics, null, 2));
process.stdout.write(`\n${shots} PNG files, ${metrics.length} shots measured → ${out}\n`);
if (problems.length > 0) {
  process.stdout.write(`Shots to check (${problems.length}):\n${problems.map((p) => `  ${p}`).join('\n')}\n`);
}
