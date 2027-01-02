import { mkdirSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { readFileSync } from 'node:fs';
import { expect, type Page } from '@playwright/test';

/**
 * Issue #165 — what the layout matrix (`layout-matrix.spec.ts`, opt-in) and the state scenarios (`layout-state-*.spec.ts`,
 * every CI run) share: the released themes of the registry, the three sizes, opening a route directly at a size in a theme,
 * and the measurements of the first screen (horizontal page scroll, clipped amounts, amounts outside the viewport, overlaps of
 * the key blocks, actions under the fixed bottom bar).
 */

export interface ThemeMeta {
  readonly id: string;
  readonly label: string;
  readonly released?: boolean;
}

export const catalog = JSON.parse(readFileSync(path.join(__dirname, '../../src/app/themes/themes.json'), 'utf8')) as {
  storageKey: string;
  themes: ThemeMeta[];
};
/** The released themes of the registry, in the picker's order. */
export const THEMES: readonly ThemeMeta[] = catalog.themes.filter((theme) => theme.released !== false);

export type RouteId = 'dashboard' | 'wallets' | 'planning';
export const ROUTES: readonly { id: RouteId; heading: RegExp }[] = [
  { id: 'dashboard', heading: /^Главная/ },
  { id: 'wallets', heading: /^Кошельки/ },
  { id: 'planning', heading: /^Финансовый план/ },
];
export const SIZES: readonly { width: number; height: number }[] = [
  { width: 1440, height: 900 },
  { width: 768, height: 900 },
  { width: 390, height: 900 },
];

export interface Measurements {
  viewport: { width: number; height: number };
  horizontalOverflow: number;
  clipped: string[];
  outsideViewport: string[];
  overlaps: string[];
  underFixedBars: string[];
  firstScreen: Record<string, { top: number; bottom: number; fullyVisible: boolean } | null>;
}

/** The measurements of the first screen (scroll 0) and of the end of the page (actions under the fixed bottom bars). */
export async function measure(page: Page, route: RouteId): Promise<Measurements> {
  return page.evaluate((routeId) => {
    const doc = document.documentElement;
    const vw = window.innerWidth;
    const vh = window.innerHeight;
    const visible = (el: Element) => {
      const r = el.getBoundingClientRect();
      const s = getComputedStyle(el);
      return r.width > 0 && r.height > 0 && s.visibility !== 'hidden' && s.display !== 'none';
    };
    const label = (el: Element) => `${el.tagName.toLowerCase()}${el.getAttribute('data-summary') ? `[data-summary=${el.getAttribute('data-summary')}]` : ''}${el.getAttribute('data-metric') ? `[data-metric=${el.getAttribute('data-metric')}]` : ''}.${(typeof el.className === 'string' ? el.className : '').trim().split(/\s+/).slice(0, 2).join('.')} «${(el.textContent ?? '').trim().replace(/\s+/g, ' ').slice(0, 40)}»`;
    window.scrollTo(0, 0);
    const main = document.querySelector('#main-content') ?? document.body;

    // Amounts: not cut by their own box, not past the viewport.
    const clipped: string[] = [];
    const outsideViewport: string[] = [];
    const amounts = Array.from(
      main.querySelectorAll<HTMLElement>(
        '.money, .metric-value, .pos__value, [data-metric] dd, [data-summary] dd, .summary__value, .line dd, [data-wallet-card] [class*="amount"], [data-wallet-card] [class*="balance"], [data-wallet-card] [class*="bal"]',
      ),
    ).filter(visible);
    for (const el of amounts) {
      const style = getComputedStyle(el);
      if (el.scrollWidth > el.clientWidth + 1 && style.overflowX !== 'visible') clipped.push(label(el));
      else if (style.textOverflow === 'ellipsis' && el.scrollWidth > el.clientWidth + 1) clipped.push(label(el));
      const r = el.getBoundingClientRect();
      // An amount of a table in its own horizontal scroll area (e.g. the daily schedule) is reachable by that scroll.
      let inScroller = false;
      for (let parent = el.parentElement; parent && parent !== main.parentElement; parent = parent.parentElement) {
        if (/(auto|scroll)/.test(getComputedStyle(parent).overflowX)) {
          inScroller = true;
          break;
        }
      }
      if (!inScroller && (r.left < -1 || r.right > vw + 1)) outsideViewport.push(`${label(el)} ${Math.round(r.left)}…${Math.round(r.right)}`);
    }

    // Overlaps of the key blocks of the screen.
    const blockSelector =
      routeId === 'dashboard'
        ? '.dash-grid > .dash-cell, .dash-grid > app-financial-summary'
        : routeId === 'wallets'
          ? '[data-wallet-card], [data-wallet-panel]'
          : '[data-overview-summary] [data-summary], [data-overview-details-toggle]';
    const blocks = Array.from(main.querySelectorAll(blockSelector)).filter(visible);
    const overlaps: string[] = [];
    for (let i = 0; i < blocks.length; i++) {
      for (let j = i + 1; j < blocks.length; j++) {
        if (blocks[i].contains(blocks[j]) || blocks[j].contains(blocks[i])) continue;
        const a = blocks[i].getBoundingClientRect();
        const b = blocks[j].getBoundingClientRect();
        const w = Math.min(a.right, b.right) - Math.max(a.left, b.left);
        const h = Math.min(a.bottom, b.bottom) - Math.max(a.top, b.top);
        if (w > 2 && h > 2) overlaps.push(`${label(blocks[i])} × ${label(blocks[j])} (${Math.round(w)}×${Math.round(h)})`);
      }
    }

    // The first screen (1440 acceptance of #162/#163/#164): positions at scroll 0.
    const box = (el: Element | null) => {
      if (!el || !visible(el)) return null;
      const r = el.getBoundingClientRect();
      return { top: Math.round(r.top), bottom: Math.round(r.bottom), fullyVisible: r.top >= -1 && r.bottom <= vh + 1 && r.left >= -1 && r.right <= vw + 1 };
    };
    const firstScreen: Record<string, ReturnType<typeof box>> = {};
    if (routeId === 'dashboard') {
      firstScreen['quickSubmit'] = box(main.querySelector('.dash-cell--quick button[type="submit"]'));
      firstScreen['dailyLimit'] = box(main.querySelector('[data-metric="daily-limit"]'));
    } else if (routeId === 'wallets') {
      Array.from(main.querySelectorAll('[data-wallet-card]'))
        .slice(0, 5)
        .forEach((row, index) => (firstScreen[`row${index + 1}`] = box(row)));
      const panel = main.querySelector('[data-wallet-panel]');
      firstScreen['panelName'] = box(panel?.querySelector('.detail__name') ?? null);
      const freeLine = Array.from(panel?.querySelectorAll('.line') ?? []).find((line) => /^Свободно/.test(line.querySelector('dt')?.textContent?.trim() ?? ''));
      firstScreen['panelFree'] = box(freeLine ?? null);
    } else {
      for (const id of ['free-now', 'net-flow', 'free-end', 'min-free']) firstScreen[id] = box(main.querySelector(`[data-summary="${id}"]`));
      const chart = Array.from(main.querySelectorAll('svg[role="img"]')).filter(visible)[0] ?? null;
      const chartBox = chart?.getBoundingClientRect();
      firstScreen['chartStart'] = chartBox ? { top: Math.round(chartBox.top), bottom: Math.round(chartBox.bottom), fullyVisible: chartBox.top < vh - 40 } : null;
    }

    // Fixed bottom bars: at the end of the page, no action of the content is under them.
    const bars = Array.from(document.querySelectorAll<HTMLElement>('body *')).filter((el) => {
      const s = getComputedStyle(el);
      if (s.position !== 'fixed' || !visible(el)) return false;
      const r = el.getBoundingClientRect();
      return r.height < 160 && r.bottom >= vh - 2 && r.width > vw / 2 && !el.closest('#main-content');
    });
    const underFixedBars: string[] = [];
    if (bars.length > 0) {
      window.scrollTo(0, doc.scrollHeight);
      const barTop = Math.min(...bars.map((bar) => bar.getBoundingClientRect().top));
      // The part of a control its clipping ancestors let through (a collapsed section keeps a box but shows nothing of it).
      const shown = (el: Element) => {
        const r = el.getBoundingClientRect();
        let top = r.top;
        let bottom = r.bottom;
        for (let parent = el.parentElement; parent && parent !== document.body; parent = parent.parentElement) {
          const s = getComputedStyle(parent);
          if (s.overflowY !== 'visible' || s.overflowX !== 'visible' || s.contentVisibility === 'hidden') {
            const p = parent.getBoundingClientRect();
            top = Math.max(top, p.top);
            bottom = Math.min(bottom, p.bottom);
          }
        }
        return { top, bottom, height: bottom - top };
      };
      for (const action of Array.from(main.querySelectorAll<HTMLElement>('a[href], button, input, select, [tabindex="0"]')).filter(visible)) {
        // Not rendered: the content of a closed <details> (keeps a box in Chromium) or of a `content-visibility: hidden` block.
        if (action.closest('details:not([open])') && !action.closest('summary')) continue;
        if (typeof action.checkVisibility === 'function' && !action.checkVisibility({ contentVisibilityAuto: true })) continue;
        const r = shown(action);
        if (r.height <= 1) continue;
        // Unreachable at the end of the page: most of a control (or the start of a tall scroll region) is under the bar.
        const hidden = r.height < 100 ? r.bottom > barTop + 1 && (barTop - r.top) / r.height < 0.5 : r.top >= barTop - 1;
        if (hidden && r.top < vh) underFixedBars.push(`${label(action)} bottom=${Math.round(r.bottom)} bar=${Math.round(barTop)}`);
      }
      window.scrollTo(0, 0);
    }

    return {
      viewport: { width: vw, height: vh },
      horizontalOverflow: Math.max(0, doc.scrollWidth - vw),
      clipped,
      outsideViewport,
      overlaps,
      underFixedBars,
      firstScreen,
    };
  }, route);
}


/** The layout deviations of one measured screen (the 1440 first-screen rule of the filled matrix is not part of it). */
export function layoutProblems(measurements: Measurements): string[] {
  const problems: string[] = [];
  if (measurements.horizontalOverflow > 0) problems.push(`horizontal scroll of the page: ${measurements.horizontalOverflow}px`);
  problems.push(...measurements.clipped.map((text) => `clipped amount: ${text}`));
  problems.push(...measurements.outsideViewport.map((text) => `amount outside the viewport: ${text}`));
  problems.push(...measurements.overlaps.map((text) => `overlap: ${text}`));
  problems.push(...measurements.underFixedBars.map((text) => `action under a fixed bar: ${text}`));
  return problems;
}

export interface StateCombination {
  readonly id: string;
  readonly state: string;
  readonly route: RouteId;
  readonly path: string;
  readonly theme: string;
  readonly width: number;
  readonly height: number;
}

/** Every «route × released theme × size» of one state, with unique ids `<state>__<route>__<theme>__<w>x<h>`. */
export function stateCombinations(state: string, routes: ReadonlyArray<{ id: RouteId; path: string }>): StateCombination[] {
  return routes.flatMap((route) =>
    THEMES.flatMap((theme) =>
      SIZES.map((size) => ({ id: `${state}__${route.id}__${theme.id}__${size.width}x${size.height}`, state, route: route.id, path: route.path, theme: theme.id, ...size })),
    ),
  );
}

/** Where the state scenarios put their first screens and measurements (uploaded with `e2e/screenshots/` by CI). */
export const STATES_DIR = path.resolve(process.env['E2E_LAYOUT_DIR'] ?? path.join(__dirname, '..', 'screenshots', 'issue165'), 'states');

/**
 * One combination of a state: the size first, the theme, then the route opened directly; the theme (`data-theme-ready`), the
 * fonts and the state itself (`expectState`, which must fail on a loading placeholder) are awaited; the first screen goes to
 * `<id>.png` and `{combination, measurements, problems}` to `<id>.json` in {@link STATES_DIR}/<state>. Returns the problems.
 */
export async function runStateCombination(page: Page, combo: StateCombination, expectState: (page: Page) => Promise<void>): Promise<string[]> {
  const dir = path.join(STATES_DIR, combo.state);
  mkdirSync(dir, { recursive: true });
  await page.setViewportSize({ width: combo.width, height: combo.height });
  await page.evaluate(({ key, id }) => localStorage.setItem(key, id), { key: catalog.storageKey, id: combo.theme });
  await page.goto(combo.path);
  await expect(page.locator('html')).toHaveAttribute('data-theme-ready', combo.theme);
  expect(await page.evaluate(async () => (await document.fonts.ready).status)).toBe('loaded');
  const main = page.locator('#main-content');
  await expect(main.getByRole('heading', { level: 1, name: ROUTES.find((r) => r.id === combo.route)!.heading }).first()).toBeVisible();
  await expect(main.locator('app-loading-state, app-skeleton').filter({ visible: true })).toHaveCount(0);
  await expectState(page);
  await page.evaluate(() => window.scrollTo(0, 0));
  await page.screenshot({ path: path.join(dir, `${combo.id}.png`) });
  const measurements = await measure(page, combo.route);
  const problems = layoutProblems(measurements);
  writeFileSync(path.join(dir, `${combo.id}.json`), JSON.stringify({ ...combo, screenshot: `${combo.id}.png`, measurements, problems }, null, 2));
  return problems;
}

/**
 * The last test of a state file: exactly the expected combinations were recorded (no gaps, no extras), `manifest.json` of the
 * state lists them with their measurements, and none has a layout deviation (listed by id otherwise).
 */
export function expectStateManifest(state: string, combos: readonly StateCombination[]): void {
  const dir = path.join(STATES_DIR, state);
  const recorded = combos.map((combo) => {
    const file = path.join(dir, `${combo.id}.json`);
    return JSON.parse(readFileSync(file, 'utf8')) as StateCombination & { problems: string[] };
  });
  expect(new Set(recorded.map((entry) => entry.id)).size).toBe(combos.length);
  writeFileSync(
    path.join(dir, 'manifest.json'),
    JSON.stringify(
      {
        issue: 165,
        state,
        generatedAt: new Date().toISOString(),
        commit: process.env['GITHUB_SHA'] ?? process.env['E2E_COMMIT'] ?? null,
        themes: THEMES.map((theme) => theme.id),
        sizes: SIZES.map((size) => `${size.width}x${size.height}`),
        count: recorded.length,
        withProblems: recorded.filter((entry) => entry.problems.length > 0).length,
        combinations: recorded,
      },
      null,
      2,
    ),
  );
  const deviations = Object.fromEntries(recorded.filter((entry) => entry.problems.length > 0).map((entry) => [entry.id, entry.problems]));
  expect(deviations).toEqual({});
}
