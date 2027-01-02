import { mkdirSync, readdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import type { Locator, Page } from '@playwright/test';
import { test, expect, login, apiRequest, archiveOpenPlansOverlapping, ensureAvailableCurrency, ensureOperationType, isoDateDaysAgo, removePlansNamed } from './fixtures';
import { RATES_STUB_URL, ratesStub, setStubEurUsd } from './support/rates-stub-client';
import { catalog, layoutProblems, measure, ROUTES, SIZES, THEMES, type RouteId, type ThemeMeta } from './support/layout-measure';

/**
 * Issue #165 (preparation) — the new composition of «Главная» (#162), «Кошельки» (#163) and «Финансовый план» (#164) in every
 * released theme of the registry (`src/app/themes/themes.json`, nothing hardcoded) at 1440×900, 768×900 and 390×900:
 * exactly 3 × 8 × 3 = 72 unique combinations «route × theme × size», asserted before anything runs and again over the
 * recorded results (no gaps, no extras).
 *
 * One filled fixture seeded once through the API: a primary USD wallet with an EUR account, five wallets in all (a long
 * name with a large amount, a negative balance), a whole-wallet reserve of 500 EUR on the primary one (mixed coverage:
 * EUR account + USD) and of 200 EUR on a 280 USD wallet, EUR → USD entered by hand 1.10 → 1.50 (that wallet: a deficit),
 * planned income/expenses of
 * the month and a saved plan of the month (template: both planned records + an everyday limit), one expense of today.
 * The reference answers of #160 (`/reporting/daily-finance`, `/reporting/free-funds`, `/reporting/financial-plan` of the
 * month in USD, scope SpendableIncluded) are read once, on one date; every combination compares the visible values with
 * them (a loading placeholder, an API error or an empty list never counts as the filled state).
 *
 * Per combination: the viewport is set first and the route opened directly at that size; then the theme
 * (`data-theme-ready`), the fonts (`document.fonts.ready`) and the data are awaited; the first screen is saved as
 * `<route>__<theme>__<w>x<h>.png` and its measurements as `combos/<id>.json` in `E2E_LAYOUT_DIR` (default
 * `e2e/screenshots/issue165`); the last test writes `manifest.json` (ids, measurements, problems, reference answers).
 * Layout deviations do not stop the run: every combination is captured, `manifest.json` lists them per id and the last
 * test fails with that list.
 *
 * Separately: a theme switch without a reload keeps the unsaved quick-entry draft (#162) and the expanded «Расчёт и
 * исполнение» (#164); keyboard — a wallet row is chosen with Enter, «Расчёт и исполнение» opens/closes with Enter/Space;
 * mobile (390) — «Назад» of the browser from a section opened from the bottom bar returns to the screen with its data.
 * The control examples of ADR-0032 §5 (#161, `wallet-reserves.spec.ts`) and the #163 panel numbers/ArrowDown/drawer focus
 * (`wallets-layout.spec.ts`) are not repeated here.
 *
 * Long (72 page loads): skipped unless `E2E_LAYOUT_MATRIX=1` (see e2e/README.md). Serial, one `login()`.
 */

const ENABLED = process.env['E2E_LAYOUT_MATRIX'] === '1';
test.skip(!ENABLED, 'issue #165 layout matrix: set E2E_LAYOUT_MATRIX=1');
/**
 * «До/после» (#165): `E2E_LAYOUT_BASELINE=1` runs the same fixture and measurements against an older frontend (the layout
 * before #162/#163/#164, e2e/README.md): a screen that does not reach the filled state of the new composition (its data
 * request, its blocks, the reconciled values) is recorded as a problem of that combination instead of stopping it, and the
 * checks of the new composition only (theme switch, keyboard, mobile back, «no deviations») are skipped. Off in CI.
 */
const BASELINE = process.env['E2E_LAYOUT_BASELINE'] === '1';
test.describe.configure({ mode: 'serial' });

interface Combination {
  readonly id: string;
  readonly route: RouteId;
  readonly theme: string;
  readonly width: number;
  readonly height: number;
}

const COMBINATIONS: readonly Combination[] = ROUTES.flatMap((route) =>
  THEMES.flatMap((theme) =>
    SIZES.map((size) => ({ id: `${route.id}__${theme.id}__${size.width}x${size.height}`, route: route.id, theme: theme.id, ...size })),
  ),
);

const OUT_DIR = path.resolve(process.env['E2E_LAYOUT_DIR'] ?? path.join(__dirname, 'screenshots', 'issue165'));
const COMBO_DIR = path.join(OUT_DIR, 'combos');

// ---- The fixture (seeded once) and the reference answers of #160 ----

interface MoneyDto {
  amount: string;
  currencyId: string;
}

interface Fixture {
  stamp: number;
  today: string;
  month: string;
  usdId: string;
  eurId: string;
  walletIds: string[];
  walletNames: string[];
  mainWalletId: string;
  previousPrimaryId: string | null;
  fundIds: string[];
  plannedIds: string[];
  operationIds: string[];
  planPrefix: string;
  planningPath: string;
  reference: {
    asOf: string;
    currency: 'USD';
    scope: 'SpendableIncluded';
    dailyFinance: { freeEnd: string; availableToMonthEnd: string | null };
    freeFunds: Record<string, { free: string; reserved: string; deficit: string }>;
    plan: { freeNow: string | null; netFlow: string | null; freeEnd: string | null; minFree: string | null; from: string; to: string };
  };
}

let fixture: Fixture | null = null;

/** What the seeding created so far — removed in `afterAll` even when the seeding itself failed. */
const created = { walletIds: [] as string[], fundIds: [] as string[], plannedIds: [] as string[], operationIds: [] as string[], planPrefix: '', previousPrimaryId: null as string | null };

function lastDayOf(month: string): string {
  const [year, m] = month.split('-').map(Number);
  return `${month}-${String(new Date(Date.UTC(year, m, 0)).getUTCDate()).padStart(2, '0')}`;
}

/** `today + days`, not past the end of its month (so every planned item stays in the month of the fixture). */
function dayInMonth(today: string, days: number): string {
  const date = new Date(`${today}T00:00:00Z`);
  date.setUTCDate(date.getUTCDate() + days);
  const candidate = date.toISOString().slice(0, 10);
  const last = lastDayOf(today.slice(0, 7));
  return candidate > last ? last : candidate;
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

async function post<T>(page: Page, url: string, body: unknown, expected = 201): Promise<T> {
  const answer = await apiRequest<T>(page, 'POST', url, body);
  expect(answer.status, `POST ${url}: ${JSON.stringify(answer.body)}`).toBe(expected);
  return answer.body as T;
}

async function seedFixture(page: Page): Promise<Fixture> {
  const stamp = Date.now();
  const today = isoDateDaysAgo(0);
  const month = today.slice(0, 7);
  for (const code of ['USD', 'EUR']) {
    await ensureAvailableCurrency(page, code);
    const activated = await apiRequest(page, 'POST', '/currencies', { code });
    expect([201, 409]).toContain(activated.status);
  }
  const currencies = await apiRequest<{ data: Array<{ id: string; code: string }> }>(page, 'GET', '/currencies?limit=100');
  const usdId = currencies.body!.data.find((c) => c.code === 'USD')!.id;
  const eurId = currencies.body!.data.find((c) => c.code === 'EUR')!.id;

  const types = await apiRequest<{ data: Array<{ id: string }> }>(page, 'GET', '/wallet-types?limit=100');
  const walletTypeId = types.body?.data[0]?.id ?? (await post<{ id: string }>(page, '/wallet-types', { name: 'E2E тип кошелька' })).id;
  const before = await apiRequest<{ data: Array<{ id: string; isPrimary: boolean }> }>(page, 'GET', '/wallets?limit=100');
  const previousPrimaryId = before.body?.data.find((wallet) => wallet.isPrimary)?.id ?? null;
  created.previousPrimaryId = previousPrimaryId;

  const walletSpecs: Array<{ name: string; currencyCode: string; initialBalanceAmount: string; account?: { currencyCode: string; initialBalanceAmount: string } }> = [
    { name: `E2E 165 Основной ${stamp}`, currencyCode: 'USD', initialBalanceAmount: '4200', account: { currencyCode: 'EUR', initialBalanceAmount: '300' } },
    { name: `E2E 165 Карта ${stamp}`, currencyCode: 'USD', initialBalanceAmount: '1350.75', account: { currencyCode: 'EUR', initialBalanceAmount: '120' } },
    { name: `E2E 165 Наличные ${stamp}`, currencyCode: 'USD', initialBalanceAmount: '280' },
    { name: `E2E 165 Карта для путешествий с очень длинным названием ${stamp}`, currencyCode: 'EUR', initialBalanceAmount: '123456789.12' },
    { name: `E2E 165 Кредитка ${stamp}`, currencyCode: 'USD', initialBalanceAmount: '-640.5' },
  ];
  const walletIds: string[] = [];
  for (const spec of walletSpecs) {
    const wallet = await post<{ id: string }>(page, '/wallets', {
      name: spec.name,
      walletTypeId,
      currencyCode: spec.currencyCode,
      initialBalanceAmount: spec.initialBalanceAmount,
      accountingStartDate: today,
    });
    walletIds.push(wallet.id);
    created.walletIds.push(wallet.id);
    if (spec.account) {
      await post(page, `/wallets/${wallet.id}/accounts`, { ...spec.account, accountingStartDate: today });
    }
  }
  const mainWalletId = walletIds[0];
  const primary = await apiRequest(page, 'POST', `/wallets/${mainWalletId}/set-primary`);
  expect(primary.status, `set-primary: ${JSON.stringify(primary.body)}`).toBeLessThan(300);
  // Rates are stored to the primary wallet's currency: entered once it is USD.
  for (const date of [today, null]) {
    const rate = await apiRequest(page, 'PUT', '/exchange-rates/manual', { fromCurrencyId: eurId, toCurrencyId: usdId, rate: '1.10', date });
    expect(rate.status, `PUT /exchange-rates/manual: ${JSON.stringify(rate.body)}`).toBe(200);
  }

  // Reserves (ADR-0032) at 1.10: 500 EUR on the whole primary wallet — its EUR account 300 EUR + the rest in USD (mixed
  // coverage); 200 EUR (220 USD) on «Наличные» 280 USD. Then EUR → USD 1.50: «Наличные» need 300 USD — a deficit of 20 USD.
  const fund = await post<{ id: string }>(page, '/funds', { name: `E2E 165 фонд ${stamp}`, kind: 'Goal', currencyId: eurId, targetAmount: '3000' });
  created.fundIds.push(fund.id);
  await post(page, `/funds/${fund.id}/reserve`, { walletId: mainWalletId, accountId: null, currencyId: eurId, amount: '500' }, 200);
  await post(page, `/funds/${fund.id}/reserve`, { walletId: walletIds[2], accountId: null, currencyId: eurId, amount: '200' }, 200);
  // The plan values the start of the month on the day before it: that date gets the rate too (no «Нет курса» in the fixture).
  const dayBeforeMonth = new Date(Date.UTC(Number(month.slice(0, 4)), Number(month.slice(5, 7)) - 1, 0)).toISOString().slice(0, 10);
  // With the rates stub (CI, the README command): the source answers 1.50 too, so no background refresh started by the
  // wallets above can bring its rate back over the manual one after the reference answers are read.
  if (RATES_STUB_URL) await setStubEurUsd(page, '1.50');
  for (const date of [today, dayBeforeMonth, null]) {
    const rate = await apiRequest(page, 'PUT', '/exchange-rates/manual', { fromCurrencyId: eurId, toCurrencyId: usdId, rate: '1.50', date });
    expect(rate.status, `PUT /exchange-rates/manual: ${JSON.stringify(rate.body)}`).toBe(200);
  }

  const incomeType = await ensureOperationType(page, 'E2E 165 Зарплата', 'Доход');
  const expenseType = await ensureOperationType(page, 'E2E 165 Аренда', 'Расход');
  const foodType = await ensureOperationType(page, 'E2E 165 Продукты', 'Расход');
  const plannedIds: string[] = [];
  for (const [typeId, amount, days, description] of [
    [incomeType, '3000', 3, 'E2E 165 зарплата'],
    [expenseType, '1200', 6, 'E2E 165 аренда'],
    [expenseType, '350', 12, 'E2E 165 связь и интернет'],
  ] as const) {
    const planned = await post<{ id: string }>(page, '/planned-transactions', {
      operationTypeId: typeId,
      amount,
      currencyId: usdId,
      walletId: mainWalletId,
      description: `${description} ${stamp}`,
      startDate: dayInMonth(today, days),
      recurrence: null,
    });
    plannedIds.push(planned.id);
    created.plannedIds.push(planned.id);
  }
  const expense = await post<{ id: string }>(page, '/operations', { walletId: mainWalletId, operationTypeId: foodType, amount: '42.5', operationDate: today, currencyId: usdId });
  created.operationIds.push(expense.id);

  // A saved plan of the month in USD (#114: one open plan per month and scope — other open plans of the month are archived).
  const planPrefix = `E2E 165 план ${stamp}`;
  created.planPrefix = planPrefix;
  await archiveOpenPlansOverlapping(page, `${month}-01`, lastDayOf(month));
  const plan = await post<{ id: string; version: number }>(page, '/financial-plans', { name: planPrefix, from: `${month}-01`, to: lastDayOf(month), currencyId: usdId });
  const template = await apiRequest(page, 'PUT', `/financial-plans/${plan.id}/template`, {
    version: plan.version,
    entries: [
      { kind: 'PlannedTransaction', sourceId: plannedIds[0] },
      { kind: 'PlannedTransaction', sourceId: plannedIds[1] },
      { kind: 'PlannedTransaction', sourceId: plannedIds[2] },
      { kind: 'Everyday', name: 'Еда', amount: '900', operationTypeIds: [foodType] },
    ],
  });
  expect(template.status, `PUT template: ${JSON.stringify(template.body)}`).toBe(200);

  // Reference answers of #160: one date, one currency (USD), one scope (SpendableIncluded).
  const daily = await apiRequest<{ asOf: string; freeEnd: MoneyDto; availableToMonthEnd: MoneyDto | null }>(page, 'GET', `/reporting/daily-finance?currencyId=${usdId}`);
  expect(daily.status).toBe(200);
  const freeFunds = await apiRequest<{ wallets: Array<{ walletId: string; free: MoneyDto; reserved: MoneyDto; deficit: MoneyDto }> }>(page, 'GET', '/reporting/free-funds');
  expect(freeFunds.status).toBe(200);
  const from = `${month}-01`;
  const to = lastDayOf(month);
  const planReport = await apiRequest<{
    position: { free: MoneyDto | null };
    totals: { schedule: { netPlannedFlow: MoneyDto | null }; balances: { freeEnd: MoneyDto | null; minFree: { amount: MoneyDto | null } } };
  }>(page, 'GET', `/reporting/financial-plan?from=${from}&to=${to}&currencyId=${usdId}&scope=SpendableIncluded`);
  expect(planReport.status, JSON.stringify(planReport.body)).toBe(200);

  return {
    stamp,
    today,
    month,
    usdId,
    eurId,
    walletIds,
    walletNames: walletSpecs.map((spec) => spec.name),
    mainWalletId,
    previousPrimaryId,
    fundIds: [fund.id],
    plannedIds,
    operationIds: [expense.id],
    planPrefix,
    planningPath: `/planning?currencyId=${usdId}`,
    reference: {
      asOf: daily.body!.asOf,
      currency: 'USD',
      scope: 'SpendableIncluded',
      dailyFinance: { freeEnd: daily.body!.freeEnd.amount, availableToMonthEnd: daily.body!.availableToMonthEnd?.amount ?? null },
      freeFunds: Object.fromEntries(
        freeFunds.body!.wallets.filter((w) => walletIds.includes(w.walletId)).map((w) => [w.walletId, { free: w.free.amount, reserved: w.reserved.amount, deficit: w.deficit.amount }]),
      ),
      plan: {
        freeNow: planReport.body!.position.free?.amount ?? null,
        netFlow: planReport.body!.totals.schedule.netPlannedFlow?.amount ?? null,
        freeEnd: planReport.body!.totals.balances.freeEnd?.amount ?? null,
        minFree: planReport.body!.totals.balances.minFree.amount?.amount ?? null,
        from,
        to,
      },
    },
  };
}

// ---- One combination ----

function routePath(route: RouteId): string {
  const f = fixture!;
  return route === 'dashboard' ? '/dashboard' : route === 'wallets' ? '/wallets' : f.planningPath;
}

/** The API answer the route needs before its data can be shown (a page of the same origin may ask more than once). */
function dataResponse(page: Page, route: RouteId) {
  const pathname = route === 'dashboard' ? '/api/v1/reporting/daily-finance' : route === 'wallets' ? '/api/v1/reporting/free-funds' : '/api/v1/reporting/financial-plan';
  return page.waitForResponse((res) => res.request().method() === 'GET' && new URL(res.url()).pathname === pathname, { timeout: 30_000 });
}

async function expectNoPlaceholder(page: Page): Promise<void> {
  const main = page.locator('#main-content');
  await expect(main.locator('app-loading-state, app-skeleton').filter({ visible: true })).toHaveCount(0);
  await expect(main.locator('app-error-state').filter({ visible: true })).toHaveCount(0);
}

async function expectAmount(locator: Locator, expected: string | null, what: string): Promise<void> {
  expect(expected, `${what}: the reference answer has a value`).not.toBeNull();
  await expect
    .poll(async () => Math.abs(numberIn(await locator.textContent()) - Number(expected)), { message: `${what} = ${expected}` })
    .toBeLessThanOrEqual(0.0051);
}

/** Waits for the filled state of the route and reconciles its visible values with the reference answers. */
async function expectFilled(page: Page, route: RouteId): Promise<Record<string, unknown>> {
  const f = fixture!;
  const main = page.locator('#main-content');
  await expect(main.getByRole('heading', { level: 1, name: ROUTES.find((r) => r.id === route)!.heading }).first()).toBeVisible();
  await expectNoPlaceholder(page);
  if (route === 'dashboard') {
    await expect(main.locator('.dash-cell--quick button[type="submit"]')).toBeVisible();
    await expectAmount(main.locator('[data-metric="free-end"] dd'), f.reference.dailyFinance.freeEnd, 'Свободно на конец месяца');
    await expectAmount(main.locator('[data-metric="available"] dd'), f.reference.dailyFinance.availableToMonthEnd, 'Доступно до конца месяца');
    return { freeEnd: f.reference.dailyFinance.freeEnd, available: f.reference.dailyFinance.availableToMonthEnd };
  }
  if (route === 'wallets') {
    const rows = main.locator('[data-wallet-card]');
    for (const walletId of f.walletIds) {
      await expect(main.locator(`[data-wallet-card][data-wallet-id="${walletId}"]`)).toHaveCount(1);
    }
    expect(await rows.count()).toBeGreaterThanOrEqual(5);
    const panel = main.locator('[data-wallet-panel]');
    if ((await panel.count()) > 0) {
      // The split layout: the panel of the selected wallet; its «Свободно» equals /reporting/free-funds.
      // The selected wallet by the panel's name (the row's «selected» class differs between renderers).
      const name = (await panel.locator('.detail__name').first().textContent({ timeout: 10_000 }))?.trim() ?? '';
      const index = f.walletNames.indexOf(name);
      const selectedId = index >= 0 ? f.walletIds[index] : null;
      const reference = selectedId ? f.reference.freeFunds[selectedId] : undefined;
      if (reference) {
        const free = panel.locator('.line', { has: page.locator('dt', { hasText: /^Свободно/ }) }).locator('dd').first();
        await expectAmount(free, reference.free, 'панель: Свободно');
        return { selectedWalletId: selectedId, free: reference.free };
      }
      return { selectedWalletId: selectedId, free: null };
    }
    return { split: false };
  }
  const summary = main.locator('[data-overview-summary]');
  await expect(summary.locator('[data-summary]')).toHaveCount(4);
  await expect(main.locator('[data-overview-details-toggle]')).toHaveAttribute('aria-expanded', 'false');
  await expectAmount(summary.locator('[data-summary="free-now"] .pos__value'), f.reference.plan.freeNow, 'Свободно на дату расчёта');
  await expectAmount(summary.locator('[data-summary="net-flow"] .pos__value'), f.reference.plan.netFlow, 'Чистый плановый поток');
  await expectAmount(summary.locator('[data-summary="free-end"] .pos__value'), f.reference.plan.freeEnd, 'Свободно на конец периода');
  await expectAmount(summary.locator('[data-summary="min-free"] .pos__value'), f.reference.plan.minFree, 'Минимум свободных средств');
  await expect(main.locator('svg[role="img"]').filter({ visible: true }).first()).toBeVisible();
  return { ...f.reference.plan };
}

async function runCombination(page: Page, combo: Combination): Promise<void> {
  // The size first, then a fresh document of the route: the screen is opened directly at the target size.
  await page.setViewportSize({ width: combo.width, height: combo.height });
  await page.evaluate(({ key, id }) => localStorage.setItem(key, id), { key: catalog.storageKey, id: combo.theme });
  const response = dataResponse(page, combo.route);
  await page.goto(routePath(combo.route));
  const baselineProblems: string[] = [];
  /** A baseline run records what the old screen does not do (the first line of the failed check) and goes on. */
  const soft = async <T>(what: string, check: () => Promise<T>): Promise<T | null> => {
    if (!BASELINE) return check();
    try {
      return await check();
    } catch (error) {
      baselineProblems.push(`${what}: ${String((error as Error).message ?? error).replace(/\u001b\[[0-9;]*m/g, '').split('\n')[0]}`);
      return null;
    }
  };
  await soft('data request', async () => expect((await response).status(), `${combo.id}: the data request`).toBe(200));
  await expect(page.locator('html')).toHaveAttribute('data-theme-ready', combo.theme);
  expect(await page.evaluate(async () => (await document.fonts.ready).status)).toBe('loaded');
  const reconciled = await soft('filled state of the new composition', () => expectFilled(page, combo.route));
  await page.evaluate(() => window.scrollTo(0, 0));
  const screenshot = `${combo.id}.png`;
  await page.screenshot({ path: path.join(OUT_DIR, screenshot) });
  const measurements = await measure(page, combo.route);

  const problems = [...baselineProblems, ...layoutProblems(measurements)];
  if (combo.width === 1440) {
    for (const [key, value] of Object.entries(measurements.firstScreen)) {
      if (!value?.fullyVisible) problems.push(`1440 first screen: ${key} ${value ? `not fully visible (${value.top}…${value.bottom})` : 'missing'}`);
    }
  }
  writeFileSync(
    path.join(COMBO_DIR, `${combo.id}.json`),
    JSON.stringify({ ...combo, screenshot, reconciled, measurements, problems }, null, 2),
  );
}

// ---- Tests ----

test.beforeEach(async ({ page }) => {
  await login(page);
});

test('матрица: 3 маршрута × 8 тем реестра × 3 размера = 72 уникальных сочетания', async () => {
  expect(THEMES.map((theme) => theme.id)).toHaveLength(8);
  expect(new Set(THEMES.map((theme) => theme.id)).size).toBe(8);
  expect(COMBINATIONS).toHaveLength(72);
  expect(new Set(COMBINATIONS.map((combo) => combo.id)).size).toBe(72);
  expect(new Set(COMBINATIONS.map((c) => `${c.route}|${c.theme}|${c.width}|${c.height}`)).size).toBe(72);
  rmSync(COMBO_DIR, { recursive: true, force: true });
  mkdirSync(COMBO_DIR, { recursive: true });
});

test('данные: одна заполненная фикстура через API и эталонные ответы #160 на одну дату', async ({ page }) => {
  test.setTimeout(120_000);
  fixture = await seedFixture(page);
  expect(Object.keys(fixture.reference.freeFunds)).toHaveLength(5);
  // The deficit of «Наличные» and the mixed coverage of the primary wallet are in the fixture (not a fresh/empty state).
  expect(Number(fixture.reference.freeFunds[fixture.walletIds[2]].deficit)).toBeGreaterThan(0);
  expect(Number(fixture.reference.freeFunds[fixture.mainWalletId].reserved)).toBeGreaterThan(0);
});

for (const theme of THEMES) {
  test(`сочетания темы ${theme.id}: 3 маршрута × 3 размера`, async ({ page }) => {
    test.setTimeout(BASELINE ? 900_000 : 300_000);
    expect(fixture, 'the fixture is seeded').not.toBeNull();
    for (const combo of COMBINATIONS.filter((c) => c.theme === theme.id)) {
      await test.step(combo.id, () => runCombination(page, combo));
    }
  });
}

test('манифест: ровно 72 сочетания без пропусков и лишних, с замерами и эталонами', async () => {
  const recorded = readdirSync(COMBO_DIR)
    .filter((name) => name.endsWith('.json'))
    .map((name) => JSON.parse(readFileSync(path.join(COMBO_DIR, name), 'utf8')) as Combination & { problems: string[]; screenshot: string });
  const ids = recorded.map((entry) => entry.id).sort();
  expect(ids).toEqual(COMBINATIONS.map((combo) => combo.id).sort());
  expect(new Set(ids).size).toBe(72);
  const withProblems = recorded.filter((entry) => entry.problems.length > 0);
  writeFileSync(
    path.join(OUT_DIR, 'manifest.json'),
    JSON.stringify(
      {
        issue: 165,
        generatedAt: new Date().toISOString(),
        commit: process.env['GITHUB_SHA'] ?? process.env['E2E_COMMIT'] ?? null,
        baseline: BASELINE,
        frontendCommit: process.env['E2E_FRONTEND_COMMIT'] ?? null,
        themes: THEMES.map((theme) => theme.id),
        routes: ROUTES.map((route) => route.id),
        sizes: SIZES.map((size) => `${size.width}x${size.height}`),
        count: recorded.length,
        unique: new Set(ids).size,
        withProblems: withProblems.length,
        reference: fixture?.reference ?? null,
        combinations: COMBINATIONS.map((combo) => recorded.find((entry) => entry.id === combo.id)),
      },
      null,
      2,
    ),
  );
});

test('смена темы без перезагрузки: черновик быстрой записи и раскрытый «Расчёт и исполнение» остаются', async ({ page }) => {
  test.skip(BASELINE, 'the new composition only (E2E_LAYOUT_BASELINE)');
  const [first, second] = [THEMES[0], THEMES[1]];
  await page.setViewportSize({ width: 1440, height: 900 });
  await page.evaluate(({ key, id }) => localStorage.setItem(key, id), { key: catalog.storageKey, id: first.id });

  const switchTheme = async (target: ThemeMeta) => {
    await page.locator('[data-menu-trigger="theme"]').filter({ visible: true }).first().click();
    await page.locator('#theme-menu button').filter({ hasText: target.label }).first().click();
    await expect(page.locator('html')).toHaveAttribute('data-theme-ready', target.id);
  };

  await page.goto('/dashboard');
  await expect(page.locator('html')).toHaveAttribute('data-theme-ready', first.id);
  await page.evaluate(() => ((window as unknown as { __e2eNoReload: boolean }).__e2eNoReload = true));
  const quick = page.locator('.dash-cell--quick');
  const amount = quick.locator('input[formcontrolname="amount"]');
  await amount.fill('123.45');
  await quick.locator('app-suggest-input input').first().fill('E2E 165 черновик');
  await switchTheme(second);
  await expect(amount).toHaveValue('123.45');
  await expect(quick.locator('app-suggest-input input').first()).toHaveValue('E2E 165 черновик');
  expect(await page.evaluate(() => (window as unknown as { __e2eNoReload?: boolean }).__e2eNoReload)).toBe(true);
  // Nothing was saved by the switch.
  await expect(page.getByText('Операция создана')).toHaveCount(0);

  await page.goto(fixture!.planningPath);
  await expect(page.locator('html')).toHaveAttribute('data-theme-ready', second.id);
  const toggle = page.locator('#main-content [data-overview-details-toggle]');
  await expect(toggle).toHaveAttribute('aria-expanded', 'false');
  await toggle.click();
  await expect(toggle).toHaveAttribute('aria-expanded', 'true');
  await switchTheme(first);
  await expect(page.locator('#main-content [data-overview-details-toggle]')).toHaveAttribute('aria-expanded', 'true');
  expect(new URL(page.url()).pathname + new URL(page.url()).search).toBe(fixture!.planningPath);
});

test('клавиатура: Enter выбирает кошелёк, Enter/Пробел раскрывают и сворачивают «Расчёт и исполнение»', async ({ page }) => {
  test.skip(BASELINE, 'the new composition only (E2E_LAYOUT_BASELINE)');
  const f = fixture!;
  await page.setViewportSize({ width: 1440, height: 900 });
  await page.evaluate(({ key, id }) => localStorage.setItem(key, id), { key: catalog.storageKey, id: THEMES[0].id });
  await page.goto('/wallets');
  const target = f.walletIds[3];
  const link = page.locator(`[data-wallet-card][data-wallet-id="${target}"] a[href]`).first();
  await link.focus();
  await page.keyboard.press('Enter');
  await expect(page).toHaveURL(new RegExp(`wallet=${target}`));
  await expect(page.locator('[data-wallet-panel] .detail__name')).toHaveText(f.walletNames[3]);
  await expect(page.getByRole('dialog')).toHaveCount(0);
  await expect(link).toBeFocused();

  await page.goto(f.planningPath);
  const toggle = page.locator('#main-content [data-overview-details-toggle]');
  await expect(toggle).toHaveAttribute('aria-expanded', 'false');
  await toggle.focus();
  await page.keyboard.press('Enter');
  await expect(toggle).toHaveAttribute('aria-expanded', 'true');
  await expect(toggle).toBeFocused();
  await page.keyboard.press('Space');
  await expect(toggle).toHaveAttribute('aria-expanded', 'false');
  await expect(toggle).toBeFocused();
});

test('мобильный возврат (390): «Назад» после перехода из нижней панели возвращает экран с данными', async ({ page }) => {
  test.skip(BASELINE, 'the new composition only (E2E_LAYOUT_BASELINE)');
  const f = fixture!;
  await page.setViewportSize({ width: 390, height: 900 });
  await page.evaluate(({ key, id }) => localStorage.setItem(key, id), { key: catalog.storageKey, id: THEMES[0].id });
  for (const route of ['dashboard', 'wallets', 'planning'] as const) {
    const start = routePath(route);
    await page.goto(start);
    await expectFilled(page, route);
    // Any other section from the bottom bar (outside the page area), then the browser's «Назад».
    const otherHref = route === 'wallets' ? '/dashboard' : '/wallets';
    const link = page.locator(`a[href="${otherHref}"]`).filter({ visible: true }).and(page.locator(':not(#main-content *)')).first();
    await link.click();
    await expect(page).toHaveURL(new RegExp(`${otherHref}($|\\?)`));
    const back = dataResponse(page, route);
    await page.goBack();
    await back;
    expect(new URL(page.url()).pathname + new URL(page.url()).search).toBe(start);
    await expectFilled(page, route);
  }
  // «Кошельки»: a tapped row opens the detail over the list; «Назад» leaves no open overlay behind.
  await page.goto('/wallets');
  await page.locator(`[data-wallet-card][data-wallet-id="${f.walletIds[1]}"] a[href]`).first().click();
  await expect(page.getByRole('dialog', { name: f.walletNames[1] })).toBeVisible();
  await page.goBack();
  await expect(page.getByRole('dialog', { name: f.walletNames[1] })).toBeHidden();
  await expect(page.locator('[data-wallet-card]').first()).toBeVisible();
});


test('замеры: ни в одном из 72 сочетаний нет отклонений (список по идентификаторам)', async () => {
  test.skip(BASELINE, 'the new composition only (E2E_LAYOUT_BASELINE)');
  const manifest = JSON.parse(readFileSync(path.join(OUT_DIR, 'manifest.json'), 'utf8')) as { combinations: Array<{ id: string; problems: string[] }> };
  const deviations = Object.fromEntries(manifest.combinations.filter((entry) => entry.problems.length > 0).map((entry) => [entry.id, entry.problems]));
  expect(deviations).toEqual({});
});

/** Cleanup also after a failure (a serial failure skips the remaining tests). */
test.afterAll(async ({ browser }, testInfo) => {
  // Other spec files of the same run see the stub's fixed data again.
  if (RATES_STUB_URL && ENABLED) await ratesStub('POST', '/__stub/reset').catch(() => undefined);
  const f = created;
  if (f.walletIds.length === 0) return;
  const page = await browser.newPage({ baseURL: testInfo.project.use.baseURL });
  await login(page);
  if (f.planPrefix) await removePlansNamed(page, f.planPrefix).catch(() => undefined);
  for (const id of f.operationIds) await apiRequest(page, 'DELETE', `/operations/${id}`).catch(() => undefined);
  for (const id of f.plannedIds) await apiRequest(page, 'POST', `/planned-transactions/${id}/finish`).catch(() => undefined);
  for (const id of f.fundIds) await apiRequest(page, 'POST', `/funds/${id}/close`).catch(() => undefined);
  if (f.previousPrimaryId) await apiRequest(page, 'POST', `/wallets/${f.previousPrimaryId}/set-primary`).catch(() => undefined);
  for (const id of f.walletIds) {
    // Deleted when it has no history (an archived wallet still counts in the total of the next run), archived otherwise.
    const deleted = await apiRequest(page, 'DELETE', `/wallets/${id}`).catch(() => null);
    if (deleted?.status !== 204) await apiRequest(page, 'POST', `/wallets/${id}/archive`).catch(() => undefined);
  }
  await page.close();
});
