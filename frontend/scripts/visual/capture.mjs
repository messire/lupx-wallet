// Visual capture of the App Shell + Dashboard on deterministic API fixtures (issue #21, stage A).
//
//   node scripts/visual/capture.mjs --base http://localhost:4200 --out ../tmp/visual/after
//
// For each theme × viewport × Dashboard state it saves the first viewport and the full page (PNG, 100% scale,
// deviceScaleFactor 1, locale ru-RU, Europe/Belgrade, clock fixed to 2026-11-30) and writes measured geometry of
// the shell and the Dashboard to metrics.json. The API is answered by scripts/visual/dashboard-fixtures.mjs through
// request interception: no backend, no demo data in the app. Set PW_CHROMIUM to use a specific Chromium binary.

import { chromium } from '@playwright/test';
import { mkdir, writeFile } from 'node:fs/promises';
import path from 'node:path';
import { THEME_PREVIEW_STORAGE_KEY, THEME_STORAGE_KEY, captureThemes, needsPreview } from './themes.mjs';
import { STATES, TODAY, fixtureFor } from './dashboard-fixtures.mjs';

const args = Object.fromEntries(
  process.argv.slice(2).reduce((pairs, value, index, all) => (value.startsWith('--') ? [...pairs, [value.slice(2), all[index + 1]]] : pairs), []),
);
const base = args.base ?? 'http://localhost:4200';
const out = path.resolve(args.out ?? 'visual-capture');
const themes = captureThemes(args.themes);
const states = (args.states ?? Object.keys(STATES).join(',')).split(',');
const viewports = [
  { id: 'desktop-1440', width: 1440, height: 1000, mobile: false },
  { id: 'desktop-1920', width: 1920, height: 1080, mobile: false },
  { id: 'mobile-390', width: 390, height: 844, mobile: true },
  ...(args.extra ? [320, 720, 768, 1024].map((width) => ({ id: `extra-${width}`, width, height: 900, mobile: width < 768 })) : []),
].filter((viewport) => !args.viewports || args.viewports.split(',').includes(viewport.id));

/** Geometry the issue's target table talks about, measured from the live DOM. */
function measure() {
  const px = (value) => Math.round(parseFloat(value) * 10) / 10;
  const rect = (el) => (el ? el.getBoundingClientRect() : null);
  const box = (selector) => {
    const r = rect(document.querySelector(selector));
    return r ? { x: Math.round(r.x), y: Math.round(r.y), width: Math.round(r.width), height: Math.round(r.height) } : null;
  };
  const style = (selector) => {
    const el = document.querySelector(selector);
    return el ? getComputedStyle(el) : null;
  };
  const page = style('.page');
  const grid = style('.dash-grid');
  const card = style('.dash-grid .app-card--padded');
  const cells = [...document.querySelectorAll('.dash-grid > .dash-cell')].map((cell) => {
    const r = rect(cell);
    const inner = cell.querySelector('.app-card') ?? cell;
    const content = inner ? [...inner.querySelectorAll(':scope > *')].reduce((sum, child) => sum + child.getBoundingClientRect().height, 0) : 0;
    const padding = inner ? parseFloat(getComputedStyle(inner).paddingTop) + parseFloat(getComputedStyle(inner).paddingBottom) : 0;
    return {
      cell: [...cell.classList].find((name) => name.startsWith('dash-cell--'))?.replace('dash-cell--', '') ?? cell.tagName.toLowerCase(),
      x: Math.round(r.x),
      y: Math.round(r.y),
      width: Math.round(r.width),
      height: Math.round(r.height),
      // Height not taken by the content and the card padding: stretching by the grid row.
      emptyHeight: Math.max(0, Math.round(r.height - content - padding - 2)),
    };
  });
  const h1 = box('h1');
  const viewportWidth = document.documentElement.clientWidth;
  const gridBox = box('.dash-grid');
  const sidebar = box('.shell-sidebar');
  const sidebarRight = sidebar && sidebar.width > 0 ? sidebar.x + sidebar.width : 0;
  return {
    window: { width: viewportWidth, height: window.innerHeight },
    horizontalOverflow: document.documentElement.scrollWidth > viewportWidth,
    pageHeight: document.documentElement.scrollHeight,
    sidebar,
    topbar: box('.shell-topbar'),
    topbarButtons: [...document.querySelectorAll('.topbar-button')].map((el) => Math.round(el.getBoundingClientRect().height)),
    h1,
    pagePadding: page ? { top: px(page.paddingTop), right: px(page.paddingRight), bottom: px(page.paddingBottom), left: px(page.paddingLeft) } : null,
    pageMaxWidth: page?.maxWidth ?? null,
    grid: gridBox,
    gridGap: grid ? { row: px(grid.rowGap), column: px(grid.columnGap) } : null,
    // Workspace width left unused on the sides of the Dashboard grid.
    sideSpace: gridBox ? { left: gridBox.x - sidebarRight, right: viewportWidth - (gridBox.x + gridBox.width) } : null,
    cardPadding: card ? px(card.paddingTop) : null,
    cardRadius: card ? px(card.borderTopLeftRadius) : null,
    rowHeights: [...document.querySelectorAll('.dash-grid .row')].slice(0, 6).map((el) => Math.round(el.getBoundingClientRect().height)),
    links: [...document.querySelectorAll('.dash-grid .link')].slice(0, 3).map((el) => Math.round(el.getBoundingClientRect().height)),
    cells,
  };
}

async function settle(page, theme) {
  await page.waitForLoadState('networkidle');
  // Core marks <html data-theme-ready="<theme>"> once the theme CSS and the lazy shell/renderers in view are in place.
  await page.waitForFunction((id) => document.documentElement.getAttribute('data-theme-ready') === id, theme, { timeout: 15000 });
  await page.waitForFunction(() => document.querySelectorAll('app-loading-state').length === 0, null, { timeout: 15000 });
  await page.evaluate(() => document.fonts.ready);
  await page.waitForTimeout(250);
}

const browser = await chromium.launch(process.env.PW_CHROMIUM ? { executablePath: process.env.PW_CHROMIUM } : {});
const metrics = [];
const unknown = new Set();
await mkdir(out, { recursive: true });

for (const theme of themes) {
  for (const viewport of viewports) {
    for (const state of states) {
      const context = await browser.newContext({
        viewport: { width: viewport.width, height: viewport.height },
        deviceScaleFactor: 1,
        isMobile: viewport.mobile,
        hasTouch: viewport.mobile,
        locale: 'ru-RU',
        timezoneId: 'Europe/Belgrade',
        reducedMotion: 'reduce',
        serviceWorkers: 'block', // the production build's service worker would bypass page.route fixtures
      });
      await context.addInitScript(
        ([themeKey, themeId, preview, previewKey]) => {
          localStorage.setItem('lupexwallet.auth.token', 'visual-capture');
          localStorage.setItem('lupexwallet.auth.expiresAt', '2099-01-01T00:00:00Z');
          localStorage.setItem(themeKey, themeId);
          if (preview) localStorage.setItem(previewKey, '1');
        },
        [THEME_STORAGE_KEY, theme, needsPreview(theme), THEME_PREVIEW_STORAGE_KEY],
      );
      const page = await context.newPage();
      await page.clock.setFixedTime(new Date(`${TODAY}T09:00:00Z`));
      await page.route('**/api/v1/**', async (route) => {
        const url = new URL(route.request().url());
        const apiPath = url.pathname.replace(/^.*\/api\/v1/, '');
        const body = fixtureFor(state, apiPath);
        if (body === undefined) {
          unknown.add(`${state} ${apiPath}`);
          return route.fulfill({ status: 404, body: '' });
        }
        if (body && body.status === 404 && Object.keys(body).length === 1) {
          return route.fulfill({ status: 404, body: '' });
        }
        return route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(body) });
      });
      await page.goto(`${base}/dashboard`);
      await settle(page, theme);
      const name = `${theme}_${viewport.id}_${state}`;
      await page.screenshot({ path: path.join(out, `${name}_viewport.png`) });
      await page.screenshot({ path: path.join(out, `${name}_full.png`), fullPage: true });
      metrics.push({ theme, viewport: viewport.id, state, ...(await page.evaluate(measure)) });
      await context.close();
      process.stdout.write(`${name}\n`);
    }
  }
}

await browser.close();
await writeFile(path.join(out, 'metrics.json'), JSON.stringify(metrics, null, 2));
if (unknown.size > 0) {
  process.stdout.write(`Paths without fixtures (answered 404): ${[...unknown].join(', ')}\n`);
}
