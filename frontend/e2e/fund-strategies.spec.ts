import { readFileSync } from 'node:fs';
import path from 'node:path';
import { test, expect, login, createWallet, chooseOption, apiRequest } from './fixtures';

/**
 * R3 (issue #79, ADR-0020 §4): a fund with the «Фиксированный взнос» strategy on an explicit account and day; the fund
 * detail shows reserved, spent and covered separately with the strategy and the nearest contribution; the «Взносы» tab
 * lists the open contribution, executes it partially (100 of 150), and the history row cancels and restores the
 * remainder explicitly; the reserve follows exactly. Every theme shows the tab at 390 px without horizontal overflow.
 * No exchange rates are needed (one currency).
 */

interface MoneyDto {
  amount: string;
}

interface FundDto {
  id: string;
  reserved: MoneyDto;
  covered: MoneyDto;
  strategy: string;
  nextContribution: { date: string; amount: MoneyDto | null } | null;
}

const catalog = JSON.parse(readFileSync(path.join(__dirname, '../src/app/themes/themes.json'), 'utf8')) as {
  storageKey: string;
  themes: { id: string }[];
};

const amountOf = (money: MoneyDto | null | undefined): number => Number(money?.amount ?? NaN);

test.beforeEach(async ({ page }) => {
  await login(page);
});

test('Фиксированный взнос: деталь фонда, частичное исполнение, отмена и возврат остатка, все темы на 390 px', async ({ page }) => {
  const stamp = Date.now();
  const walletName = `E2E взносы ${stamp}`;
  const fundName = `E2E цель ${stamp}`;
  const { body: settings } = await apiRequest<{ businessDate: string }>(page, 'GET', '/settings');
  const today = settings!.businessDate;
  const day = String(Number(today.slice(8, 10)));

  await page.goto('/wallets');
  await createWallet(page, { name: walletName, initialBalance: '5000' });

  await page.goto('/funds');
  await page.getByRole('button', { name: 'Создать фонд' }).click();
  const form = page.getByRole('dialog', { name: 'Новый фонд' });
  // #125: the type is chosen first.
  await form.getByRole('radiogroup', { name: 'Тип фонда' }).getByRole('radio', { name: 'Накопление' }).check();
  await form.locator('input[formcontrolname="name"]').fill(fundName);
  await form.locator('app-select[formcontrolname="currencyId"]').getByRole('combobox').click();
  await page.getByRole('option', { name: /^EUR — / }).click();
  await form.locator('input[formcontrolname="targetAmount"]').fill('400');
  await chooseOption(form, 'strategy', 'Фиксированный взнос');
  await chooseOption(form, 'account', `${walletName} · EUR`);
  await form.locator('input[formcontrolname="day"]').fill(day);
  await form.locator('input[formcontrolname="amount"]').fill('150');
  const [created] = await Promise.all([
    page.waitForResponse((res) => res.request().method() === 'POST' && new URL(res.url()).pathname === '/api/v1/funds'),
    form.getByRole('button', { name: 'Создать', exact: true }).click(),
  ]);
  expect(created.ok(), `POST /funds answered ${created.status()}`).toBe(true);
  const fund = (await created.json()) as FundDto;
  expect(fund.strategy).toBe('Fixed');
  expect(fund.nextContribution?.date).toBe(today);
  expect(amountOf(fund.nextContribution?.amount)).toBe(150);
  await expect(form).toBeHidden();

  try {
    const card = page.locator('.fund-card', { hasText: fundName });
    await card.getByRole('button', { name: fundName, exact: true }).click();
    const detail = page.getByRole('dialog', { name: fundName });
    await expect(detail).toContainText('Фиксированный взнос');
    await expect(detail).toContainText('Ближайший взнос');
    await expect(detail.getByTestId('fund-covered')).toContainText('0');
    await detail.getByRole('button', { name: 'Закрыть', exact: true }).click();

    await page.getByRole('tab', { name: 'Взносы' }).click();
    await expect(page).toHaveURL(/tab=contributions/);
    const rows = page.getByTestId('contribution-row').filter({ hasText: fundName });
    // Fixed 150 with 400 left: 150 / 150 / 100, then nothing more.
    await expect(rows).toHaveCount(3);
    await expect(rows.nth(0)).toContainText('150');
    await expect(rows.nth(2)).toContainText('100');
    const row = rows.first();
    await expect(row).toContainText('покрыт');

    await row.getByRole('button', { name: 'Исполнить' }).click();
    const execute = page.getByRole('dialog', { name: 'Исполнить взнос' });
    await expect(execute.locator('input[formcontrolname="total"]')).toHaveValue('150');
    await execute.locator('input[formcontrolname="total"]').fill('100');
    await execute.getByRole('button', { name: 'Исполнить', exact: true }).click();
    await expect(execute).toBeHidden();
    await expect(page.getByText('Взнос сохранён')).toBeVisible();

    const history = page.getByTestId('contribution-execution-row').filter({ hasText: fundName });
    await expect(history).toContainText('исполнен частично');
    await expect(row).toContainText('исполнено 100');
    expect(amountOf((await apiRequest<FundDto>(page, 'GET', `/funds/${fund.id}`)).body?.reserved)).toBe(100);

    await history.getByRole('button', { name: 'Отменить остаток' }).click();
    await expect(history).toContainText('остаток отменён');
    await expect(rows).toHaveCount(2);
    await expect(rows.first()).not.toContainText('исполнено');
    await history.getByRole('button', { name: 'Вернуть остаток' }).click();
    await expect(history).toContainText('исполнен частично');
    expect(amountOf((await apiRequest<FundDto>(page, 'GET', `/funds/${fund.id}`)).body?.reserved)).toBe(100);

    await page.setViewportSize({ width: 390, height: 844 });
    await page.addInitScript(() => localStorage.setItem('lw.theme.preview', '1'));
    for (const theme of catalog.themes) {
      await page.evaluate(({ key, id }) => localStorage.setItem(key, id), { key: catalog.storageKey, id: theme.id });
      await page.goto('/funds?tab=contributions');
      await expect(page.locator('html')).toHaveAttribute('data-theme-ready', theme.id);
      await expect(page.getByTestId('contribution-execution-row').filter({ hasText: fundName })).toBeVisible();
      const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
      expect(overflow, `horizontal overflow of «Взносы» in theme ${theme.id}`).toBeLessThanOrEqual(0);
    }
  } finally {
    await page.evaluate((key) => localStorage.removeItem(key), catalog.storageKey).catch(() => undefined);
    await apiRequest(page, 'POST', `/funds/${fund.id}/close`, {}).catch(() => undefined);
  }
});

/**
 * Release blocker #97: the legacy state (an occurrence on the R3 cutoff to reconcile) is made only by the migration, so the
 * server answers are stubbed. The tab shows the server's 409 when the initial reserve is already attributed, then the real
 * state after a partial reconciliation: the reconciled part in the history and the executed part of the open remainder.
 */
test('Сверка взноса на дату перехода: 409 сервера и действительное состояние после частичной сверки', async ({ page }) => {
  const money = (amount: string) => ({ amount, currencyId: 'c-e2e', currencyCode: 'EUR' });
  const key = { scheduleId: 'p-e2e', revision: 1, originalDate: '2026-12-15' };
  let reconciled: string | null = null;
  let attempts = 0;

  const item = () => ({
    fundId: 'f-e2e',
    fundName: 'E2E сверка',
    ...key,
    scheduleKind: 'ReservePlan',
    date: '2026-12-16',
    strategy: 'Manual',
    priority: 0,
    accountId: 'a-e2e',
    walletId: 'w-e2e',
    required: money(reconciled ? '40' : '100'),
    executed: money(reconciled ?? '0'),
    covered: money(reconciled ? '40' : '100'),
    shortfall: money('0'),
    coverage: 'Covered',
    occurrenceStatus: reconciled ? 'PartiallyExecuted' : 'NeedsReconciliation',
    needsReconciliation: !reconciled,
  });
  const record = () => ({
    id: 'e-e2e',
    fundId: 'f-e2e',
    ...key,
    scheduleKind: 'ReservePlan',
    accountId: 'a-e2e',
    plannedAmount: money('100'),
    executedAmount: money(reconciled ?? '0'),
    outstandingAmount: money('40'),
    status: 'PartiallyExecuted',
    isReconciliation: true,
    reconciledAmount: money(reconciled ?? '0'),
    createdAt: '2026-12-16T10:00:00Z',
    updatedAt: '2026-12-16T10:00:00Z',
  });

  await page.route('**/api/v1/reporting/fund-contributions**', (route) =>
    route.fulfill({
      json: { asOf: '2026-12-16', to: '2027-02-28', items: [item()], coverage: { metric: 'FreeBalance', status: reconciled ? 'Complete' : 'Partial', reasons: reconciled ? [] : ['Взнос требует сверки'] } },
    }),
  );
  await page.route('**/api/v1/funds/contribution-executions**', (route) => route.fulfill({ json: reconciled ? [record()] : [] }));
  await page.route('**/api/v1/funds/*/contributions/reconcile', async (route) => {
    attempts += 1;
    if (attempts === 1) {
      await route.fulfill({
        status: 409,
        contentType: 'application/problem+json',
        json: { type: 'https://lupexwallet/errors/fund-conflict', title: 'Fund conflict', status: 409, detail: 'Сверка не может привязать больше несверенного начального резерва счёта: 60.' },
      });
      return;
    }
    reconciled = (route.request().postDataJSON() as { executedAmount: string }).executedAmount;
    await route.fulfill({ json: record() });
  });

  await page.goto('/funds?tab=contributions');
  const row = page.getByTestId('contribution-row').filter({ hasText: 'E2E сверка' });
  await expect(row).toContainText('требует сверки');
  await row.getByRole('button', { name: 'Сверить' }).click();

  const dialog = page.getByRole('dialog', { name: 'Сверить взнос' });
  await dialog.locator('input[formcontrolname="total"]').fill('100');
  await dialog.getByRole('button', { name: 'Сверить', exact: true }).click();
  await expect(dialog.getByRole('alert')).toContainText('несверенного начального резерва счёта: 60');

  await dialog.locator('input[formcontrolname="total"]').fill('60');
  await dialog.getByRole('button', { name: 'Сверить', exact: true }).click();
  await expect(dialog).toBeHidden();

  await expect(row).toContainText('исполнен частично');
  await expect(row).toContainText('исполнено');
  await expect(row.getByRole('button', { name: 'Исполнить' })).toBeVisible();
  const history = page.getByTestId('contribution-execution-row').filter({ hasText: 'E2E сверка' });
  await expect(history.getByTestId('execution-reconciled')).toContainText('60');
});

/**
 * Release blocker #97 (ADR-0023 §6, the owner's decision of 2026-12-13): the start of a legacy plan changed before its cutoff
 * occurrence was reconciled — the occurrence stays «требует сверки» under revision 1 (stubbed: the state is made only by the
 * migration) and is reconciled from the history by its original key; the mark disappears after the reconciliation.
 */
test('Сверка взноса дня перехода, сохранённого по прежней ревизии плана', async ({ page }) => {
  const money = (amount: string) => ({ amount, currencyId: 'c-e2e', currencyCode: 'EUR' });
  const key = { scheduleId: 'p-e2e-kept', revision: 1, originalDate: '2026-12-15' };
  let request: Record<string, unknown> | null = null;

  const record = () => ({
    id: 'e-e2e-kept',
    fundId: 'f-e2e-kept',
    ...key,
    scheduleKind: 'ReservePlan',
    accountId: 'a-e2e',
    plannedAmount: money('100'),
    executedAmount: money(request ? '100' : '0'),
    outstandingAmount: money(request ? '0' : '100'),
    status: request ? 'Executed' : 'NeedsReconciliation',
    isReconciliation: true,
    reconciledAmount: money(request ? '100' : '0'),
    createdAt: '2026-12-16T10:00:00Z',
    updatedAt: '2026-12-16T10:00:00Z',
  });

  await page.route('**/api/v1/reporting/fund-contributions**', (route) =>
    route.fulfill({ json: { asOf: '2026-12-16', to: '2027-02-28', items: [], coverage: { metric: 'FreeBalance', status: 'Complete', reasons: [] } } }),
  );
  await page.route('**/api/v1/funds/contribution-executions**', (route) => route.fulfill({ json: [record()] }));
  await page.route('**/api/v1/funds/*/contributions/reconcile', async (route) => {
    request = route.request().postDataJSON() as Record<string, unknown>;
    await route.fulfill({ json: record() });
  });

  await page.goto('/funds?tab=contributions');
  const history = page.getByTestId('contribution-execution-row').filter({ hasText: '15.12.2026' });
  await expect(history).toContainText('требует сверки');
  await history.getByRole('button', { name: 'Сверить' }).click();

  const dialog = page.getByRole('dialog', { name: 'Сверить взнос' });
  await dialog.locator('input[formcontrolname="total"]').fill('100');
  await dialog.getByRole('button', { name: 'Сверить', exact: true }).click();
  await expect(dialog).toBeHidden();

  expect(request).toEqual({ ...key, executedAmount: '100' });
  await expect(history).not.toContainText('требует сверки');
  await expect(history).toContainText('исполнен');
});

/**
 * Release blocker #103 (ADR-0023 §6): the legacy plan was deleted (or its amount/account changed) before its cutoff was
 * reconciled — the cutoff stays as a record with its original amount and account (stubbed: the legacy state is made only
 * by the migration; the account is a real wallet so that its name is shown). The tab shows the original amount and account,
 * cancels and restores the remainder and reconciles it by its original key without any plan.
 */
test('Взнос дня перехода удалённого плана: исходные сумма и счёт, отмена, возврат и сверка по исходному ключу', async ({ page }) => {
  const stamp = Date.now();
  const walletName = `E2E счёт A ${stamp}`;
  await page.goto('/wallets');
  const accountId = await createWallet(page, { name: walletName });
  expect(accountId).toBeTruthy();

  const money = (amount: string) => ({ amount, currencyId: 'c-e2e', currencyCode: 'EUR' });
  const key = { scheduleId: 'p-e2e-deleted', revision: 1, originalDate: '2026-12-15' };
  let status: 'NeedsReconciliation' | 'RemainderCancelled' | 'Executed' = 'NeedsReconciliation';
  const requests: { action: string; body: Record<string, unknown> }[] = [];

  const record = () => ({
    id: 'e-e2e-deleted',
    fundId: 'f-e2e-deleted',
    ...key,
    scheduleKind: 'ReservePlan',
    accountId,
    plannedAmount: money('100'),
    executedAmount: money(status === 'Executed' ? '100' : '0'),
    outstandingAmount: money(status === 'NeedsReconciliation' ? '100' : '0'),
    status,
    isReconciliation: true,
    reconciledAmount: money(status === 'Executed' ? '100' : '0'),
    createdAt: '2026-12-16T10:00:00Z',
    updatedAt: '2026-12-16T10:00:00Z',
  });
  const item = () => ({
    fundId: 'f-e2e-deleted',
    fundName: 'E2E удалённый план',
    ...key,
    scheduleKind: 'ReservePlan',
    date: '2026-12-16',
    strategy: 'Manual',
    priority: 0,
    accountId,
    walletId: accountId,
    required: money('100'),
    executed: money('0'),
    covered: money('100'),
    shortfall: money('0'),
    coverage: 'Covered',
    occurrenceStatus: 'NeedsReconciliation',
    needsReconciliation: true,
  });

  await page.route('**/api/v1/reporting/fund-contributions**', (route) =>
    route.fulfill({
      json: {
        asOf: '2026-12-16',
        to: '2027-02-28',
        items: status === 'NeedsReconciliation' ? [item()] : [],
        coverage: { metric: 'FreeBalance', status: status === 'NeedsReconciliation' ? 'Partial' : 'Complete', reasons: status === 'NeedsReconciliation' ? ['Взнос требует сверки'] : [] },
      },
    }),
  );
  await page.route('**/api/v1/funds/contribution-executions**', (route) => route.fulfill({ json: [record()] }));
  await page.route(/\/api\/v1\/funds\/[^/]+\/contributions\/(reconcile|cancel-remainder|restore-remainder)$/, async (route) => {
    const action = new URL(route.request().url()).pathname.split('/').pop()!;
    requests.push({ action, body: route.request().postDataJSON() as Record<string, unknown> });
    status = action === 'cancel-remainder' ? 'RemainderCancelled' : action === 'restore-remainder' ? 'NeedsReconciliation' : 'Executed';
    await route.fulfill({ json: record() });
  });

  await page.goto('/funds?tab=contributions');
  const row = page.getByTestId('contribution-row').filter({ hasText: 'E2E удалённый план' });
  await expect(row).toContainText(walletName);
  await expect(row).toContainText('100');
  await expect(row).toContainText('требует сверки');
  const history = page.getByTestId('contribution-execution-row').filter({ hasText: '15.12.2026' });
  await expect(history.getByTestId('execution-account')).toContainText(walletName);
  await expect(history.getByTestId('execution-planned')).toContainText('100');

  await history.getByRole('button', { name: 'Отменить остаток' }).click();
  await expect(history).toContainText('остаток отменён');
  await expect(row).toHaveCount(0);
  await history.getByRole('button', { name: 'Вернуть остаток' }).click();
  await expect(history).toContainText('требует сверки');

  await row.getByRole('button', { name: 'Сверить' }).click();
  const dialog = page.getByRole('dialog', { name: 'Сверить взнос' });
  await expect(dialog.getByTestId('contribution-dialog-details')).toContainText(walletName);
  await dialog.locator('input[formcontrolname="total"]').fill('100');
  await dialog.getByRole('button', { name: 'Сверить', exact: true }).click();
  await expect(dialog).toBeHidden();

  expect(requests.map((r) => r.action)).toEqual(['cancel-remainder', 'restore-remainder', 'reconcile']);
  for (const request of requests) {
    expect(request.body).toMatchObject(key);
  }
  await expect(history).toContainText('исполнен');
  await expect(history).not.toContainText('требует сверки');
});
