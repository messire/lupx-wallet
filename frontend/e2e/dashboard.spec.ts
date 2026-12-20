import { test, expect, login, apiRequest, ensureOperationType, chooseOperationType } from './fixtures';
import type { Locator, Page } from '@playwright/test';

/**
 * Главная (ADR-0020 §3, R2) on the real API: the metrics are the server read model GET /reporting/daily-finance as is; an
 * expense from the quick form raises «Потрачено сегодня» and lowers the free balance by its amount, the page reads the
 * metrics again without a reload; after the operation is deleted the metrics return. The former blocks are links to their
 * sections; at 390 px the page has no horizontal overflow.
 */

interface Money {
  amount: string;
  currencyId: string;
}

interface DailyFinanceDto {
  asOf: string;
  balances: { free: Money; total: Money };
  spending: { today: Money; week: Money; month: Money };
  freeEnd: Money;
  availableToMonthEnd: Money;
  dailyLimit: { amount: Money | null };
}

interface OperationDto {
  id: string;
  operationDate: string;
  currencyId: string;
}

/** Decimal strings in the UI compared as numbers ("1 600.00 USD" → 1600). */
function numberIn(text: string | null): number {
  const match = (text ?? '').replace(/[\s  ]/g, '').replace('−', '-').match(/[-+]?\d+(?:[.,]\d+)?/);
  return match ? Number(match[0].replace(',', '.')) : NaN;
}

function metric(page: Page, key: string): Locator {
  return page.locator(`[data-metric="${key}"] dd`);
}

async function expectAmount(locator: Locator, amount: number): Promise<void> {
  // The page shows 2 decimals of the server value: 15.625 is shown as 15.63 — half a cent apart (date-dependent).
  await expect
    .poll(async () => Math.abs(numberIn(await locator.textContent()) - amount))
    .toBeLessThanOrEqual(0.005 + 1e-9);
}

async function dailyFinance(page: Page): Promise<DailyFinanceDto> {
  const result = await apiRequest<DailyFinanceDto>(page, 'GET', '/reporting/daily-finance');
  expect(result.status, 'GET /reporting/daily-finance (the e2e user needs a primary wallet)').toBe(200);
  return result.body!;
}

/** Every metric of the page equals the server value. */
async function expectMetricsOf(page: Page, daily: DailyFinanceDto): Promise<void> {
  await expectAmount(metric(page, 'spent-today'), Number(daily.spending.today.amount));
  await expectAmount(metric(page, 'spent-week'), Number(daily.spending.week.amount));
  await expectAmount(metric(page, 'spent-month'), Number(daily.spending.month.amount));
  await expectAmount(metric(page, 'free-end'), Number(daily.freeEnd.amount));
  await expectAmount(metric(page, 'available'), Number(daily.availableToMonthEnd.amount));
  if (daily.dailyLimit.amount) {
    await expectAmount(page.locator('[data-metric="daily-limit"] .daily__limit-value'), Number(daily.dailyLimit.amount.amount));
  }
}

test.beforeEach(async ({ page }) => {
  await login(page);
});

test('Главная: показатели с сервера, быстрый расход и удаление операции меняют их без перезагрузки, ссылки на разделы, 390 px', async ({ page }) => {
  const typeName = 'E2E Главная расход';
  await ensureOperationType(page, typeName, 'Расход');
  const amount = 7.25;
  let operationId: string | null = null;

  try {
    const before = await dailyFinance(page);
    await page.goto('/dashboard');
    await expect(page.getByRole('heading', { level: 1, name: 'Главная' })).toBeVisible();
    await expect(page.getByRole('heading', { name: 'Дневной лимит' })).toBeVisible();
    await expect(page.locator('[data-metric="free-end"]')).toContainText('Свободно на конец месяца');
    await expect(page.locator('[data-metric="available"]')).toContainText('Доступно до конца месяца');
    await expectMetricsOf(page, before);

    // The former blocks are in their sections: links, not widgets (the spending plan widget is replaced).
    await expect(page.locator('.dash-cell--links a[data-link]')).toHaveCount(8);
    await expect(page.locator('app-dashboard-spending, app-forecast-step-chart, app-dashboard-wallets')).toHaveCount(0);

    // ---- Quick expense: today, the primary wallet by default ----
    const quick = page.locator('app-dashboard-quick-entry');
    await quick.locator('input[name="quick-amount"]').fill(String(amount));
    await chooseOperationType(quick, typeName);
    const [response] = await Promise.all([
      page.waitForResponse((res) => res.request().method() === 'POST' && new URL(res.url()).pathname === '/api/v1/operations'),
      quick.getByRole('button', { name: 'Добавить расход' }).click(),
    ]);
    expect(response.status()).toBe(201);
    const created = (await response.json()) as OperationDto;
    operationId = created.id;
    expect(created.operationDate).toBe(before.asOf);
    await expect(quick.locator('input[name="quick-amount"]')).toHaveValue('');

    const afterCreate = await dailyFinance(page);
    expect(Number(afterCreate.spending.today.amount)).toBeCloseTo(Number(before.spending.today.amount) + amount, 2);
    expect(Number(afterCreate.balances.free.amount)).toBeCloseTo(Number(before.balances.free.amount) - amount, 2);
    // No reload: the page re-read the server metrics after its own write.
    await expectMetricsOf(page, afterCreate);
    // Issue #137: no «Последние операции» block on the main page; the journal lives in «Операции».
    await expect(page.getByRole('heading', { name: 'Последние операции' })).toHaveCount(0);

    // ---- Delete the operation: the metrics return ----
    const deleted = await apiRequest(page, 'DELETE', `/operations/${operationId}`);
    expect(deleted.status).toBe(204);
    operationId = null;
    await page.goto('/operations');
    await page.goto('/dashboard');
    const afterDelete = await dailyFinance(page);
    expect(Number(afterDelete.spending.today.amount)).toBeCloseTo(Number(before.spending.today.amount), 2);
    expect(Number(afterDelete.balances.free.amount)).toBeCloseTo(Number(before.balances.free.amount), 2);
    await expectMetricsOf(page, afterDelete);

    // ---- 390 px: one column, no horizontal overflow ----
    await page.setViewportSize({ width: 390, height: 844 });
    await expect(page.locator('[data-metric="daily-limit"]')).toBeVisible();
    const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
    expect(overflow).toBeLessThanOrEqual(1);
    await expect(quick.getByRole('button', { name: 'Добавить расход' })).toBeVisible();
  } finally {
    if (operationId) {
      await apiRequest(page, 'DELETE', `/operations/${operationId}`);
    }
  }
});
