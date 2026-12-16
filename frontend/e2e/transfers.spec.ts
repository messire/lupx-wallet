import { Locator, Page, Request } from '@playwright/test';
import {
  test,
  expect,
  login,
  createWallet,
  isoDateDaysAgo,
  chooseOption,
  dateField,
  apiRequest,
  clickWalletMenuTrigger,
  filterOperationsByWallet,
} from './fixtures';

/**
 * Creates two wallets that end up sharing the same currency — `createWallet`
 * (fixtures.ts) picks EUR by code from the available currencies by default
 * (the server activates it with the first wallet), so two calls in a row yield
 * two same-currency wallets without duplicating the currency selection here.
 */
async function createTwoSameCurrencyWallets(
  page: Page,
  prefix: string,
  accountingStartDate?: string,
): Promise<{ source: string; target: string }> {
  const source = `${prefix} источник ${Date.now()}`;
  const target = `${prefix} получатель ${Date.now()}`;
  await createWallet(page, { name: source, initialBalance: '500', accountingStartDate });
  await createWallet(page, { name: target, initialBalance: '0', accountingStartDate });
  return { source, target };
}

test.beforeEach(async ({ page }) => {
  await login(page);
});

test('creates a transfer between two same-currency wallets through the dialog', async ({ page }) => {
  const { source, target } = await createTwoSameCurrencyWallets(page, 'E2E перевод');

  await page.goto('/transfers');
  await page.locator('.page-heading').getByRole('button', { name: 'Добавить перевод' }).click();

  const dialog = page.getByRole('dialog', { name: 'Новый перевод' });
  await expect(dialog).toBeVisible();

  await chooseOption(dialog, 'sourceWalletId', source);
  await chooseOption(dialog, 'targetWalletId', target);
  await dialog.locator('input[formcontrolname="amount"]').fill('50.00');
  await dialog.getByRole('button', { name: 'Создать', exact: true }).click();

  await expect(dialog).toBeHidden();
  await expect(page.getByText('Перевод создан')).toBeVisible();

  const row = page.locator('tbody tr', { hasText: source }).filter({ hasText: target });
  await expect(row).toBeVisible();
  await expect(row).toContainText('50');
});

test('Escape on a modified transfer form asks for confirmation, and "Продолжить заполнение" keeps the entered input', async ({ page }) => {
  await page.goto('/transfers');
  await page.locator('.page-heading').getByRole('button', { name: 'Добавить перевод' }).click();

  const dialog = page.getByRole('dialog', { name: 'Новый перевод' });
  await expect(dialog).toBeVisible();

  await dialog.locator('input[formcontrolname="amount"]').fill('42.50');

  await page.keyboard.press('Escape');

  const confirmDialog = page.getByRole('dialog', { name: 'Отменить изменения?' });
  await expect(confirmDialog).toBeVisible();

  await confirmDialog.getByRole('button', { name: 'Продолжить заполнение' }).click();

  await expect(confirmDialog).toBeHidden();
  await expect(dialog).toBeVisible();
  await expect(dialog.locator('input[formcontrolname="amount"]')).toHaveValue('42.50');
});

test('soft-deletes a past-dated transfer: the row stays, struck through with a "Удалён" badge, and can be restored', async ({ page }) => {
  const { source, target } = await createTwoSameCurrencyWallets(page, 'E2E удаление перевода', isoDateDaysAgo(30));

  await page.goto('/transfers');
  await page.locator('.page-heading').getByRole('button', { name: 'Добавить перевод' }).click();
  const createDialog = page.getByRole('dialog', { name: 'Новый перевод' });
  await chooseOption(createDialog, 'sourceWalletId', source);
  await chooseOption(createDialog, 'targetWalletId', target);
  await createDialog.locator('input[formcontrolname="amount"]').fill('15.00');
  // ADR-0002: a past date must not prevent deletion (the old "today only" rule is gone).
  await dateField(createDialog, 'transferDate').fill(isoDateDaysAgo(10));
  await createDialog.getByRole('button', { name: 'Создать', exact: true }).click();
  await expect(createDialog).toBeHidden();

  const row = page.locator('tbody tr', { hasText: source }).filter({ hasText: target });
  await expect(row).toBeVisible();
  await expect(row).not.toHaveClass(/is-deleted/);

  await row.getByRole('button', { name: 'Действия с переводом' }).click();
  const rowActionsDialog = page.getByRole('dialog', { name: 'Действия с переводом' });
  await expect(rowActionsDialog).toBeVisible();
  await expect(rowActionsDialog.getByRole('button', { name: 'Восстановить перевод', exact: true })).toHaveCount(0);
  await rowActionsDialog.getByRole('button', { name: 'Удалить перевод', exact: true }).click();

  const confirmDialog = page.getByRole('dialog', { name: 'Удалить перевод?' });
  await expect(confirmDialog).toBeVisible();
  await expect(confirmDialog).toContainText(source);
  await expect(confirmDialog).toContainText(target);
  await expect(confirmDialog).toContainText('её можно восстановить');
  await expect(confirmDialog).not.toContainText('без возможности восстановления');
  await confirmDialog.getByRole('button', { name: 'Удалить', exact: true }).click();

  // The deleted row stays in the list: grey, struck through in red, with a text badge.
  await expect(confirmDialog).toBeHidden();
  await expect(page.getByText('Перевод удалён', { exact: true })).toBeVisible();
  await expect(row).toHaveCount(1);
  await expect(row).toHaveClass(/is-deleted/);
  await expect(row.locator('app-badge', { hasText: 'Удалён' })).toBeVisible();
  await expect(row.locator('td').first()).toHaveCSS('text-decoration-line', 'line-through');

  // In the "···" menu of a deleted transfer only "Восстановить перевод" is offered.
  await row.getByRole('button', { name: 'Действия с переводом' }).click();
  await expect(rowActionsDialog).toBeVisible();
  await expect(rowActionsDialog.getByRole('button', { name: 'Удалить перевод', exact: true })).toHaveCount(0);
  await rowActionsDialog.getByRole('button', { name: 'Восстановить перевод', exact: true }).click();

  // Restoring needs no confirmation: the badge disappears and a toast is shown.
  await expect(page.getByText('Перевод восстановлен')).toBeVisible();
  await expect(row).toHaveCount(1);
  await expect(row).not.toHaveClass(/is-deleted/);
  await expect(row.locator('app-badge', { hasText: 'Удалён' })).toHaveCount(0);
});

test('shows a transfer in «Операции» as one row «A → B» with the amount (issue #46, ADR-0014 §3)', async ({ page }) => {
  const { source, target } = await createTwoSameCurrencyWallets(page, 'E2E перевод одной строкой');

  await page.goto('/transfers');
  await page.locator('.page-heading').getByRole('button', { name: 'Добавить перевод' }).click();
  const dialog = page.getByRole('dialog', { name: 'Новый перевод' });
  await chooseOption(dialog, 'sourceWalletId', source);
  await chooseOption(dialog, 'targetWalletId', target);
  await dialog.locator('input[formcontrolname="amount"]').fill('25.00');
  await dialog.getByRole('button', { name: 'Создать', exact: true }).click();
  await expect(dialog).toBeHidden();

  await page.goto('/operations');
  const rows = page.locator('tbody tr.transfer-row', { hasText: source }).filter({ hasText: target });
  await expect(rows).toHaveCount(1);
  await expect(rows.locator('td.wallet-col')).toContainText(`${source} (EUR) → ${target} (EUR)`);
  await expect(rows.locator('td.type-col')).toContainText('Перевод');
  await expect(rows.locator('td.amount-col')).toContainText('25');
  await expect(rows.getByRole('link', { name: 'Открыть перевод' })).toBeVisible();
});

// ---- Issue #120: an optional transfer fee (ADR-0012 §3) ----

interface WalletBalanceDto {
  accounts: { currentBalance: { amount: string } }[];
}

async function balanceOf(page: Page, walletId: string): Promise<number> {
  const { status, body } = await apiRequest<WalletBalanceDto>(page, 'GET', `/wallets/${walletId}`);
  expect(status).toBe(200);
  return Number(body!.accounts[0].currentBalance.amount);
}

function isCreateTransfer(request: Request): boolean {
  return request.method() === 'POST' && new URL(request.url()).pathname === '/api/v1/transfers';
}

function feeSummary(dialog: Locator): Locator {
  return dialog.locator('.transfer-fee-summary');
}

test('a same-currency transfer with a fixed fee: −102 / +100, the fee in the list, the details, «Операции» and the target wallet; delete and restore (issue #120)', async ({ page }) => {
  const stamp = Date.now();
  const source = `E2E комиссия источник ${stamp}`;
  const target = `E2E комиссия получатель ${stamp}`;
  const startDate = isoDateDaysAgo(10);
  const sourceId = await createWallet(page, { name: source, initialBalance: '500', accountingStartDate: startDate });
  const targetId = await createWallet(page, { name: target, initialBalance: '0', accountingStartDate: startDate });

  await page.goto('/transfers');
  await page.locator('.page-heading').getByRole('button', { name: 'Добавить перевод' }).click();
  const dialog = page.getByRole('dialog', { name: 'Новый перевод' });
  await chooseOption(dialog, 'sourceWalletId', source);
  await chooseOption(dialog, 'targetWalletId', target);
  await dialog.locator('input[formcontrolname="amount"]').fill('100');

  // Off by default: no fee field and no summary — the form is the same as without the feature.
  const feeToggle = dialog.getByRole('checkbox', { name: 'Комиссия' });
  await expect(feeToggle).not.toBeChecked();
  await expect(dialog.locator('input[formcontrolname="feeValue"]')).toHaveCount(0);
  await expect(feeSummary(dialog)).toHaveCount(0);

  await feeToggle.check();
  await dialog.locator('input[formcontrolname="feeValue"]').fill('2');
  await expect(feeSummary(dialog)).toContainText(/Сумма перевода\s*100(\.00)? EUR/);
  await expect(feeSummary(dialog)).toContainText(/Комиссия\s*2(\.00)? EUR/);
  await expect(feeSummary(dialog)).toContainText(/Спишется\s*102(\.00)? EUR/);
  await expect(feeSummary(dialog)).toContainText(/Зачислится\s*100(\.00)? EUR/);
  // One currency: no exchange rate lines.
  await expect(feeSummary(dialog)).not.toContainText('Курс конвертации');

  const [request, response] = await Promise.all([
    page.waitForRequest(isCreateTransfer),
    page.waitForResponse((res) => isCreateTransfer(res.request())),
    dialog.getByRole('button', { name: 'Создать', exact: true }).click(),
  ]);
  expect(request.postDataJSON().fee).toEqual({ mode: 'Fixed', value: '2' });
  expect(response.status()).toBe(201);
  const created = await response.json();
  expect(Number(created.amount.amount)).toBe(102);
  expect(Number(created.transferAmount.amount)).toBe(100);
  expect(Number(created.targetAmount.amount)).toBe(100);
  expect(Number(created.fee.amount.amount)).toBe(2);
  await expect(dialog).toBeHidden();

  expect(await balanceOf(page, sourceId)).toBe(398);
  expect(await balanceOf(page, targetId)).toBe(100);

  // The list: one row with the fee note; the details show all amounts.
  const row = page.locator('tbody tr', { hasText: source }).filter({ hasText: target });
  await expect(row).toHaveCount(1);
  await expect(row).toContainText(/Комиссия 2(\.00)? EUR/);
  await row.getByRole('button', { name: 'Действия с переводом' }).click();
  const actions = page.getByRole('dialog', { name: 'Действия с переводом' });
  await expect(actions).toContainText(/Сумма перевода\s*100(\.00)? EUR/);
  await expect(actions).toContainText('Комиссия');
  await expect(actions).toContainText(/Списано\s*102(\.00)? EUR/);
  await expect(actions).toContainText(/Зачислено\s*100(\.00)? EUR/);

  // Delete: both balances are back; restore: −102 / +100 once again.
  await actions.getByRole('button', { name: 'Удалить перевод', exact: true }).click();
  await page.getByRole('dialog', { name: 'Удалить перевод?' }).getByRole('button', { name: 'Удалить', exact: true }).click();
  await expect(page.getByText('Перевод удалён', { exact: true })).toBeVisible();
  expect(await balanceOf(page, sourceId)).toBe(500);
  expect(await balanceOf(page, targetId)).toBe(0);
  await row.getByRole('button', { name: 'Действия с переводом' }).click();
  await actions.getByRole('button', { name: 'Восстановить перевод', exact: true }).click();
  await expect(page.getByText('Перевод восстановлен')).toBeVisible();
  expect(await balanceOf(page, sourceId)).toBe(398);
  expect(await balanceOf(page, targetId)).toBe(100);

  // «Операции» filtered by the target wallet: the same single transfer row with the fee note, no second row.
  await filterOperationsByWallet(page, target);
  const operationRows = page.locator('tbody tr.transfer-row', { hasText: source }).filter({ hasText: target });
  await expect(operationRows).toHaveCount(1);
  await expect(operationRows).toContainText(/Комиссия 2(\.00)? EUR/);
});

test('the fee from the wallet card menu: a percent preview with exact values, mode change clears the value, turning the fee off sends no fee (issue #120)', async ({ page }) => {
  const stamp = Date.now();
  const source = `E2E процент источник ${stamp}`;
  const target = `E2E процент получатель ${stamp}`;
  await createWallet(page, { name: source, initialBalance: '500' });
  const targetId = await createWallet(page, { name: target, initialBalance: '0' });

  // Entry point: «Перевод» in the wallet card menu opens the same shared form, with the fee toggle.
  await page.goto('/wallets');
  await clickWalletMenuTrigger(page.locator('.wallet-card', { hasText: source }).getByRole('button', { name: `Действия: ${source}` }));
  await page.locator('.wallet-card__menu-popover').getByRole('link', { name: 'Перевод' }).click();
  const dialog = page.getByRole('dialog', { name: 'Новый перевод' });
  await expect(dialog).toBeVisible();
  await chooseOption(dialog, 'targetWalletId', target);
  await dialog.locator('input[formcontrolname="amount"]').fill('99.99');

  await dialog.getByRole('checkbox', { name: 'Комиссия' }).check();
  await dialog.getByRole('button', { name: '% от суммы перевода' }).click();
  const feeValue = dialog.locator('input[formcontrolname="feeValue"]');
  await feeValue.fill('2.5');
  // 99.99 × 2.5 % = 2.49975, debit 102.48975 — rounded on screen, the exact value next to it; nothing is rounded for the request.
  await expect(feeSummary(dialog)).toContainText('точно 2.49975');
  await expect(feeSummary(dialog)).toContainText('точно 102.48975');

  // «Сумма / %» change clears the value (2.5 % is not 2.5 EUR).
  await dialog.getByRole('button', { name: 'Сумма в EUR' }).click();
  await expect(feeValue).toHaveValue('');
  await feeValue.fill('1');

  // Turning the fee off hides it and drops it from the request: the transfer is the old one, −99.99 / +99.99.
  await dialog.getByRole('checkbox', { name: 'Комиссия' }).uncheck();
  await expect(feeSummary(dialog)).toHaveCount(0);
  const [request, response] = await Promise.all([
    page.waitForRequest(isCreateTransfer),
    page.waitForResponse((res) => isCreateTransfer(res.request())),
    dialog.getByRole('button', { name: 'Создать', exact: true }).click(),
  ]);
  expect(request.postDataJSON()).not.toHaveProperty('fee');
  expect(response.status()).toBe(201);
  const created = await response.json();
  expect(created.fee).toBeNull();
  expect(Number(created.targetAmount.amount)).toBe(99.99);
  expect(await balanceOf(page, targetId)).toBe(99.99);
});
