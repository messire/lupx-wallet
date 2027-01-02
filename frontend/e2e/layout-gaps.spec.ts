import { mkdirSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import type { Locator, Page } from '@playwright/test';
import { test, expect, login, apiRequest, ensureAvailableCurrency, ensureOperationType, isoDateDaysAgo } from './fixtures';
import { RATES_STUB_URL } from './support/rates-stub-client';
import { catalog, THEMES } from './support/layout-measure';

/**
 * The gaps of the closing evidence of #162–#164 — what was checked only on screenshots is asserted here, in every CI run
 * (not opt-in), against real data seeded through the API (nothing intercepted). Each assertion quotes the issue it checks:
 *
 * #162 «При 1440×900, открытом меню и обычном заполненном состоянии все поля и вся кнопка сохранения видны без прокрутки в
 *   каждой теме. Проверить и доход, и расход. Ошибки показывать без наложения, не ограничивать высоту формы.»
 *   — 8 themes × {Расход, Доход} × {filled, validation errors}: every field, the kind switch and the whole submit button inside
 *   the 1440×900 viewport at scroll 0 with the side menu expanded; no two of them (and no error text) overlap; no ancestor of
 *   the form up to its grid cell clips or scrolls it.
 * #162 «слева финансовое положение, под ним дневной лимит и показатели периода. Справа одна форма на высоту обоих блоков.
 *   Ориентир ширины 59/41. Под обеими колонками компактная полоса всех восьми переходов» — at 1440 in every theme: the column
 *   widths by their rects (the grid is 59fr/41fr, the tolerance is 1 CSS px of rounding, no design threshold of its own); the
 *   form spans the rows of both left blocks; the links strip is under both columns.
 * #162 «На узкой ширине порядок — баланс, лимит, ввод, ссылки.» — at 390 in every theme: DOM order and top-to-bottom order
 *   of the rects, one column.
 * #163 «На узком экране открыть детали поверх списка … с возвратом к той же строке, фокусу и позиции.» — at 390 in every
 *   theme, a list long enough to scroll (asserted): a tap on a row in the middle of the scrolled list, then «Закрыть» and then
 *   the browser's «Назад»: the scroll offset of the list is the same (±1 px), the row is in view and focused.
 * #164 «Ниже одна строка из четырёх показателей на десктопе, на меньшей ширине 2×2 или одна колонка по доступному месту.» —
 *   by the rects of the four values in every theme: one row at 1440; at 768 and 390 not one row, and either 2×2 or one column.
 * #164 «Дефицит, кассовый разрыв, дату первого отрицательного остатка и существенные ограничения расчёта показывать и при
 *   свёрнутых деталях. … Указать причину и затронутую сумму при пропущенном курсе. Не полагаться только на цвет.» — a
 *   planned expense that drives cash and free funds negative: every risk of the collapsed summary carries its own text label
 *   in the accessibility tree («Кассовый разрыв», «Свободные уходят в минус») and the date; a negative value carries its sign in
 *   the text; a missing rate (JPY at the rates stub) is a text note naming the pair, not a colour.
 * #164 «Проверить … смену валюты» — the currency control of the overview (every theme) switches USD → EUR: the request and the
 *   URL carry the new currency and the four values equal `GET /reporting/financial-plan` in EUR for the same period and scope.
 *
 * Measurements of every check go to `E2E_LAYOUT_DIR` (default `e2e/screenshots/issue165`) `/gaps/*.json`. Serial, one
 * fixture; the wallets, planned transactions and the primary-wallet choice are put back in `afterAll`.
 */

test.describe.configure({ mode: 'serial' });

const OUT_DIR = path.resolve(process.env['E2E_LAYOUT_DIR'] ?? path.join(__dirname, 'screenshots', 'issue165'), 'gaps');
const SIDEBAR_KEY = 'lw.sidebar.collapsed';
const stamp = Date.now();
const EXTRA_WALLETS = 14;

interface Rect {
  left: number;
  top: number;
  right: number;
  bottom: number;
  width: number;
  height: number;
}

const state = {
  usdId: '',
  eurId: '',
  mainWalletId: '',
  walletIds: [] as string[],
  walletNames: [] as string[],
  plannedIds: [] as string[],
  previousPrimaryId: null as string | null,
  month: '',
};

function record(name: string, data: unknown): void {
  mkdirSync(OUT_DIR, { recursive: true });
  writeFileSync(path.join(OUT_DIR, `${name}.json`), JSON.stringify(data, null, 2));
}

/** A displayed amount → number: «4 200,50 USD», «−1 234.5», «+3 000 $». */
function numberIn(text: string | null): number {
  const cleaned = (text ?? '').replace(/[\s\u00a0\u202f]/g, '').replace(/[−–]/g, '-');
  const match = cleaned.match(/[-+]?\d[\d.,]*/);
  if (!match) return NaN;
  let raw = match[0];
  const lastComma = raw.lastIndexOf(',');
  const lastDot = raw.lastIndexOf('.');
  if (lastComma >= 0 && lastDot >= 0) {
    raw = lastComma > lastDot ? raw.replace(/\./g, '').replace(',', '.') : raw.replace(/,/g, '');
  } else if (lastComma >= 0) {
    raw = raw.length - lastComma - 1 <= 2 ? raw.replace(',', '.') : raw.replace(/,/g, '');
  }
  return Number(raw);
}

function lastDayOf(month: string): string {
  const [year, m] = month.split('-').map(Number);
  return `${month}-${String(new Date(Date.UTC(year, m, 0)).getUTCDate()).padStart(2, '0')}`;
}

function overlap(a: Rect, b: Rect): number {
  const w = Math.min(a.right, b.right) - Math.max(a.left, b.left);
  const h = Math.min(a.bottom, b.bottom) - Math.max(a.top, b.top);
  return w > 1 && h > 1 ? w * h : 0;
}

async function rectOf(locator: Locator): Promise<Rect> {
  return locator.evaluate((el) => {
    const r = el.getBoundingClientRect();
    return { left: r.left, top: r.top, right: r.right, bottom: r.bottom, width: r.width, height: r.height };
  });
}

/** The size first, the theme and the expanded side menu in storage, then the route opened directly. */
async function open(page: Page, url: string, theme: string, width: number, height = 900): Promise<void> {
  await page.setViewportSize({ width, height });
  await page.evaluate(({ key, id, sidebar }) => {
    localStorage.setItem(key, id);
    localStorage.setItem(sidebar, 'false');
  }, { key: catalog.storageKey, id: theme, sidebar: SIDEBAR_KEY });
  await page.goto(url);
  await expect(page.locator('html')).toHaveAttribute('data-theme-ready', theme);
  expect(await page.evaluate(async () => (await document.fonts.ready).status)).toBe('loaded');
  const main = page.locator('#main-content');
  await expect(main.locator('app-loading-state, app-skeleton').filter({ visible: true })).toHaveCount(0);
  await expect(main.locator('app-error-state').filter({ visible: true })).toHaveCount(0);
  await settle(page);
}

/** The entrance animations of the theme (e.g. Solarpunk's «grow» scale) are over: the rects are the layout, not a frame. */
async function settle(page: Page): Promise<void> {
  await page.evaluate(async () => {
    // Only the running, finite ones (a paused or endless decoration never finishes); at most 3 s.
    const finite = document.getAnimations().filter((a) => a.playState === 'running' && Number.isFinite(Number(a.effect?.getComputedTiming().endTime)));
    await Promise.race([Promise.all(finite.map((a) => a.finished.catch(() => undefined))), new Promise((resolve) => setTimeout(resolve, 3000))]);
  });
}

test.beforeEach(async ({ page }) => {
  await login(page);
});

test('данные: основной USD-кошелёк, 15 кошельков для прокрутки списка, плановые операции месяца', async ({ page }) => {
  test.setTimeout(120_000);
  for (const code of ['USD', 'EUR']) {
    await ensureAvailableCurrency(page, code);
    expect([201, 409]).toContain((await apiRequest(page, 'POST', '/currencies', { code })).status);
  }
  const currencies = await apiRequest<{ data: Array<{ id: string; code: string }> }>(page, 'GET', '/currencies?limit=100');
  state.usdId = currencies.body!.data.find((c) => c.code === 'USD')!.id;
  state.eurId = currencies.body!.data.find((c) => c.code === 'EUR')!.id;
  const types = await apiRequest<{ data: Array<{ id: string }> }>(page, 'GET', '/wallet-types?limit=100');
  const walletTypeId = types.body?.data[0]?.id ?? (await apiRequest<{ id: string }>(page, 'POST', '/wallet-types', { name: 'E2E тип кошелька' })).body!.id;
  const before = await apiRequest<{ data: Array<{ id: string; isPrimary: boolean }> }>(page, 'GET', '/wallets?limit=100');
  state.previousPrimaryId = before.body?.data.find((wallet) => wallet.isPrimary)?.id ?? null;
  const today = isoDateDaysAgo(0);
  state.month = today.slice(0, 7);
  for (let i = 0; i <= EXTRA_WALLETS; i++) {
    const name = i === 0 ? `E2E gaps основной ${stamp}` : `E2E gaps ${String(i).padStart(2, '0')} ${stamp}`;
    const created = await apiRequest<{ id: string }>(page, 'POST', '/wallets', {
      name,
      walletTypeId,
      currencyCode: 'USD',
      initialBalanceAmount: i === 0 ? '5000' : String(100 + i),
      accountingStartDate: today,
    });
    expect(created.status, JSON.stringify(created.body)).toBe(201);
    state.walletIds.push(created.body!.id);
    state.walletNames.push(name);
  }
  state.mainWalletId = state.walletIds[0];
  const primary = await apiRequest(page, 'POST', `/wallets/${state.mainWalletId}/set-primary`);
  expect(primary.status, JSON.stringify(primary.body)).toBeLessThan(300);
  const income = await ensureOperationType(page, 'E2E gaps Зарплата', 'Доход');
  const expense = await ensureOperationType(page, 'E2E gaps Аренда', 'Расход');
  for (const [typeId, amount] of [[income, '3000'], [expense, '1200']] as const) {
    const planned = await apiRequest<{ id: string }>(page, 'POST', '/planned-transactions', {
      operationTypeId: typeId,
      amount,
      currencyId: state.usdId,
      walletId: state.mainWalletId,
      description: `E2E gaps ${amount} ${stamp}`,
      startDate: lastDayOf(state.month),
      recurrence: null,
    });
    expect(planned.status, JSON.stringify(planned.body)).toBe(201);
    state.plannedIds.push(planned.body!.id);
  }
});

// ---------------------------------------------------------------- #162

/** The quick entry at 1440×900: every field, the kind switch and the submit button in the viewport, no overlaps, no clipping box. */
async function measureQuickForm(page: Page): Promise<{ problems: string[]; boxes: Record<string, Rect> }> {
  return page.evaluate(() => {
    const vw = window.innerWidth;
    const vh = window.innerHeight;
    const cell = document.querySelector('#main-content .dash-cell--quick')!;
    const form = cell.querySelector('form')!;
    const rect = (el: Element) => {
      const r = el.getBoundingClientRect();
      return { left: r.left, top: r.top, right: r.right, bottom: r.bottom, width: r.width, height: r.height };
    };
    const items: Array<[string, Element]> = [];
    const kinds = form.querySelector('.quick__kinds');
    if (kinds) items.push(['kinds', kinds]);
    form.querySelectorAll('app-field').forEach((field, index) => items.push([`field${index + 1} ${field.getAttribute('label') ?? ''}`.trim(), field]));
    form.querySelectorAll('.app-field__error, .form-error').forEach((error, index) => items.push([`error${index + 1} «${(error.textContent ?? '').trim()}»`, error]));
    const submit = form.querySelector('button[type="submit"]');
    if (submit) items.push(['submit', submit]);
    const problems: string[] = [];
    const boxes: Record<string, ReturnType<typeof rect>> = {};
    if (!submit) problems.push('no submit button');
    for (const [name, el] of items) {
      const r = rect(el);
      boxes[name] = r;
      if (r.width <= 0 || r.height <= 0) problems.push(`${name}: not rendered`);
      if (r.top < -0.5 || r.bottom > vh + 0.5 || r.left < -0.5 || r.right > vw + 0.5) problems.push(`${name}: not fully in the viewport (${Math.round(r.top)}…${Math.round(r.bottom)} of ${vh})`);
    }
    for (let i = 0; i < items.length; i++) {
      for (let j = i + 1; j < items.length; j++) {
        const [an, a] = items[i];
        const [bn, b] = items[j];
        if (a.contains(b) || b.contains(a)) continue;
        const ra = a.getBoundingClientRect();
        const rb = b.getBoundingClientRect();
        const w = Math.min(ra.right, rb.right) - Math.max(ra.left, rb.left);
        const h = Math.min(ra.bottom, rb.bottom) - Math.max(ra.top, rb.top);
        if (w > 1 && h > 1) problems.push(`overlap: ${an} × ${bn} (${Math.round(w)}×${Math.round(h)})`);
      }
    }
    // «не ограничивать высоту формы»: nothing between the form and its grid cell cuts or scrolls it.
    for (let el: Element | null = form; el && el !== cell.parentElement; el = el.parentElement) {
      const s = getComputedStyle(el);
      const clips = /(hidden|auto|scroll|clip)/.test(s.overflowY);
      if (clips && el.scrollHeight > el.clientHeight + 1) problems.push(`clipped/scrolling box: ${el.tagName.toLowerCase()}.${(el.className || '').toString().split(' ')[0]} ${el.scrollHeight}>${el.clientHeight}`);
      if (s.maxHeight !== 'none' && el.scrollHeight > el.clientHeight + 1) problems.push(`max-height on ${el.tagName.toLowerCase()}: ${s.maxHeight}`);
    }
    if (document.documentElement.scrollWidth > vw) problems.push(`horizontal scroll ${document.documentElement.scrollWidth - vw}px`);
    return { problems, boxes };
  });
}

for (const theme of THEMES) {
  test(`#162 быстрая запись 1440×900, ${theme.id}: расход и доход, обычное состояние и ошибки — всё видно, без наложений`, async ({ page }) => {
    test.setTimeout(120_000);
    const results: Record<string, unknown> = {};
    for (const kind of ['Expense', 'Income'] as const) {
      for (const variant of ['filled', 'errors'] as const) {
        await open(page, '/dashboard', theme.id, 1440);
        expect(await page.evaluate((key) => localStorage.getItem(key), SIDEBAR_KEY), 'the side menu is expanded').toBe('false');
        const quick = page.locator('#main-content .dash-cell--quick');
        await expect(quick.locator('button[type="submit"]')).toBeVisible();
        await quick.locator(`[data-kind="${kind}"]`).click();
        await expect(quick.locator(`[data-kind="${kind}"]`)).toHaveAttribute('aria-pressed', 'true');
        await expect(quick.locator('button[type="submit"]')).toContainText(kind === 'Income' ? 'Добавить доход' : 'Добавить расход');
        if (variant === 'errors') {
          // An empty amount and no type: the validation errors of the form (nothing is sent).
          await quick.locator('input[formcontrolname="amount"]').fill('');
          await quick.locator('button[type="submit"]').click();
          await expect(quick.locator('.app-field__error')).not.toHaveCount(0);
          await expect(quick.locator('.app-field__error').first()).toBeVisible();
        } else {
          await quick.locator('input[formcontrolname="amount"]').fill('123.45');
          await quick.locator('app-suggest-input input').first().fill('E2E gaps черновик');
        }
        await page.evaluate(() => window.scrollTo(0, 0));
        await settle(page);
        const measured = await measureQuickForm(page);
        results[`${kind}-${variant}`] = measured;
        expect(measured.problems, `${theme.id} ${kind} ${variant}`).toEqual([]);
        if (variant === 'errors') {
          expect(Object.keys(measured.boxes).filter((name) => name.startsWith('error')).length).toBeGreaterThanOrEqual(1);
        }
      }
    }
    record(`162-quick-1440-${theme.id}`, results);
  });
}

for (const theme of THEMES) {
  test(`#162 компоновка ${theme.id}: 1440 — колонки 59/41, форма на высоту обоих блоков, ссылки под ними; 390 — баланс, лимит, ввод, ссылки`, async ({ page }) => {
    const cells = ['.dash-cell--hero', '.dash-cell--daily', '.dash-cell--quick', '.dash-cell--links'];
    const main = page.locator('#main-content');
    await open(page, '/dashboard', theme.id, 1440);
    const [hero, daily, quick, links] = await Promise.all(cells.map((selector) => rectOf(main.locator(`.dash-grid > ${selector}`))));
    // «Ориентир ширины 59/41»: the columns share the width of the grid less the gap as 59 : 41 (1 CSS px of rounding).
    const columns = hero.width + quick.width;
    const wide = {
      heroWidth: hero.width,
      quickWidth: quick.width,
      leftShare: hero.width / columns,
      hero,
      daily,
      quick,
      links,
    };
    expect(Math.abs(hero.width - 0.59 * columns), `${theme.id}: left column ${hero.width} of ${columns}`).toBeLessThanOrEqual(1);
    expect(Math.abs(quick.width - 0.41 * columns), `${theme.id}: right column ${quick.width} of ${columns}`).toBeLessThanOrEqual(1);
    expect(Math.abs(daily.width - hero.width), 'the daily metrics are in the left column').toBeLessThanOrEqual(1);
    expect(Math.abs(daily.left - hero.left)).toBeLessThanOrEqual(1);
    // «слева финансовое положение, под ним дневной лимит …»
    expect(daily.top).toBeGreaterThanOrEqual(hero.bottom - 1);
    // «Справа одна форма на высоту обоих блоков»
    expect(quick.left).toBeGreaterThanOrEqual(hero.right - 1);
    expect(Math.abs(quick.top - hero.top)).toBeLessThanOrEqual(1);
    expect(Math.abs(quick.bottom - daily.bottom)).toBeLessThanOrEqual(1);
    // «Под обеими колонками компактная полоса всех восьми переходов»
    expect(links.top).toBeGreaterThanOrEqual(Math.max(daily.bottom, quick.bottom) - 1);
    expect(links.left).toBeLessThanOrEqual(hero.left + 1);
    expect(links.right).toBeGreaterThanOrEqual(quick.right - 1);
    await expect(main.locator('.dash-links [data-link]')).toHaveCount(8);

    // «На узкой ширине порядок — баланс, лимит, ввод, ссылки.»
    await open(page, '/dashboard', theme.id, 390);
    const order = await main.locator('.dash-grid > .dash-cell').evaluateAll((els) =>
      els.map((el) => ['hero', 'daily', 'quick', 'links'].find((name) => el.classList.contains(`dash-cell--${name}`)) ?? el.className),
    );
    expect(order, 'DOM order').toEqual(['hero', 'daily', 'quick', 'links']);
    const narrow = await Promise.all(cells.map((selector) => rectOf(main.locator(`.dash-grid > ${selector}`))));
    for (let i = 1; i < narrow.length; i++) {
      expect(narrow[i].top, `${order[i]} below ${order[i - 1]}`).toBeGreaterThanOrEqual(narrow[i - 1].bottom - 1);
      expect(Math.abs(narrow[i].left - narrow[0].left), 'one column').toBeLessThanOrEqual(1);
    }
    record(`162-grid-${theme.id}`, { wide, narrow: Object.fromEntries(order.map((name, i) => [name, narrow[i]])) });
  });
}

// ---------------------------------------------------------------- #163

for (const theme of THEMES) {
  test(`#163 узкий экран 390, ${theme.id}: после деталей кошелька («Закрыть» и «Назад») позиция прокрутки списка та же`, async ({ browser }, testInfo) => {
    // Touches: Chromium emulation (hasTouch/isMobile), not a physical device.
    const context = await browser.newContext({ baseURL: testInfo.project.use.baseURL, hasTouch: true, isMobile: true, viewport: { width: 390, height: 900 } });
    const page = await context.newPage();
    try {
      await login(page);
      await open(page, '/wallets', theme.id, 390);
      const main = page.locator('#main-content');
      await expect(main.locator('[data-wallet-panel]')).toHaveCount(0);
      // The list of at least 15 rows is longer than the screen: it scrolls.
      const scrollable = await page.evaluate(() => document.documentElement.scrollHeight - window.innerHeight);
      expect(scrollable, 'the list is long enough to scroll').toBeGreaterThan(300);
      const target = state.walletIds[Math.floor(EXTRA_WALLETS / 2)];
      const targetName = state.walletNames[Math.floor(EXTRA_WALLETS / 2)];
      const row = main.locator(`[data-wallet-card][data-wallet-id="${target}"]`);
      const link = row.locator('a[href]').first();
      const runs: Record<string, unknown> = {};
      for (const close of ['Закрыть', 'Назад'] as const) {
        // A row in the middle of the list, scrolled to the middle of the screen (not the top: a restored 0 proves nothing).
        await row.evaluate((el) => el.scrollIntoView({ block: 'center' }));
        await page.waitForTimeout(100);
        const before = await page.evaluate(() => window.scrollY);
        expect(before, 'the list is scrolled').toBeGreaterThan(100);
        const rowBefore = await rectOf(row);
        await link.tap();
        const drawer = page.getByRole('dialog', { name: targetName });
        await expect(drawer).toBeVisible();
        await expect(page).toHaveURL(new RegExp(`wallet=${target}`));
        if (close === 'Закрыть') {
          await drawer.getByRole('button', { name: 'Закрыть' }).tap();
        } else {
          await page.goBack();
        }
        await expect(drawer).toBeHidden();
        await expect(link).toBeFocused();
        await settle(page);
        const after = await page.evaluate(() => window.scrollY);
        const rowAfter = await rectOf(row);
        runs[close] = { scrollYBefore: before, scrollYAfter: after, rowTopBefore: rowBefore.top, rowTopAfter: rowAfter.top, scrollable };
        expect(Math.abs(after - before), `${close}: scroll position ${before} → ${after}`).toBeLessThanOrEqual(1);
        expect(Math.abs(rowAfter.top - rowBefore.top), `${close}: the same row at the same place`).toBeLessThanOrEqual(1);
        expect(rowAfter.top).toBeGreaterThanOrEqual(0);
        expect(rowAfter.bottom).toBeLessThanOrEqual(900);
      }
      record(`163-scroll-390-${theme.id}`, runs);
    } finally {
      await context.close();
    }
  });
}

// ---------------------------------------------------------------- #164

function planPath(currencyId: string | null): string {
  return currencyId ? `/planning?currencyId=${currencyId}` : '/planning';
}

for (const theme of THEMES) {
  test(`#164 четыре показателя ${theme.id}: одна строка на 1440, 2×2 или одна колонка на 768 и 390`, async ({ page }) => {
    const layouts: Record<string, unknown> = {};
    for (const width of [1440, 768, 390]) {
      await open(page, planPath(state.usdId), theme.id, width);
      const summary = page.locator('#main-content [data-overview-summary]');
      await expect(summary.locator('[data-summary]')).toHaveCount(4);
      const rects = await summary.locator('[data-summary]').evaluateAll((els) =>
        els.map((el) => {
          const r = el.getBoundingClientRect();
          return { id: el.getAttribute('data-summary'), left: Math.round(r.left), top: Math.round(r.top), width: Math.round(r.width) };
        }),
      );
      expect(rects.map((r) => r.id)).toEqual(['free-now', 'net-flow', 'free-end', 'min-free']);
      const rows = new Set(rects.map((r) => r.top)).size;
      const cols = new Set(rects.map((r) => r.left)).size;
      const layout = rows === 1 && cols === 4 ? 'row' : rows === 2 && cols === 2 ? '2x2' : rows === 4 && cols === 1 ? 'column' : `other ${rows}×${cols}`;
      layouts[width] = { layout, rects };
      if (width === 1440) {
        expect(layout, `${theme.id} 1440: «одна строка из четырёх показателей на десктопе»`).toBe('row');
      } else {
        expect(['2x2', 'column'], `${theme.id} ${width}: «на меньшей ширине 2×2 или одна колонка»`).toContain(layout);
        if (layout === '2x2') {
          // Reading order in 2×2: free-now, net-flow on the first line; free-end, min-free on the second.
          expect(rects[0].top).toBe(rects[1].top);
          expect(rects[2].top).toBe(rects[3].top);
          expect(rects[2].top).toBeGreaterThan(rects[0].top);
        }
      }
    }
    record(`164-summary-layout-${theme.id}`, layouts);
  });
}

/** The four values of the collapsed summary against `/reporting/financial-plan` for one currency. */
async function expectSummaryEqualsApi(page: Page, currencyId: string): Promise<Record<string, { shown: string; api: string | null }>> {
  const from = `${state.month}-01`;
  const to = lastDayOf(state.month);
  const report = await apiRequest<{
    currencyId: string;
    position: { free: { amount: string } | null };
    totals: { schedule: { netPlannedFlow: { amount: string } | null }; balances: { freeEnd: { amount: string } | null; minFree: { amount: { amount: string } | null } } };
  }>(page, 'GET', `/reporting/financial-plan?from=${from}&to=${to}&currencyId=${currencyId}&scope=SpendableIncluded`);
  expect(report.status).toBe(200);
  expect(report.body!.currencyId).toBe(currencyId);
  const expected: Record<string, string | null> = {
    'free-now': report.body!.position.free?.amount ?? null,
    'net-flow': report.body!.totals.schedule.netPlannedFlow?.amount ?? null,
    'free-end': report.body!.totals.balances.freeEnd?.amount ?? null,
    'min-free': report.body!.totals.balances.minFree.amount?.amount ?? null,
  };
  const summary = page.locator('#main-content [data-overview-summary]');
  const shown: Record<string, { shown: string; api: string | null }> = {};
  for (const [id, value] of Object.entries(expected)) {
    expect(value, `${id}: the API has a value`).not.toBeNull();
    const cell = summary.locator(`[data-summary="${id}"] .pos__value`);
    await expect.poll(async () => Math.abs(numberIn(await cell.textContent()) - Number(value)), { message: `${id} = ${value}` }).toBeLessThanOrEqual(0.0051);
    shown[id] = { shown: ((await cell.textContent()) ?? '').trim(), api: value };
  }
  return shown;
}

for (const theme of THEMES) {
  test(`#164 смена валюты на обзоре плана ${theme.id}: USD → EUR меняет запрос, URL и четыре значения (= /reporting/financial-plan)`, async ({ page }) => {
    await open(page, planPath(null), theme.id, 1440);
    const main = page.locator('#main-content');
    await expect(main.locator('[data-overview-summary] [data-summary]')).toHaveCount(4);
    const usd = await expectSummaryEqualsApi(page, state.usdId);
    // The currency control of the renderer (inside «Валюта и кошельки» where the theme folds it).
    const select = main.locator('select').filter({ has: page.locator('option', { hasText: /^\s*EUR\s*$/ }) }).first();
    if (!(await select.isVisible())) {
      await main.locator('details.lw-params > summary').first().click();
    }
    await expect(select).toBeVisible();
    const request = page.waitForResponse((res) => new URL(res.url()).pathname === '/api/v1/reporting/financial-plan' && new URL(res.url()).searchParams.get('currencyId') === state.eurId);
    await select.selectOption({ label: 'EUR' });
    expect((await request).status()).toBe(200);
    await expect(page).toHaveURL(new RegExp(`currencyId=${state.eurId}`));
    const eur = await expectSummaryEqualsApi(page, state.eurId);
    expect(eur['free-now'].shown, 'the values changed with the currency').not.toBe(usd['free-now'].shown);
    expect(eur['free-now'].shown).toMatch(/EUR|€/);
    record(`164-currency-${theme.id}`, { usd, eur });
  });
}

test('#164 риски: плановый расход сверх всех средств в конце месяца (кассовый разрыв и минус свободных)', async ({ page }) => {
  const expense = await ensureOperationType(page, 'E2E gaps Аренда', 'Расход');
  const planned = await apiRequest<{ id: string }>(page, 'POST', '/planned-transactions', {
    operationTypeId: expense,
    amount: '999999999999',
    currencyId: state.usdId,
    walletId: state.mainWalletId,
    description: `E2E gaps разрыв ${stamp}`,
    startDate: lastDayOf(state.month),
    recurrence: null,
  });
  expect(planned.status, JSON.stringify(planned.body)).toBe(201);
  state.plannedIds.push(planned.body!.id);
});

for (const theme of THEMES) {
  test(`#164 риски при свёрнутых деталях ${theme.id}: текстовые метки, знак и причина — не только цвет`, async ({ page }) => {
    await open(page, planPath(state.usdId), theme.id, 1440);
    const main = page.locator('#main-content');
    const summary = main.locator('[data-overview-summary]');
    await expect(main.locator('[data-overview-details-toggle]')).toHaveAttribute('aria-expanded', 'false');
    const alerts = summary.locator('[data-alert]');
    await expect(alerts.filter({ visible: true }).first()).toBeVisible();
    const keys = await alerts.evaluateAll((els) => els.map((el) => el.getAttribute('data-alert')));
    expect(keys, 'a cash gap and negative free funds in the period').toEqual(expect.arrayContaining(['cash-gap', 'free-negative']));
    const aria = await summary.locator('ul[aria-label="Риски периода"]').ariaSnapshot();
    const labels: Record<string, string> = { 'cash-gap': 'Кассовый разрыв', 'free-negative': 'Свободные уходят в минус' };
    const found: Record<string, string> = {};
    for (const key of keys as string[]) {
      const item = summary.locator(`[data-alert="${key}"]`);
      const label = ((await item.locator('.pos__alert-label').textContent()) ?? '').trim();
      expect(label.length, `${key}: a text label`).toBeGreaterThan(0);
      if (labels[key]) expect(label).toBe(labels[key]);
      // In the accessibility tree: the label and the date/amount as text (the «!» mark is decorative, aria-hidden).
      expect(aria, `${key}: accessible text`).toContain(label);
      const text = ((await item.locator('.pos__alert-text').textContent()) ?? '').trim();
      expect(text.length, `${key}: a date or an amount`).toBeGreaterThan(0);
      if (key !== 'reserve-shortfall') expect(text, `${key}: the date`).toMatch(/\d{2}\.\d{2}\.\d{4}/);
      found[key] = `${label}: ${text}`;
    }
    // A negative value carries its sign in the text, not only the danger colour.
    const negatives = await summary.locator('.pos__value.tone-negative').allTextContents();
    expect(negatives.length, 'a negative value in the summary').toBeGreaterThan(0);
    for (const text of negatives) expect(text, 'the sign is in the text').toMatch(/^[\s]*[−-]/);
    record(`164-risks-${theme.id}`, { alerts: found, aria, negatives });
  });
}

test('#164 пропущенный курс: причина и пара текстом в сводке при свёрнутых деталях (все темы)', async ({ page }) => {
  test.skip(!RATES_STUB_URL && !process.env['CI'], 'needs the rates stub: E2E_RATES_STUB_URL (e2e/README.md)');
  test.setTimeout(120_000);
  await ensureAvailableCurrency(page, 'JPY');
  const types = await apiRequest<{ data: Array<{ id: string }> }>(page, 'GET', '/wallet-types?limit=100');
  const jpy = await apiRequest<{ id: string }>(page, 'POST', '/wallets', {
    name: `E2E gaps JPY ${stamp}`,
    walletTypeId: types.body!.data[0].id,
    currencyCode: 'JPY',
    initialBalanceAmount: '50000',
    accountingStartDate: isoDateDaysAgo(0),
  });
  expect(jpy.status, JSON.stringify(jpy.body)).toBe(201);
  const notes: Record<string, string[]> = {};
  try {
    for (const theme of THEMES) {
      await open(page, planPath(state.usdId), theme.id, 1440);
      const summary = page.locator('#main-content [data-overview-summary]');
      await expect(page.locator('#main-content [data-overview-details-toggle]')).toHaveAttribute('aria-expanded', 'false');
      const note = summary.locator('[data-summary-note]', { hasText: /не учтено 50[\s\u00a0\u202f]?000 JPY — нет курса JPY → USD/i }).first();
      await expect(note).toBeVisible();
      notes[theme.id] = (await summary.locator('[data-summary-note]').allTextContents()).map((t) => t.trim().replace(/\s+/g, ' '));
      // No zero in place of the value: every value of the summary is a number or the text of «no value».
      for (const text of await summary.locator('.pos__value').allTextContents()) expect(text.trim().length).toBeGreaterThan(0);
    }
  } finally {
    expect((await apiRequest(page, 'DELETE', `/wallets/${jpy.body!.id}`)).status).toBe(204);
  }
  record('164-missing-rate', notes);
});

test.afterAll(async ({ browser }, testInfo) => {
  if (state.walletIds.length === 0) return;
  const page = await browser.newPage({ baseURL: testInfo.project.use.baseURL });
  await login(page);
  for (const id of state.plannedIds) await apiRequest(page, 'POST', `/planned-transactions/${id}/finish`).catch(() => undefined);
  if (state.previousPrimaryId) await apiRequest(page, 'POST', `/wallets/${state.previousPrimaryId}/set-primary`).catch(() => undefined);
  for (const id of state.walletIds) {
    const deleted = await apiRequest(page, 'DELETE', `/wallets/${id}`).catch(() => null);
    if (deleted?.status !== 204) await apiRequest(page, 'POST', `/wallets/${id}/archive`).catch(() => undefined);
  }
  await page.close();
});
