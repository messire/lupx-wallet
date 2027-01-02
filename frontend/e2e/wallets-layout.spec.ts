import { mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { Locator, Page } from '@playwright/test';
import { test, expect, login, apiRequest, ensureAvailableCurrency, isoDateDaysAgo } from './fixtures';

/**
 * Issue #163 — «Кошельки»: compact rows on the left, one detail panel of the selected wallet on the right (the «Стало»
 * layout), on the real API.
 *
 * 1. Numbers of the panel (ADR-0032 §5, EUR → USD set at the rates stub `e2e/support/rates-stub.mjs` and by hand, as in
 *    `wallet-reserves.spec.ts`; without `E2E_RATES_STUB_URL` a local run skips this test, CI fails it): 1000 USD with a whole-wallet reserve of 300 EUR — «Свободно»
 *    670 USD at 1.10 and 655 USD at 1.15 (the reserve is revalued, not subtracted twice); 340 USD with the same reserve —
 *    «Дефицит обеспечения» 5 USD at 1.15. The position keeps «Весь кошелёк» and its nominal 300 EUR. Every figure is
 *    reconciled with `GET /reporting/free-funds` (#160).
 * 2. Selection: the first visible row on entry, a click and ArrowDown move it (no dialog), a reload keeps it by id.
 * 3. Layout: at 1440, 768 and 390 px (deviceScaleFactor 1) in every theme of the registry (`themes.json`, 8; `E2E_THEMES`
 *    narrows the run) — no horizontal scroll of the page, no clipped amount, nothing under the bottom navigation; a narrow
 *    content area opens the detail over the list and returns focus to the same row; #163 «с возвратом к той же строке, фокусу
 *    и позиции» — at 390 a list of 15 rows is scrolled (asserted), a row in its middle opened and closed with «Закрыть» and
 *    with the browser's «Назад»: the same `scrollY` and row position, the row link focused (`expectReturnToRow`). Each combination is opened at its
 *    size, after the theme, the fonts and the data; with `E2E_SCREENSHOT_DIR` set, its first screen
 *    (`wallets-<theme>-<width>.png`) and its measurements (`wallets-<theme>-<width>.json`) are saved there.
 *
 * The rate is global: the file runs serially. One `login()`.
 */

test.describe.configure({ mode: 'serial' });

interface MoneyDto {
  amount: string;
  currencyId: string;
}

const catalog = JSON.parse(readFileSync(path.join(__dirname, '../src/app/themes/themes.json'), 'utf8')) as {
  storageKey: string;
  themes: Array<{ id: string }>;
};
/** Every theme of the registry (8), unless `E2E_THEMES` narrows the run (comma-separated ids). */
const THEMES = process.env['E2E_THEMES']
  ? process.env['E2E_THEMES'].split(',').map((id) => id.trim()).filter(Boolean)
  : catalog.themes.map((theme) => theme.id);
const WIDTHS = [1440, 768, 390];
const SCREENSHOT_DIR = process.env['E2E_SCREENSHOT_DIR'];

const stamp = Date.now();
const richName = `E2E 163 Основной ${stamp}`;
const shortName = `E2E 163 Дефицит ${stamp}`;
const fundName = `E2E 163 фонд ${stamp}`;
let richId = '';
let shortId = '';
let fundId = '';
/** Extra rows so the list at 390 is longer than the screen (#163: the return to the same scroll position must be provable). */
const SCROLL_WALLETS = 10;
const scrollIds: string[] = [];

/** `670` → a regexp for the displayed amount (the API's exact decimals, «670», «670.00»; thousands may be grouped). */
function moneyText(value: number, code: string): RegExp {
  const [whole, fraction = ''] = String(Math.abs(value)).split('.');
  const grouped = whole.replace(/\B(?=(\d{3})+(?!\d))/g, '\\s?');
  const decimals = fraction ? `[.,]${fraction}0*` : '(?:[.,]0+)?';
  const sign = value < 0 ? '[-−]\\s?' : '';
  return new RegExp(`(?<![\\d.,-])${sign}${grouped}${decimals}\\s*${code}`);
}

async function currencyIds(page: Page): Promise<Record<string, string>> {
  const { body } = await apiRequest<{ data: Array<{ id: string; code: string }> }>(page, 'GET', '/currencies?limit=100');
  return Object.fromEntries((body?.data ?? []).map((currency) => [currency.code, currency.id]));
}

const RATES_STUB_URL = process.env['E2E_RATES_STUB_URL']?.replace(/\/$/, '');

async function ratesStub<T>(method: 'GET' | 'PUT' | 'POST', path: string, body?: unknown): Promise<T> {
  const response = await fetch(`${RATES_STUB_URL}${path}`, {
    method,
    headers: body === undefined ? undefined : { 'content-type': 'application/json' },
    body: body === undefined ? undefined : JSON.stringify(body),
  });
  expect(response.ok, `rates stub ${method} ${path}: ${response.status}`).toBe(true);
  return (await response.json()) as T;
}

/**
 * The barrier of `wallet-reserves.spec.ts` (ADR-0004 §3, §5): the background refresh passes run one after another and each
 * starts with `GET /v2/currencies`; a throw-away wallet signals a new pass, and once the stub has served `currencies` in
 * `generation`, no pass that read the previous rate can still write.
 */
async function awaitRefreshAfter(page: Page, generation: number): Promise<void> {
  const types = await apiRequest<{ data: Array<{ id: string }> }>(page, 'GET', '/wallet-types?limit=100');
  const walletTypeId = types.body?.data[0]?.id;
  expect(walletTypeId, 'a wallet type exists (the data test created wallets)').toBeTruthy();
  const barrier = await apiRequest<{ id: string }>(page, 'POST', '/wallets', {
    name: `E2E барьер курсов ${Date.now()}`,
    walletTypeId,
    currencyCode: 'USD',
    initialBalanceAmount: '0',
    accountingStartDate: isoDateDaysAgo(0),
  });
  expect(barrier.status, `POST /wallets (barrier): ${JSON.stringify(barrier.body)}`).toBe(201);
  try {
    await expect
      .poll(
        async () => (await ratesStub<{ currenciesRequests: Record<string, number> }>('GET', '/__stub/state')).currenciesRequests[generation] ?? 0,
        { message: 'a background refresh pass started after the rates stub changed', timeout: 60_000, intervals: [100, 250, 500] },
      )
      .toBeGreaterThan(0);
  } finally {
    expect((await apiRequest(page, 'DELETE', `/wallets/${barrier.body!.id}`)).status).toBe(204);
  }
}

/**
 * EUR → USD (USD for 1 EUR), the same at the rates stub and by hand (ADR-0031), latest and of today — as in
 * `wallet-reserves.spec.ts`: every later background refresh writes the same value, no waiting for quiet.
 */
async function setEurUsdRate(page: Page, rate: string): Promise<void> {
  const ids = await currencyIds(page);
  const { generation } = await ratesStub<{ generation: number }>('PUT', '/__stub/rates', { usdPer: { EUR: rate } });
  await awaitRefreshAfter(page, generation);
  for (const date of [isoDateDaysAgo(0), null]) {
    const answer = await apiRequest(page, 'PUT', '/exchange-rates/manual', { fromCurrencyId: ids['EUR'], toCurrencyId: ids['USD'], rate, date });
    expect(answer.status, `PUT /exchange-rates/manual ${rate}: ${JSON.stringify(answer.body)}`).toBe(200);
  }
  const { status, body } = await apiRequest<{ rate: string }>(page, 'GET', `/exchange-rates/rate?from=${ids['EUR']}&to=${ids['USD']}`);
  expect(status).toBe(200);
  expect(Number(body?.rate)).toBeCloseTo(Number(rate), 12);
}

async function reportWallet(page: Page, walletId: string): Promise<{ free: number; reserved: number; deficit: number }> {
  const { body } = await apiRequest<{ wallets: Array<{ walletId: string; free: MoneyDto; reserved: MoneyDto; deficit: MoneyDto }> }>(
    page,
    'GET',
    '/reporting/free-funds',
  );
  const wallet = body?.wallets.find((candidate) => candidate.walletId === walletId);
  expect(wallet, 'the wallet is in /reporting/free-funds').toBeTruthy();
  return { free: Number(wallet!.free.amount), reserved: Number(wallet!.reserved.amount), deficit: Number(wallet!.deficit.amount) };
}

function row(page: Page, walletId: string): Locator {
  return page.locator(`[data-wallet-card][data-wallet-id="${walletId}"]`);
}

function panel(page: Page): Locator {
  return page.locator('[data-wallet-panel]');
}

/** A figure of a reserve position of the shared list (`app-reserve-positions`: `[data-label] dd`). */
function figure(position: Locator, label: string): Locator {
  return position.locator(`[data-label="${label}"] dd`);
}

/** A line «label … value» of the detail. */
function line(scope: Locator, label: string): Locator {
  return scope.locator('.line', { has: scope.page().locator('dt', { hasText: label }) }).locator('dd');
}

async function openWallet(page: Page, walletId: string): Promise<void> {
  await page.goto(`/wallets?wallet=${walletId}`);
  await expect(row(page, walletId)).toHaveClass(/selected|is-selected|--selected|active/);
  await expect(panel(page).locator('.detail__name')).toBeVisible();
}

test.beforeEach(async ({ page }) => {
  await login(page);
});

test.afterAll(async () => {
  // Other spec files of the same run see the stub's fixed data again.
  if (RATES_STUB_URL) {
    await ratesStub('POST', '/__stub/reset');
  }
});

/**
 * Wallets are created through the API (not `createWallet`, whose teardown deletes them after each test: the serial tests
 * below share them); the last test archives them and closes the fund.
 */
const createdWalletIds: string[] = [];

async function createWalletViaApi(page: Page, name: string, currencyCode: string, initialBalanceAmount: string): Promise<string> {
  await ensureAvailableCurrency(page, currencyCode);
  const types = await apiRequest<{ data: Array<{ id: string }> }>(page, 'GET', '/wallet-types?limit=100');
  let walletTypeId = types.body?.data[0]?.id;
  if (!walletTypeId) {
    walletTypeId = (await apiRequest<{ id: string }>(page, 'POST', '/wallet-types', { name: 'E2E тип кошелька' })).body!.id;
  }
  const created = await apiRequest<{ id: string }>(page, 'POST', '/wallets', {
    name,
    walletTypeId,
    currencyCode,
    initialBalanceAmount,
    accountingStartDate: isoDateDaysAgo(0),
  });
  expect(created.status, JSON.stringify(created.body)).toBe(201);
  createdWalletIds.push(created.body!.id);
  return created.body!.id;
}

test('данные: кошельки USD/EUR, фонд EUR, резерв 300 EUR на весь кошелёк двух из них', async ({ page }) => {
  richId = await createWalletViaApi(page, richName, 'USD', '1000');
  shortId = await createWalletViaApi(page, shortName, 'USD', '340');
  await createWalletViaApi(page, `E2E 163 Наличные ${stamp}`, 'USD', '250');
  await createWalletViaApi(page, `E2E 163 Карта для путешествий с длинным названием ${stamp}`, 'EUR', '123456789.12');
  await createWalletViaApi(page, `E2E 163 Резервный ${stamp}`, 'USD', '720');
  for (let i = 1; i <= SCROLL_WALLETS; i++) {
    const name = `E2E 163 Прокрутка ${String(i).padStart(2, '0')} ${stamp}`;
    scrollIds.push(await createWalletViaApi(page, name, 'USD', String(100 + i)));
  }
  if (RATES_STUB_URL) {
    await setEurUsdRate(page, '1.10');
  }
  const ids = await currencyIds(page);
  const created = await apiRequest<{ id: string }>(page, 'POST', '/funds', { name: fundName, kind: 'Goal', currencyId: ids['EUR'], targetAmount: '2000' });
  expect(created.status, JSON.stringify(created.body)).toBe(201);
  fundId = created.body!.id;
  for (const walletId of [richId, shortId]) {
    const reserved = await apiRequest(page, 'POST', `/funds/${fundId}/reserve`, { walletId, accountId: null, currencyId: ids['EUR'], amount: '300' });
    expect(reserved.status, JSON.stringify(reserved.body)).toBe(200);
  }
});

test('панель: 1000 USD и резерв 300 EUR — свободно 670 → 655 при курсе 1,10 → 1,15; 340 USD — дефицит 5 USD', async ({ page }) => {
  // Exact figures need the rate under control: the rates stub (CI sets it; a local run without it skips this test only).
  test.skip(!RATES_STUB_URL && !process.env['CI'], 'needs the rates stub: E2E_RATES_STUB_URL (e2e/README.md)');
  expect(RATES_STUB_URL, 'CI runs this file against the rates stub: set E2E_RATES_STUB_URL').toBeTruthy();
  await page.setViewportSize({ width: 1440, height: 900 });
  await setEurUsdRate(page, '1.10');
  await openWallet(page, richId);
  const detail = panel(page);
  await expect(line(detail, 'Свободно')).toHaveText(moneyText(670, 'USD'));
  await expect(line(detail, 'Резерв')).toHaveText(moneyText(330, 'USD'));
  // The shared list of the fund card (`app-reserve-positions`, #161): «Фонд · весь кошелёк», nominal, coverage.
  const position = detail.locator('app-reserve-positions li', { hasText: fundName });
  await expect(position.locator('.reserve-position__label')).toHaveText(`${fundName} · весь кошелёк`);
  await expect(figure(position, 'Номинал')).toHaveText(moneyText(300, 'EUR'));
  await expect(figure(position, 'Покрыто')).toHaveText(new RegExp(`^${moneyText(330, 'USD').source}`));
  expect((await reportWallet(page, richId)).free).toBeCloseTo(670, 2);

  await setEurUsdRate(page, '1.15');
  await openWallet(page, richId);
  await expect(line(detail, 'Свободно')).toHaveText(moneyText(655, 'USD'));
  await expect(line(detail, 'Резерв')).toHaveText(moneyText(345, 'USD'));
  await expect(figure(position, 'Номинал')).toHaveText(moneyText(300, 'EUR'));
  await expect(figure(position, 'Покрыто')).toHaveText(new RegExp(`^${moneyText(345, 'USD').source}`));
  await expect(position.locator('.reserve-position__label')).toHaveText(`${fundName} · весь кошелёк`);
  expect((await reportWallet(page, richId)).free).toBeCloseTo(655, 2);

  await openWallet(page, shortId);
  await expect(line(detail, 'Дефицит обеспечения')).toHaveText(moneyText(5, 'USD'));
  await expect(line(detail, 'Свободно')).toHaveText(moneyText(-5, 'USD'));
  const report = await reportWallet(page, shortId);
  expect(report.deficit).toBeCloseTo(5, 2);
  expect(report.free).toBeCloseTo(-5, 2);
  // The uncovered part of the position, in its own currency; the coverage is in the account's.
  const shortPosition = detail.locator('app-reserve-positions li', { hasText: fundName });
  await expect(figure(shortPosition, 'Не хватает')).toBeVisible();
  await expect(figure(shortPosition, 'Покрыто')).toHaveText(new RegExp(`^${moneyText(340, 'USD').source}`));
});

test('выбор: первая строка при входе, клик и ArrowDown без модалки, перезагрузка сохраняет выбор', async ({ page }) => {
  await page.setViewportSize({ width: 1440, height: 900 });
  await page.goto('/wallets');
  const rows = page.locator('[data-wallet-card]');
  await expect(rows.first()).toHaveClass(/--selected/);
  const firstName = (await rows.first().locator('a').first().textContent())?.trim() ?? '';
  await expect(panel(page).locator('.detail__name')).toHaveText(firstName);

  await row(page, shortId).locator('a').first().click();
  await expect(page).toHaveURL(new RegExp(`wallet=${shortId}`));
  await expect(panel(page).locator('.detail__name')).toHaveText(shortName);
  await expect(page.getByRole('dialog')).toHaveCount(0);

  await row(page, shortId).locator('a').first().press('ArrowDown');
  const next = rows.nth((await rows.evaluateAll((all, id) => all.findIndex((el) => el.getAttribute('data-wallet-id') === id), shortId)) + 1);
  const nextId = (await next.getAttribute('data-wallet-id'))!;
  await expect(page).toHaveURL(new RegExp(`wallet=${nextId}`));
  await expect(next).toHaveClass(/--selected/);
  await expect(next.locator('a').first()).toBeFocused();

  await page.reload();
  await expect(row(page, nextId)).toHaveClass(/--selected/);

  // A theme switch re-renders the list with another renderer: the selection (by id) stays.
  await page.locator('[data-menu-trigger="theme"]').filter({ visible: true }).first().click();
  await page.locator('#theme-menu').getByRole('button', { name: /^Cyberpunk HUD/ }).first().click();
  await expect(page.locator('html')).toHaveAttribute('data-theme-ready', 'cyberpunk');
  await expect(row(page, nextId)).toHaveClass(/--selected/);
  await expect(page).toHaveURL(new RegExp(`wallet=${nextId}`));
  await page.locator('[data-menu-trigger="theme"]').filter({ visible: true }).first().click();
  await page.locator('#theme-menu').getByRole('button', { name: /^Indigo Glass/ }).first().click();
  await expect(page.locator('html')).toHaveAttribute('data-theme-ready', 'indigo-glass');
});

for (const themeId of THEMES) {
  test(`компоновка ${themeId}: 1440/768/390 без горизонтальной прокрутки, обрезки сумм и перекрытия нижней навигацией`, async ({ page }) => {
    expect(catalog.themes.some((theme) => theme.id === themeId), `unknown theme ${themeId}`).toBe(true);
    await page.addInitScript(() => localStorage.setItem('lw.theme.preview', '1'));
    await page.evaluate(({ key, id }) => localStorage.setItem(key, id), { key: catalog.storageKey, id: themeId });
    for (const width of WIDTHS) {
      await page.setViewportSize({ width, height: 900 });
      await page.goto(`/wallets?wallet=${richId}`);
      await expect(page.locator('html')).toHaveAttribute('data-theme-ready', themeId);
      await expect(row(page, richId)).toBeVisible();
      await page.evaluate(() => document.fonts.ready.then(() => undefined));
      const split = (await panel(page).count()) > 0;
      if (width === 1440) {
        expect(split, '1440: the list and the panel side by side').toBe(true);
      }
      if (!split) {
        // `?wallet=` on entry opens the detail over the list on a narrow content area.
        const drawer = page.getByRole('dialog', { name: richName });
        await expect(drawer).toBeVisible();
        await expect(drawer.locator('.line', { hasText: 'Свободно' })).toBeVisible();
        await shot(page, `${themeId}-${width}-detail`);
        await drawer.getByRole('button', { name: 'Закрыть' }).click();
        await expect(drawer).toBeHidden();
        await expect(row(page, richId).locator('a').first()).toBeFocused();
      } else {
        await expect(panel(page).locator('.line', { hasText: 'Свободно' })).toBeVisible();
      }
      await expectLayoutSound(page, themeId, width, split);
      await shot(page, `${themeId}-${width}`);
      if (!split) {
        await expectReturnToRow(page, themeId, width);
      }
    }
  });
}

test('уборка: закрыть фонд, архивировать кошельки', async ({ page }) => {
  if (fundId) {
    await apiRequest(page, 'POST', `/funds/${fundId}/close`);
  }
  for (const walletId of createdWalletIds) {
    // A primary wallet (the first one of an empty database) cannot be archived: it simply stays.
    await apiRequest(page, 'POST', `/wallets/${walletId}/archive`);
  }
});

/**
 * #163 «На узком экране открыть детали поверх списка … с возвратом к той же строке, фокусу и позиции.» A row in the middle
 * of the list, scrolled to the middle of the screen (neither the top nor the end: a restored 0 or end proves nothing; at 390
 * this is asserted), opens the detail over the list; it is closed with «Закрыть» and with the browser's «Назад» — each time the same
 * `scrollY` and row position (±2 px), the row in view and its link focused. The measurements go to `E2E_SCREENSHOT_DIR`.
 */
async function expectReturnToRow(page: Page, themeId: string, width: number): Promise<void> {
  const runs: Record<string, unknown> = {};
  for (const close of ['Закрыть', 'Назад'] as const) {
    // Each from the list itself (`/wallets`, no `?wallet=`), so «Назад» returns to the list, not to an earlier detail entry.
    await page.goto('/wallets');
    await expect(page.locator('html')).toHaveAttribute('data-theme-ready', themeId);
    await expect(row(page, scrollIds[0])).toBeVisible();
    // The row in the middle of the whole list (the database may hold other wallets too): its centre is reachable, so the
    // scroll offset is neither 0 nor the end of the page (either could be «restored» by chance).
    const rows = page.locator('[data-wallet-card]');
    const count = await rows.count();
    const target = rows.nth(Math.floor(count / 2));
    const targetId = (await target.getAttribute('data-wallet-id'))!;
    const link = target.locator('a').first();
    const targetName = ((await link.textContent()) ?? '').trim();
    await expect(page.getByRole('dialog')).toHaveCount(0);
    // The theme's entrance animations are over first: a row still growing in would move the page under scroll anchoring
    // after `before` is read.
    await settleAnimations(page);
    const scrollable = await page.evaluate(() => document.documentElement.scrollHeight - window.innerHeight);
    if (width === 390) {
      expect(scrollable, `${themeId} 390: the list is long enough to scroll`).toBeGreaterThan(300);
    }
    await target.evaluate((el) => el.scrollIntoView({ block: 'center' }));
    await settleAnimations(page);
    const before = await page.evaluate(() => window.scrollY);
    if (width === 390) {
      expect(before, `${themeId} 390: the list is scrolled`).toBeGreaterThan(100);
      expect(before, `${themeId} 390: not at the end of the page`).toBeLessThan(scrollable - 100);
    }
    const rowBefore = await target.evaluate((el) => el.getBoundingClientRect().top);
    await link.click();
    const drawer = page.getByRole('dialog', { name: targetName });
    await expect(drawer).toBeVisible();
    await expect(page).toHaveURL(new RegExp(`wallet=${targetId}`));
    if (close === 'Закрыть') {
      await drawer.getByRole('button', { name: 'Закрыть' }).click();
    } else {
      await page.goBack();
    }
    await expect(drawer).toBeHidden();
    await expect(link).toBeFocused();
    await settleAnimations(page);
    const after = await page.evaluate(() => window.scrollY);
    const box = await target.evaluate((el) => {
      const r = el.getBoundingClientRect();
      return { top: r.top, bottom: r.bottom };
    });
    runs[close] = { row: targetName, rows: count, scrollable, scrollYBefore: before, scrollYAfter: after, rowTopBefore: rowBefore, rowTopAfter: box.top };
    expect(Math.abs(after - before), `${themeId} ${width} ${close}: scroll position ${before} → ${after}`).toBeLessThanOrEqual(2);
    expect(Math.abs(box.top - rowBefore), `${themeId} ${width} ${close}: the same row at the same place`).toBeLessThanOrEqual(2);
    expect(box.top).toBeGreaterThanOrEqual(0);
    expect(box.bottom).toBeLessThanOrEqual(await page.evaluate(() => window.innerHeight));
  }
  if (SCREENSHOT_DIR) {
    mkdirSync(SCREENSHOT_DIR, { recursive: true });
    writeFileSync(path.join(SCREENSHOT_DIR, `wallets-${themeId}-${width}-return.json`), JSON.stringify(runs, null, 2));
  }
}

/** The running finite animations (a theme's entrance, e.g. rows growing in) are over; at most 3 s. */
async function settleAnimations(page: Page): Promise<void> {
  await page.evaluate(async () => {
    const finite = document.getAnimations().filter((a) => a.playState === 'running' && Number.isFinite(Number(a.effect?.getComputedTiming().endTime)));
    await Promise.race([Promise.all(finite.map((a) => a.finished.catch(() => undefined))), new Promise((resolve) => setTimeout(resolve, 3000))]);
  });
}

/** The viewport at the top and scrolled to the end (fixed bars stay where the user sees them). */
async function shot(page: Page, name: string): Promise<void> {
  if (SCREENSHOT_DIR) {
    await page.evaluate(() => window.scrollTo(0, 0));
    await page.screenshot({ path: path.join(SCREENSHOT_DIR, `wallets-${name}.png`), animations: 'disabled' });
    if (!name.endsWith('-detail')) {
      await page.evaluate(() => window.scrollTo(0, document.documentElement.scrollHeight));
      await page.screenshot({ path: path.join(SCREENSHOT_DIR, `wallets-${name}-end.png`), animations: 'disabled' });
      await page.evaluate(() => window.scrollTo(0, 0));
    }
  }
}

interface LayoutMeasurements {
  combination: string;
  theme: string;
  viewport: { width: number; height: number };
  split: boolean;
  page: { scrollWidth: number; innerWidth: number; horizontalScroll: boolean };
  amounts: { checked: number; clipped: string[]; outsideViewport: string[] };
  bottomNavigation: { present: boolean; top: number | null; contentBottom: number | null; overlap: boolean };
  rows: { total: number; visibleOnFirstScreen: number };
}

/**
 * No page-level horizontal scroll, no clipped amount, nothing of the page content under the bottom navigation; the
 * measurements (and the rows fully visible on the first screen) are written next to the screenshots.
 */
async function expectLayoutSound(page: Page, themeId: string, width: number, split: boolean): Promise<void> {
  const measured = await page.evaluate(() => {
    const doc = document.documentElement;
    window.scrollTo(0, 0);
    const rowElements = Array.from(document.querySelectorAll<HTMLElement>('[data-wallet-card]'));
    const visibleRows = rowElements.filter((element) => {
      const rect = element.getBoundingClientRect();
      return rect.height > 0 && rect.top >= 0 && rect.bottom <= window.innerHeight;
    }).length;
    const clipped: string[] = [];
    const outside: string[] = [];
    const amounts = Array.from(
      document.querySelectorAll<HTMLElement>(
        '.summary__value, [data-wallet-card] .wallet-card__balance, [data-wallet-card] [class*="amount"], [data-wallet-card] [class*="bal"], .metric__value, .line__value, .reserve-positions dd',
      ),
    ).filter((amount) => amount.getBoundingClientRect().width > 0);
    for (const amount of amounts) {
      const rect = amount.getBoundingClientRect();
      if (amount.scrollWidth > amount.clientWidth + 1 && getComputedStyle(amount).overflow !== 'visible') {
        clipped.push(`«${amount.textContent?.trim()}»`);
      }
      if (rect.left < -1 || rect.right > window.innerWidth + 1) {
        outside.push(`«${amount.textContent?.trim()}» ${Math.round(rect.left)}…${Math.round(rect.right)}`);
      }
    }
    // The bottom navigation: fixed elements pinned to the bottom of the viewport.
    const bottomBars = Array.from(document.querySelectorAll<HTMLElement>('body *')).filter((element) => {
      const style = getComputedStyle(element);
      if (style.position !== 'fixed' || style.display === 'none' || style.visibility === 'hidden') {
        return false;
      }
      const rect = element.getBoundingClientRect();
      return rect.height > 0 && rect.height < 160 && rect.bottom >= window.innerHeight - 2 && rect.width > window.innerWidth / 2;
    });
    let navTop: number | null = null;
    let contentBottom: number | null = null;
    if (bottomBars.length > 0) {
      window.scrollTo(0, doc.scrollHeight);
      navTop = Math.round(Math.min(...bottomBars.map((bar) => bar.getBoundingClientRect().top)));
      const blocks = Array.from(document.querySelectorAll<HTMLElement>('[data-wallet-card], [data-wallet-panel]'));
      contentBottom = Math.round(Math.max(...blocks.map((element) => element.getBoundingClientRect().bottom)));
      window.scrollTo(0, 0);
    }
    return {
      page: { scrollWidth: doc.scrollWidth, innerWidth: window.innerWidth, horizontalScroll: doc.scrollWidth > window.innerWidth + 1 },
      amounts: { checked: amounts.length, clipped, outsideViewport: outside },
      bottomNavigation: {
        present: bottomBars.length > 0,
        top: navTop,
        contentBottom,
        overlap: navTop !== null && contentBottom !== null && contentBottom > navTop + 1,
      },
      rows: { total: rowElements.length, visibleOnFirstScreen: visibleRows },
    };
  });
  const measurements: LayoutMeasurements = {
    combination: `wallets/${themeId}/${width}x900`,
    theme: themeId,
    viewport: { width, height: 900 },
    split,
    ...measured,
  };
  if (SCREENSHOT_DIR) {
    mkdirSync(SCREENSHOT_DIR, { recursive: true });
    writeFileSync(path.join(SCREENSHOT_DIR, `wallets-${themeId}-${width}.json`), JSON.stringify(measurements, null, 2));
  }
  const problems = [
    ...(measurements.page.horizontalScroll ? [`page scrolls horizontally: ${measurements.page.scrollWidth} > ${measurements.page.innerWidth}`] : []),
    ...measurements.amounts.clipped.map((text) => `clipped: ${text}`),
    ...measurements.amounts.outsideViewport.map((text) => `outside the viewport: ${text}`),
    ...(measurements.bottomNavigation.overlap
      ? [`under the bottom navigation: content ends at ${measurements.bottomNavigation.contentBottom}, the bar starts at ${measurements.bottomNavigation.top}`]
      : []),
  ];
  expect(problems, `layout of ${measurements.combination}`).toEqual([]);
  expect(measurements.amounts.checked, `amounts found in ${measurements.combination}`).toBeGreaterThan(0);
  if (width === 1440) {
    expect(measurements.rows.visibleOnFirstScreen, `rows on the first screen of ${measurements.combination}`).toBeGreaterThan(0);
  }
}
