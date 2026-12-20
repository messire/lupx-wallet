import type { Locator } from '@playwright/test';
import {
  test,
  expect,
  login,
  createWallet,
  ensureOperationType,
  isoDateDaysAgo,
  chooseOption,
  dateField,
  filterOperationsByWallet,
  chooseOperationType,
  ruDate,
  LAST_OPERATION_DATE_KEY,
} from './fixtures';

test.beforeEach(async ({ page }) => {
  await login(page);
});

test('creates an operation through the dialog and shows a success confirmation', async ({ page }) => {
  const walletName = `E2E операции ${Date.now()}`;
  await createWallet(page, { name: walletName });
  await ensureOperationType(page, 'E2E расход', 'Расход');

  await page.goto('/operations');
  await page.locator('.page-heading').getByRole('button', { name: 'Добавить операцию' }).click();

  const dialog = page.getByRole('dialog', { name: 'Новая операция' });
  await expect(dialog).toBeVisible();

  await chooseOption(dialog, 'walletId', walletName);
  await chooseOperationType(dialog, 'E2E расход');
  await dialog.locator('input[formcontrolname="amount"]').fill('12.50');
  await dialog.getByRole('button', { name: 'Создать', exact: true }).click();

  await expect(dialog).toBeHidden();
  await expect(page.getByText('Операция создана')).toBeVisible();
  await expect(page.locator('tbody tr', { hasText: walletName })).toBeVisible();
});

test('Escape closes the operation dialog without creating an operation', async ({ page }) => {
  await page.goto('/operations');
  await page.locator('.page-heading').getByRole('button', { name: 'Добавить операцию' }).click();

  const dialog = page.getByRole('dialog', { name: 'Новая операция' });
  await expect(dialog).toBeVisible();

  await page.keyboard.press('Escape');

  await expect(dialog).toBeHidden();
  await expect(page.locator('.page-heading').getByRole('button', { name: 'Добавить операцию' })).toBeFocused();
});

test('soft-deletes a past-dated operation: the row stays, struck through with a "Удалена" badge, and can be restored', async ({ page }) => {
  const walletName = `E2E удаление операции ${Date.now()}`;
  await createWallet(page, { name: walletName, accountingStartDate: isoDateDaysAgo(30) });
  await ensureOperationType(page, 'E2E расход', 'Расход');

  await page.goto('/operations');
  await page.locator('.page-heading').getByRole('button', { name: 'Добавить операцию' }).click();
  const createDialog = page.getByRole('dialog', { name: 'Новая операция' });
  await chooseOption(createDialog, 'walletId', walletName);
  await chooseOperationType(createDialog, 'E2E расход');
  await createDialog.locator('input[formcontrolname="amount"]').fill('5.00');
  // ADR-0002: a past date must not prevent deletion (the old "today only" rule is gone).
  await dateField(createDialog, 'operationDate').fill(isoDateDaysAgo(10));
  await createDialog.getByRole('button', { name: 'Создать', exact: true }).click();
  await expect(createDialog).toBeHidden();
  // A past-dated row may fall off the first page of a shared database's list — narrow it to this wallet.
  await filterOperationsByWallet(page, walletName);

  const row = page.locator('tbody tr', { hasText: walletName });
  await expect(row).toBeVisible();
  await expect(row).not.toHaveClass(/is-deleted/);

  // Delete through "···" -> confirmation (does not promise irreversibility).
  await row.getByRole('button', { name: 'Действия с операцией' }).click();
  const rowActionsDialog = page.getByRole('dialog', { name: 'Действия с операцией' });
  await expect(rowActionsDialog).toBeVisible();
  await expect(rowActionsDialog.getByRole('button', { name: 'Восстановить', exact: true })).toHaveCount(0);
  await rowActionsDialog.getByRole('button', { name: 'Удалить', exact: true }).click();

  const confirmDialog = page.getByRole('dialog', { name: 'Удалить операцию' });
  await expect(confirmDialog).toBeVisible();
  await expect(confirmDialog).toContainText('Операцию можно восстановить');
  await expect(confirmDialog).not.toContainText('без возможности восстановления');
  await expect(confirmDialog).not.toContainText('уже учтена в истории баланса');
  await confirmDialog.getByRole('button', { name: 'Удалить', exact: true }).click();

  // The deleted row stays in the list: grey, struck through in red, with a text badge.
  await expect(confirmDialog).toBeHidden();
  await expect(page.getByText('Операция удалена')).toBeVisible();
  await expect(row).toHaveCount(1);
  await expect(row).toHaveClass(/is-deleted/);
  await expect(row.locator('app-badge', { hasText: 'Удалена' })).toBeVisible();
  await expect(row.locator('td').first()).toHaveCSS('text-decoration-line', 'line-through');
  await expect(row.locator('td.actions')).not.toHaveCSS('text-decoration-line', 'line-through');

  // In the "···" menu of a deleted operation only "Восстановить" is offered.
  await row.getByRole('button', { name: 'Действия с операцией' }).click();
  await expect(rowActionsDialog).toBeVisible();
  await expect(rowActionsDialog.getByRole('button', { name: 'Изменить', exact: true })).toHaveCount(0);
  await expect(rowActionsDialog.getByRole('button', { name: 'Удалить', exact: true })).toHaveCount(0);
  await rowActionsDialog.getByRole('button', { name: 'Восстановить', exact: true }).click();

  // Restoring needs no confirmation: the badge disappears and a toast is shown.
  await expect(page.getByText('Операция восстановлена')).toBeVisible();
  await expect(row).toHaveCount(1);
  await expect(row).not.toHaveClass(/is-deleted/);
  await expect(row.locator('app-badge', { hasText: 'Удалена' })).toHaveCount(0);
});

test('an amount typed as an expression is saved as its result; a comma is the decimal separator', async ({ page }) => {
  const walletName = `E2E выражение ${Date.now()}`;
  await createWallet(page, { name: walletName });
  await ensureOperationType(page, 'E2E расход', 'Расход');

  await page.goto('/operations');
  const sent: string[] = [];
  page.on('request', (request) => {
    if (request.method() === 'POST' && /\/operations$/.test(new URL(request.url()).pathname)) {
      sent.push((request.postDataJSON() as { amount: string }).amount);
    }
  });

  for (const [typed, shown] of [
    ['(100-55)/9', '5'],
    ['110 + 34', '144'],
    ['12,5', '12,5'],
  ]) {
    await page.locator('.page-heading').getByRole('button', { name: 'Добавить операцию' }).click();
    const dialog = page.getByRole('dialog', { name: 'Новая операция' });
    await expect(dialog).toBeVisible();
    await chooseOption(dialog, 'walletId', walletName);
    await chooseOperationType(dialog, 'E2E расход');
    const amount = dialog.locator('input[formcontrolname="amount"]');
    await amount.fill(typed);
    // Leaving the field shows the result of an expression; a plain number stays as typed.
    await amount.blur();
    await expect(amount).toHaveValue(shown);
    await dialog.getByRole('button', { name: 'Создать', exact: true }).click();
    await expect(dialog).toBeHidden();
    await expect(page.getByText('Операция создана').first()).toBeVisible();
  }

  expect(sent).toEqual(['5', '144', '12.5']);
});

test('a malformed expression or a division by zero is not saved', async ({ page }) => {
  await page.goto('/operations');
  await page.locator('.page-heading').getByRole('button', { name: 'Добавить операцию' }).click();
  const dialog = page.getByRole('dialog', { name: 'Новая операция' });
  const amount = dialog.locator('input[formcontrolname="amount"]');

  for (const typed of ['110 +', '5/0']) {
    await amount.fill(typed);
    await amount.blur();
    await expect(amount).toHaveValue(typed);
    await expect(dialog.getByText('Сумма — число или выражение, например 1234.56 или 100+50')).toBeVisible();
  }
});

test('a new operation opens with the date of the one created within the last hour', async ({ page }) => {
  const walletName = `E2E дата операции ${Date.now()}`;
  await createWallet(page, { name: walletName, accountingStartDate: isoDateDaysAgo(30) });
  await ensureOperationType(page, 'E2E расход', 'Расход');
  await page.goto('/operations');
  await page.evaluate((key) => localStorage.removeItem(key), LAST_OPERATION_DATE_KEY);
  const pastDay = isoDateDaysAgo(5);

  // The first expense of a past day: its date is picked once.
  const open = async () => {
    await page.locator('.page-heading').getByRole('button', { name: 'Добавить операцию' }).click();
    const dialog = page.getByRole('dialog', { name: 'Новая операция' });
    await expect(dialog).toBeVisible();
    return dialog;
  };
  const create = async (dialog: Locator, amount: string) => {
    await chooseOption(dialog, 'walletId', walletName);
    await chooseOperationType(dialog, 'E2E расход');
    await dialog.locator('input[formcontrolname="amount"]').fill(amount);
    await dialog.getByRole('button', { name: 'Создать', exact: true }).click();
    await expect(dialog).toBeHidden();
  };

  let dialog = await open();
  await dateField(dialog, 'operationDate').fill(pastDay);
  await create(dialog, '10');

  // The next one opens with the same day, without picking it again; and so does the one after it (and after a reload).
  dialog = await open();
  await expect(dateField(dialog, 'operationDate')).toHaveValue(ruDate(pastDay));
  await create(dialog, '20');
  await page.reload();
  dialog = await open();
  await expect(dateField(dialog, 'operationDate')).toHaveValue(ruDate(pastDay));
  await page.keyboard.press('Escape');
  await expect(dialog).toBeHidden();

  // An hour later the form opens with today again: the remembered moments are moved back by an hour.
  await page.evaluate((key) => {
    const hour = 60 * 60 * 1000;
    const stored = JSON.parse(localStorage.getItem(key) ?? '{}') as { operationDate: string; savedAt: number; expense?: { savedAt: number } };
    const expense = stored.expense ? { expense: { ...stored.expense, savedAt: stored.expense.savedAt - hour } } : {};
    localStorage.setItem(key, JSON.stringify({ ...stored, ...expense, savedAt: stored.savedAt - hour }));
  }, LAST_OPERATION_DATE_KEY);
  dialog = await open();
  await expect(dateField(dialog, 'operationDate')).toHaveValue(ruDate(isoDateDaysAgo(0)));
});
