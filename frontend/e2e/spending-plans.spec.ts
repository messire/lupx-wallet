import { test, expect, login, createWallet, apiRequest, isoDateDaysAgo, dateField, ensureOperationType } from './fixtures';
import type { Locator, Page } from '@playwright/test';

/**
 * «Планы расходов» on the real API (issue #67, ADR-0019): a USD wallet, a plan of 1000 USD for 20 days created through
 * the form (start five days ago), expenses 30, 65, 45, 60, 20 on the first five days through the API. The detail shows
 * the ADR oracle: spent 220, remaining 780, deviation +30, dynamic limit 52 at the end of yesterday, 52 a day on average
 * from today, 20 rows in the table. The plan appears in the list; the main page links to the section (the widget is replaced, ADR-0020 §3); deleted at the end.
 */

interface IdDto {
  id: string;
}

interface CurrencyDto {
  id: string;
  code: string;
}

/** Decimal strings in the UI compared as numbers ("52", "52.00 USD", "+30.00" are the same). */
function numberIn(text: string | null): number {
  const match = (text ?? '').replace(/[\s  ]/g, '').replace('−', '-').match(/[-+]?\d+(?:[.,]\d+)?/);
  return match ? Number(match[0].replace(',', '.')) : NaN;
}

function metric(page: Page, key: string): Locator {
  return page.locator(`[data-metric="${key}"] .metric-tile__value`);
}

async function expectAmount(locator: Locator, amount: number): Promise<void> {
  await expect.poll(async () => numberIn(await locator.textContent())).toBe(amount);
}

test.beforeEach(async ({ page }) => {
  await login(page);
});

test('Планы расходов: создание через форму, оракул ADR-0019 в детали, список, ссылка с главной, удаление', async ({ page }) => {
  const stamp = Date.now();
  const walletName = `E2E план расходов ${stamp}`;
  const planName = `E2E темп ${stamp}`;
  const start = isoDateDaysAgo(5);
  const end = isoDateDaysAgo(-14);

  const walletId = await createWallet(page, {
    name: walletName,
    initialBalance: '2000',
    currencyCode: 'USD',
    accountingStartDate: isoDateDaysAgo(10),
  });
  expect(walletId).not.toBe('');
  const { body: currencies } = await apiRequest<{ data: CurrencyDto[] }>(page, 'GET', '/currencies?limit=100');
  const usdId = currencies!.data.find((currency) => currency.code === 'USD')!.id;
  const typeId = await ensureOperationType(page, `E2E расход темпа ${stamp}`, 'Расход');

  // ---- Create through the form ----
  await page.goto('/planning/spending');
  await page.getByRole('button', { name: 'Новый план' }).click();
  const dialog = page.getByRole('dialog', { name: 'Новый план расходов' });
  await expect(dialog).toBeVisible();
  await dialog.locator('input[formcontrolname="name"]').fill(planName);
  const currency = dialog.locator('app-select[formcontrolname="currencyId"]').getByRole('combobox');
  await currency.click();
  await page.getByRole('option', { name: /^USD — / }).click();
  await dialog.locator('input[formcontrolname="amount"]').fill('1000');
  await dateField(dialog, 'startDate').fill(start);
  await dateField(dialog, 'endDate').fill(end);
  await dialog.getByRole('checkbox', { name: walletName }).check();

  const [response] = await Promise.all([
    page.waitForResponse((res) => res.request().method() === 'POST' && new URL(res.url()).pathname === '/api/v1/spending-plans'),
    dialog.getByRole('button', { name: 'Создать', exact: true }).click(),
  ]);
  expect(response.status()).toBe(201);
  const planId = ((await response.json()) as IdDto).id;
  await expect(page).toHaveURL(new RegExp(`/planning/spending/${planId}`));

  // ---- Expenses on the first five days ----
  const operationIds: string[] = [];
  const amounts = ['30', '65', '45', '60', '20'];
  try {
    for (const [index, amount] of amounts.entries()) {
      const created = await apiRequest<IdDto>(page, 'POST', '/operations', {
        walletId,
        operationTypeId: typeId,
        amount,
        operationDate: isoDateDaysAgo(5 - index),
        currencyId: usdId,
      });
      expect(created.status, JSON.stringify(created.body)).toBe(201);
      operationIds.push(created.body!.id);
    }

    // ---- Detail: the ADR-0019 oracle ----
    await page.reload();
    await expectAmount(metric(page, 'amount'), 1000);
    await expectAmount(metric(page, 'spent'), 220);
    await expectAmount(metric(page, 'remaining'), 780);
    await expectAmount(metric(page, 'daily'), 50);
    await expectAmount(metric(page, 'dynamic'), 52);
    await expectAmount(metric(page, 'today'), 52);
    await expectAmount(metric(page, 'deviation'), 30);
    await expect(page.locator('.days-table tbody tr')).toHaveCount(20);
    await expect(page.getByRole('img').first()).toBeVisible();

    // ---- List and Обзор widget ----
    await page.goto('/planning/spending');
    await expect(page.getByText(planName)).toBeVisible();
    // ADR-0019 §11 widget is replaced (ADR-0020 §3, R2): the main page links to the section instead.
    await page.goto('/dashboard');
    await expect(page.locator('a[data-link="spending"][href="/planning/spending"]')).toBeVisible();
    await expect(page.locator('app-dashboard-spending, [data-slot="dashboard.spending"]')).toHaveCount(0);

    // ---- Delete with confirmation ----
    await page.goto(`/planning/spending/${planId}`);
    await page.getByRole('button', { name: 'Удалить', exact: true }).first().click();
    const confirm = page.getByRole('dialog').last();
    await confirm.getByRole('button', { name: 'Удалить', exact: true }).click();
    await expect(page).toHaveURL(/\/planning\/spending$/);
    const after = await apiRequest(page, 'GET', `/spending-plans/${planId}`);
    expect(after.status).toBe(404);
  } finally {
    for (const id of operationIds) {
      await apiRequest(page, 'DELETE', `/operations/${id}`);
    }
    await apiRequest(page, 'DELETE', `/spending-plans/${planId}`);
  }
});
