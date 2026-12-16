import { mkdirSync, readFileSync } from 'node:fs';
import path from 'node:path';
import type { Locator, Page } from '@playwright/test';
import {
  test,
  expect,
  login,
  createWallet,
  ensureOperationType,
  isoDateDaysAgo,
  chooseOption,
  chooseOperationType,
  dateField,
  selectOperationKind,
  apiRequest,
  LAST_OPERATION_DATE_KEY,
} from './fixtures';

/**
 * Issue #130 — the optional description of an expense/income on the real API + DB: create with and without it (UI),
 * reload, the second line under the category, editing and clearing, the 255/256 limit in the form, autosuggest within
 * the category («Gu» → «Guinness Draught» in «Пиво», not in another category), search `guinness` beyond the first page
 * together with the wallet filter, two beers in one category with an unchanged total, and every theme at 1440 and 390 px
 * (screenshots into E2E_SCREENSHOT_DIR when set). One login for the whole scenario (5 logins/minute).
 */

const catalog = JSON.parse(readFileSync(path.join(__dirname, '../src/app/themes/themes.json'), 'utf8')) as {
  storageKey: string;
  themes: { id: string }[];
};

interface OperationDto {
  id: string;
  operationTypeId: string | null;
  amount: { amount: string };
  description?: string | null;
  isDeleted: boolean;
}

test.describe.configure({ mode: 'serial' });

const BEER = 'E2E Пиво';
const KITCHEN = 'E2E Кухонная утварь';
const SIDE_JOB = 'E2E Подработка';

async function openCreateDialog(page: Page): Promise<Locator> {
  await page.evaluate((key) => localStorage.removeItem(key), LAST_OPERATION_DATE_KEY);
  await page.locator('.page-heading').getByRole('button', { name: 'Добавить операцию' }).click();
  const dialog = page.getByRole('dialog', { name: 'Новая операция' });
  await expect(dialog).toBeVisible();
  return dialog;
}

function descriptionField(dialog: Locator): Locator {
  return dialog.locator('app-suggest-input input');
}

/** Leaves the description field: the suggestion list closes (Escape would close the dialog when no list is open). */
async function closeSuggestions(dialog: Locator): Promise<void> {
  await descriptionField(dialog).evaluate((input) => (input as HTMLInputElement).blur());
}

async function createThroughForm(
  page: Page,
  options: { walletName: string; kind: 'Расход' | 'Доход'; typeName: string; amount: string; description?: string; date?: string },
): Promise<string> {
  const dialog = await openCreateDialog(page);
  await selectOperationKind(dialog, options.kind);
  await chooseOption(dialog, 'walletId', options.walletName);
  await chooseOperationType(dialog, options.typeName);
  if (options.description !== undefined) {
    await descriptionField(dialog).fill(options.description);
    await closeSuggestions(dialog);
  }
  await dialog.locator('input[formcontrolname="amount"]').fill(options.amount);
  if (options.date) {
    await dateField(dialog, 'operationDate').fill(options.date);
  }
  const [response] = await Promise.all([
    page.waitForResponse((res) => res.request().method() === 'POST' && new URL(res.url()).pathname === '/api/v1/operations'),
    dialog.getByRole('button', { name: 'Создать', exact: true }).click(),
  ]);
  expect(response.status()).toBe(201);
  await expect(dialog).toBeHidden();
  return ((await response.json()) as OperationDto).id;
}

async function openEdit(page: Page, row: Locator): Promise<Locator> {
  await row.getByRole('button', { name: 'Действия с операцией' }).click();
  const actions = page.getByRole('dialog', { name: 'Действия с операцией' });
  await actions.getByRole('button', { name: 'Изменить', exact: true }).click();
  const dialog = page.getByRole('dialog', { name: 'Изменить операцию' });
  await expect(dialog).toBeVisible();
  return dialog;
}

async function saveEdit(page: Page, dialog: Locator): Promise<OperationDto> {
  const [response] = await Promise.all([
    page.waitForResponse((res) => res.request().method() === 'PATCH' && new URL(res.url()).pathname.startsWith('/api/v1/operations/')),
    dialog.getByRole('button', { name: 'Сохранить', exact: true }).click(),
  ]);
  expect(response.status()).toBe(200);
  await expect(dialog).toBeHidden();
  return (await response.json()) as OperationDto;
}

test('описание расхода и дохода: создание, история, правка, очистка, подсказки, поиск и темы', async ({ page }) => {
  test.setTimeout(300_000);
  await login(page);
  const stamp = Date.now();
  const walletName = `E2E описание ${stamp}`;
  await page.goto('/wallets');
  const walletId = await createWallet(page, { name: walletName, initialBalance: '1000', accountingStartDate: isoDateDaysAgo(40) });
  const beerId = await ensureOperationType(page, BEER, 'Расход');
  await ensureOperationType(page, KITCHEN, 'Расход');
  await ensureOperationType(page, SIDE_JOB, 'Доход');
  const eur = ((await apiRequest<{ accounts: { currencyId: string }[] }>(page, 'GET', `/wallets/${walletId}`)).body!.accounts[0]).currencyId;

  await page.goto(`/operations?walletId=${walletId}`);

  // ---- Create with and without a description (expense and income), through the form ----
  const guinnessId = await createThroughForm(page, {
    walletName, kind: 'Расход', typeName: BEER, amount: '4.50', description: '  Guinness Draught ', date: isoDateDaysAgo(20),
  });
  const plainBeerId = await createThroughForm(page, { walletName, kind: 'Расход', typeName: BEER, amount: '3.00', date: isoDateDaysAgo(19) });
  const incomeId = await createThroughForm(page, { walletName, kind: 'Доход', typeName: SIDE_JOB, amount: '100', description: 'Аванс за перевод' });
  const plainIncomeId = await createThroughForm(page, { walletName, kind: 'Доход', typeName: SIDE_JOB, amount: '50' });

  const read = async (id: string) => (await apiRequest<OperationDto>(page, 'GET', `/operations/${id}`)).body!;
  expect((await read(guinnessId)).description).toBe('Guinness Draught');
  expect((await read(plainBeerId)).description).toBeNull();
  expect((await read(incomeId)).description).toBe('Аванс за перевод');
  expect((await read(plainIncomeId)).description).toBeNull();

  // ---- After a reload: the second line under the category, none for an operation without a description ----
  await page.reload();
  const incomeRow = page.locator('tbody tr', { hasText: 'Аванс за перевод' });
  await expect(incomeRow.locator('td.type-col')).toContainText(SIDE_JOB);
  await expect(incomeRow.locator('td.type-col .row-description')).toHaveText('Аванс за перевод');
  const rows = page.locator('tbody tr');
  await expect(rows).toHaveCount(4);
  await expect(page.locator('tbody tr .row-description')).toHaveCount(2);

  // ---- 255 / 256 characters in the form (no silent cut) ----
  {
    const dialog = await openCreateDialog(page);
    await chooseOperationType(dialog, BEER);
    const field = descriptionField(dialog);
    await field.fill('a'.repeat(256));
    await expect(dialog.getByText('Не длиннее 255 символов — сейчас 256')).toBeVisible();
    await expect(field).toHaveValue('a'.repeat(256));
    await expect(dialog.getByRole('button', { name: 'Создать', exact: true })).toBeDisabled();
    await field.fill('🍺'.repeat(255));
    await expect(dialog.getByText(/Не длиннее 255 символов/)).toHaveCount(0);
    await closeSuggestions(dialog);
    await dialog.getByRole('button', { name: 'Отмена', exact: true }).click();
    await expect(dialog).toBeHidden();
  }

  // ---- Autosuggest within the category: «Gu» → «Guinness Draught» in «Пиво», not in «Кухонная утварь» ----
  const budweiserId = await (async () => {
    const dialog = await openCreateDialog(page);
    await chooseOption(dialog, 'walletId', walletName);
    await chooseOperationType(dialog, BEER);
    const field = descriptionField(dialog);
    await field.click();
    await field.pressSequentially('Gu');
    const option = page.getByRole('option', { name: 'Guinness Draught' });
    await expect(option).toBeVisible();

    await chooseOperationType(dialog, KITCHEN);
    await field.click();
    await expect(field).toHaveValue('Gu');
    await expect(page.getByRole('listbox', { name: 'Ранее использованные описания' })).toHaveCount(0);
    await expect(page.getByRole('option', { name: 'Guinness Draught' })).toHaveCount(0);

    await chooseOperationType(dialog, BEER);
    await field.click();
    await expect(page.getByRole('option', { name: 'Guinness Draught' })).toBeVisible();
    // Free input without picking the suggestion.
    await field.fill('Budweiser');
    await closeSuggestions(dialog);
    await dialog.locator('input[formcontrolname="amount"]').fill('3.20');
    const [response] = await Promise.all([
      page.waitForResponse((res) => res.request().method() === 'POST' && new URL(res.url()).pathname === '/api/v1/operations'),
      dialog.getByRole('button', { name: 'Создать', exact: true }).click(),
    ]);
    expect(response.status()).toBe(201);
    await expect(dialog).toBeHidden();
    return ((await response.json()) as OperationDto).id;
  })();
  expect((await read(budweiserId)).description).toBe('Budweiser');

  // Picking a suggestion with the keyboard fills the field.
  {
    const dialog = await openCreateDialog(page);
    await chooseOperationType(dialog, BEER);
    const field = descriptionField(dialog);
    await field.click();
    await field.pressSequentially('gu');
    await expect(page.getByRole('option', { name: 'Guinness Draught' })).toBeVisible();
    await page.keyboard.press('ArrowDown');
    await page.keyboard.press('Enter');
    await expect(field).toHaveValue('Guinness Draught');
    await expect(dialog).toBeVisible();
    await dialog.getByRole('button', { name: 'Отмена', exact: true }).click();
  }

  // ---- Two beers stay in one category, the total of the category is the sum of the amounts ----
  const beers = (await apiRequest<{ data: OperationDto[] }>(page, 'GET', `/operations?walletId=${walletId}&operationTypeId=${beerId}&limit=100`)).body!.data;
  expect(beers.map((operation) => operation.description).sort()).toEqual(['Budweiser', 'Guinness Draught', null].sort());
  expect(beers.every((operation) => operation.operationTypeId === beerId)).toBe(true);
  expect(beers.reduce((sum, operation) => sum + Number(operation.amount.amount), 0)).toBeCloseTo(10.7, 10);
  const balance = (await apiRequest<{ currentBalance: { amount: string } }>(page, 'GET', `/wallets/${walletId}`)).body!.currentBalance.amount;
  expect(Number(balance)).toBeCloseTo(1000 - 10.7 + 150, 10);

  // ---- Search `guinness` beyond the current page, together with the wallet filter ----
  for (let i = 0; i < 22; i++) {
    const created = await apiRequest(page, 'POST', '/operations', {
      walletId, operationTypeId: beerId, currencyId: eur, amount: '1', operationDate: isoDateDaysAgo(1),
    });
    expect(created.status).toBe(201);
  }
  await page.goto(`/operations?walletId=${walletId}`);
  await expect(page.locator('tbody tr').first()).toBeVisible();
  await expect(page.getByRole('button', { name: 'Загрузить ещё' })).toBeVisible();
  await expect(page.locator('tbody tr', { hasText: 'Guinness Draught' })).toHaveCount(0); // beyond the first page

  const filters = page.locator('.filters');
  await filters.getByLabel('Описание').fill('guinness');
  await filters.getByRole('button', { name: 'Применить' }).click();
  await expect(page).toHaveURL(/search=guinness/);
  await expect(page.locator('tbody tr')).toHaveCount(1);
  const guinnessRow = page.locator('tbody tr', { hasText: 'Guinness Draught' });
  await expect(guinnessRow.locator('td.type-col')).toContainText(BEER);
  await expect(guinnessRow.locator('.row-description')).toHaveText('Guinness Draught');
  await page.reload();
  await expect(page.locator('tbody tr')).toHaveCount(1);
  await expect(page.locator('.filters').getByLabel('Описание')).toHaveValue('guinness');

  // ---- Wallet detail: the description under the title ----
  await page.goto(`/wallets?wallet=${walletId}`);
  await expect(page.locator('.tx__description', { hasText: 'Budweiser' })).toBeVisible();
  await expect(page.locator('.tx', { hasText: 'Budweiser' }).locator('.tx__title')).toHaveText(BEER);

  // ---- Every theme at 1440 and 390: the second line, no horizontal overflow, screenshots ----
  const screenshotDir = process.env['E2E_SCREENSHOT_DIR'];
  if (screenshotDir) {
    mkdirSync(screenshotDir, { recursive: true });
  }
  const visualQuery = `walletId=${walletId}&dateTo=${isoDateDaysAgo(2)}`;
  const visualRows = (await apiRequest<{ data: OperationDto[] }>(page, 'GET', `/operations?${visualQuery}&limit=100`)).body!.data;
  const visualDescribed = visualRows.filter((operation) => operation.description).length;
  expect(visualRows.some((operation) => operation.description === 'Guinness Draught')).toBe(true);
  expect(visualRows.length).toBeGreaterThan(visualDescribed); // at least one row without a description
  await page.addInitScript(() => localStorage.setItem('lw.theme.preview', '1'));
  try {
    for (const theme of catalog.themes) {
      for (const width of [1440, 390]) {
        await page.setViewportSize({ width, height: width === 390 ? 844 : 900 });
        await page.evaluate(({ key, id }) => localStorage.setItem(key, id), { key: catalog.storageKey, id: theme.id });
        await page.goto(`/operations?${visualQuery}`);
        await expect(page.locator('html')).toHaveAttribute('data-theme-ready', theme.id);
        const described = page.locator('.row-description');
        await expect(described.filter({ hasText: 'Guinness Draught' })).toBeVisible();
        // One line per described row, none (not an empty one) for the others.
        await expect(page.locator('tbody tr')).toHaveCount(visualRows.length);
        await expect(described).toHaveCount(visualDescribed);
        const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
        expect(overflow, `horizontal overflow of «Операции» in theme ${theme.id} at ${width}`).toBeLessThanOrEqual(0);
        if (screenshotDir) {
          await page.waitForTimeout(800); // entrance animations of some themes (cyberpunk) end before the picture
          await page.screenshot({ path: path.join(screenshotDir, `journal-${theme.id}-${width}.png`), fullPage: false });
        }
      }
    }
    if (screenshotDir) {
      await page.setViewportSize({ width: 390, height: 844 });
      await page.evaluate(({ key }) => localStorage.removeItem(key), { key: catalog.storageKey });
      await page.goto(`/operations?walletId=${walletId}`);
      const dialog = await openCreateDialog(page);
      await chooseOperationType(dialog, BEER);
      await descriptionField(dialog).click();
      await descriptionField(dialog).pressSequentially('Gu');
      await expect(page.getByRole('option', { name: 'Guinness Draught' })).toBeVisible();
      await page.screenshot({ path: path.join(screenshotDir, 'form-suggest-390.png') });
      await closeSuggestions(dialog);
      await dialog.getByRole('button', { name: 'Отмена', exact: true }).click();
    }
  } finally {
    await page.evaluate((key) => localStorage.removeItem(key), catalog.storageKey).catch(() => undefined);
    await page.setViewportSize({ width: 1280, height: 720 });
  }

  // ---- Edit (prefilled), then clear; both survive a reload ----
  await page.goto(`/operations?walletId=${walletId}&search=guinness`);
  {
    const dialog = await openEdit(page, page.locator('tbody tr', { hasText: 'Guinness Draught' }));
    const field = descriptionField(dialog);
    await expect(field).toHaveValue('Guinness Draught');
    await field.fill('Guinness Draught 0,5');
    await closeSuggestions(dialog);
    expect((await saveEdit(page, dialog)).description).toBe('Guinness Draught 0,5');
  }
  await page.reload();
  await expect(page.locator('tbody tr .row-description')).toHaveText('Guinness Draught 0,5');
  {
    const dialog = await openEdit(page, page.locator('tbody tr', { hasText: 'Guinness Draught 0,5' }));
    await descriptionField(dialog).fill('');
    const saved = await saveEdit(page, dialog);
    expect(saved.description).toBeNull();
    expect(saved.operationTypeId).toBe(beerId);
  }
  await page.goto(`/operations?walletId=${walletId}&dateTo=${isoDateDaysAgo(20)}`);
  await expect(page.locator('tbody tr')).toHaveCount(1);
  await expect(page.locator('tbody tr .row-description')).toHaveCount(0);
  await expect(page.locator('tbody tr td.type-col')).toContainText(BEER);
  expect((await read(guinnessId)).description).toBeNull();
  await page.goto(`/operations?walletId=${walletId}&search=guinness`);
  await expect(page.getByText('По этим условиям ничего не найдено')).toBeVisible();
});
