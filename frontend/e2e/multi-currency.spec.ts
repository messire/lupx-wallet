import { Locator, Page } from '@playwright/test';
import {
  test,
  expect,
  login,
  apiRequest,
  createWallet,
  chooseOption,
  clickWalletMenuTrigger,
  ensureCurrency,
  ensureOperationType,
  isoDateDaysAgo,
  selectOperationKind,
  chooseOperationType,
  operationTypeTree,
} from './fixtures';

/**
 * Stage 2 — multi-currency wallets (ADR-0012 М1–М18): accounts in a wallet, an expense spilled over to other
 * accounts with an editable rate, an account created by an operation in a new currency, a transfer between
 * currencies with an editable target amount, the transfer mode «Конвертация»/«Перемещение» between wallets (К13),
 * the display currency of a wallet, archive/auto-return (К10 «Б»)
 * and delete of an account.
 *
 * Rates: the assertions do not depend on the rate itself — the spill rate and the target amount are set by
 * hand, and the converted balance is checked against GET /exchange-rates/rate. `ensureRate` waits for the pair
 * (a new account currency triggers a rates refresh; CI serves rates from e2e/support/rates-stub.mjs).
 */

interface MoneyDto {
  amount: string;
  currencyId: string;
}

interface AccountDto {
  id: string;
  currencyId: string;
  currentBalance: MoneyDto;
  hasHistory: boolean;
  isArchived: boolean;
}

interface WalletDto {
  id: string;
  displayCurrencyId: string;
  currentBalance: MoneyDto;
  accounts: AccountDto[];
}

interface CurrencyDto {
  id: string;
  code: string;
}

const EXPENSE_TYPE = 'E2E расход';
const INCOME_TYPE = 'E2E доход';

test.beforeEach(async ({ page }) => {
  await login(page);
});

async function currencyId(page: Page, code: string): Promise<string> {
  const { body } = await apiRequest<{ data: CurrencyDto[] }>(page, 'GET', '/currencies?limit=100');
  const currency = body?.data.find((item) => item.code === code);
  expect(currency, `currency ${code} must be active`).toBeTruthy();
  return currency!.id;
}

async function getWallet(page: Page, walletId: string): Promise<WalletDto> {
  const { status, body } = await apiRequest<WalletDto>(page, 'GET', `/wallets/${walletId}`);
  expect(status).toBe(200);
  return body!;
}

async function accountIn(page: Page, walletId: string, code: string): Promise<AccountDto | undefined> {
  const id = await currencyId(page, code);
  return (await getWallet(page, walletId)).accounts.find((account) => account.currencyId === id);
}

/** POST /wallets/{id}/accounts — a quicker setup than the dialog where the dialog itself is not under test. */
async function addAccountViaApi(page: Page, walletId: string, code: string, initialBalanceAmount: string, accountingStartDate: string) {
  await ensureCurrency(page, code);
  const { status } = await apiRequest(page, 'POST', `/wallets/${walletId}/accounts`, {
    currencyCode: code,
    initialBalanceAmount,
    accountingStartDate,
  });
  expect(status, `POST /wallets/${walletId}/accounts {${code}}`).toBe(201);
}

/**
 * Waits until GET /exchange-rates/rate answers for the pair: a new account currency triggers a rates refresh in
 * the background; one explicit refresh is requested if the pair is still missing. Returns the rate.
 */
async function ensureRate(page: Page, fromCode: string, toCode: string): Promise<number> {
  const from = await currencyId(page, fromCode);
  const to = await currencyId(page, toCode);
  let refreshed = false;
  for (let attempt = 0; attempt < 30; attempt++) {
    const { status, body } = await apiRequest<{ rate: string }>(page, 'GET', `/exchange-rates/rate?from=${from}&to=${to}`);
    if (status === 200 && body) {
      return Number(body.rate);
    }
    if (!refreshed && attempt >= 2) {
      await apiRequest(page, 'POST', '/exchange-rates/refresh');
      refreshed = true;
    }
    await page.waitForTimeout(1000);
  }
  throw new Error(`No exchange rate ${fromCode} → ${toCode}: the e2e suite needs the rates refresh (network access to Frankfurter).`);
}

async function operationTypeId(page: Page, name: string): Promise<string> {
  const type = (await operationTypeTree(page)).find((item) => item.isActive && item.name === name);
  expect(type, `operation type ${name}`).toBeTruthy();
  return type!.id;
}

/** Opens the wallet detail drawer (bound to ?wallet=<id>) and returns it. */
async function openWalletDetail(page: Page, walletId: string, walletName: string): Promise<Locator> {
  await page.goto(`/wallets?wallet=${walletId}`);
  // #163: the detail is the panel beside the list on a wide screen, the drawer over it on a narrow one.
  const drawer = page.locator('[data-wallet-panel]').or(page.getByRole('dialog', { name: walletName }));
  await expect(drawer).toBeVisible();
  await expect(drawer.locator('.account-list')).toBeVisible();
  return drawer;
}

function accountRow(drawer: Locator, code: string): Locator {
  return drawer.locator('.account', { has: drawer.page().locator('.account__code', { hasText: new RegExp(`^${code}$`) }) });
}

/** Opens «Новая операция» on the Operations screen with the expense kind, wallet, type, currency and amount filled. */
async function openExpenseForm(page: Page, options: { walletName: string; currencyCode: string; amount: string }): Promise<Locator> {
  await page.goto('/operations');
  await page.locator('.page-heading').getByRole('button', { name: 'Добавить операцию' }).click();
  const dialog = page.getByRole('dialog', { name: 'Новая операция' });
  await expect(dialog).toBeVisible();
  await selectOperationKind(dialog, 'Расход');
  await chooseOption(dialog, 'walletId', options.walletName);
  await chooseOperationType(dialog, EXPENSE_TYPE);
  const currencyTrigger = dialog.locator('app-select[formcontrolname="currencyId"]').getByRole('combobox');
  await currencyTrigger.click();
  await page.getByRole('option', { name: new RegExp(`^${options.currencyCode} — `) }).click();
  await expect(currencyTrigger).toHaveText(new RegExp(`^${options.currencyCode} — `));
  await dialog.locator('input[formcontrolname="amount"]').fill(options.amount);
  return dialog;
}

async function submitOperation(page: Page, dialog: Locator): Promise<void> {
  const [response] = await Promise.all([
    page.waitForResponse((res) => res.request().method() === 'POST' && new URL(res.url()).pathname === '/api/v1/operations'),
    dialog.getByRole('button', { name: 'Создать', exact: true }).click(),
  ]);
  expect(response.status(), `POST /operations answered ${response.status()}`).toBe(201);
  await expect(dialog).toBeHidden();
}

test('adds an account in the wallet detail; the owner example −150 EUR spills over to USD with an edited rate', async ({ page }) => {
  const walletName = `E2E мультивалютный ${Date.now()}`;
  const startDate = isoDateDaysAgo(10);
  const walletId = await createWallet(page, { name: walletName, initialBalance: '100', accountingStartDate: startDate });
  await ensureCurrency(page, 'USD');
  await ensureOperationType(page, EXPENSE_TYPE, 'Расход');

  // «Добавить счёт» in the detail: USD, initial balance 100.
  const drawer = await openWalletDetail(page, walletId, walletName);
  await drawer.getByRole('button', { name: 'Добавить счёт' }).click();
  const accountDialog = page.getByRole('dialog', { name: `Новый счёт в «${walletName}»` });
  await expect(accountDialog).toBeVisible();
  const currencyCombobox = accountDialog.locator('app-currency-select').getByRole('combobox');
  await currencyCombobox.click();
  await currencyCombobox.fill('USD');
  await page.getByRole('option', { name: /^USD —/ }).click();
  await accountDialog.locator('input[formcontrolname="initialBalanceAmount"]').fill('100');
  await accountDialog.locator('app-date-input[formcontrolname="accountingStartDate"] input').fill(startDate);
  const [added] = await Promise.all([
    page.waitForResponse((res) => res.request().method() === 'POST' && new URL(res.url()).pathname === `/api/v1/wallets/${walletId}/accounts`),
    accountDialog.getByRole('button', { name: 'Добавить', exact: true }).click(),
  ]);
  expect(added.status()).toBe(201);
  await expect(accountDialog).toBeHidden();
  await expect(accountRow(drawer, 'EUR')).toContainText(/100(\.0+)?\s*EUR/);
  await expect(accountRow(drawer, 'USD')).toContainText(/100(\.0+)?\s*USD/);
  // Two accounts — the detail lists both in their own currencies (above); the compact row (#163) shows the balance only.
  await page.keyboard.press('Escape');
  const card = page.locator('.wallet-card', { hasText: walletName });
  await expect(card.locator('.wallet-card__balance')).toBeVisible();
  await expect(card.locator('.wallet-card__account')).toHaveCount(0);

  await ensureRate(page, 'EUR', 'USD');

  // −150 EUR: 100 from the EUR account, the missing 50 EUR from USD at the rate (М1, М6, М7).
  const dialog = await openExpenseForm(page, { walletName, currencyCode: 'EUR', amount: '150' });
  const split = dialog.getByRole('region', { name: 'Списание по счетам' });
  await expect(split).toBeVisible();
  const rows = split.locator('.split__row');
  await expect(rows).toHaveCount(2);
  await expect(rows.nth(0)).toContainText('счёт операции');
  await expect(rows.nth(0)).toContainText(/−100(\.0+)?\s*EUR/);
  await expect(rows.nth(1)).toContainText('USD');
  await expect(rows.nth(1)).toContainText(/покрывает 50(\.0+)?\s*EUR/);

  // The rate of the USD part is editable: 1.2 USD for 1 EUR → −60 USD.
  const rateInput = rows.nth(1).getByLabel('Курс, USD за 1 EUR');
  // М20 (К12): 50 EUR at 2.5 = 125 USD, more than the free 100 USD — allowed, with a warning on the row.
  await rateInput.fill('2.5');
  await expect(rows.nth(1).locator('.split__over-free')).toContainText(/Больше свободного на 25(\.0+)?\s*USD — счёт уйдёт в минус/);
  await rateInput.fill('1.2');
  await expect(rows.nth(1).locator('.split__over-free')).toHaveCount(0);
  await expect(rows.nth(1)).toContainText(/−60(\.0+)?\s*USD/);
  await expect(rows.nth(1).getByRole('button', { name: /Вернуть текущий курс/ })).toBeVisible();
  await submitOperation(page, dialog);

  const wallet = await getWallet(page, walletId);
  const eur = await currencyId(page, 'EUR');
  const usd = await currencyId(page, 'USD');
  expect(Number(wallet.accounts.find((account) => account.currencyId === eur)?.currentBalance.amount)).toBe(0);
  expect(Number(wallet.accounts.find((account) => account.currencyId === usd)?.currentBalance.amount)).toBe(40);

  const detail = await openWalletDetail(page, walletId, walletName);
  await expect(accountRow(detail, 'EUR').locator('.account__amount')).toHaveText(/^0(\.0+)?\s*EUR$/);
  await expect(accountRow(detail, 'USD').locator('.account__amount')).toHaveText(/^40(\.0+)?\s*USD$/);
});

test('an expense in a currency the wallet has no account in creates the account (М9)', async ({ page }) => {
  const walletName = `E2E новая валюта ${Date.now()}`;
  const walletId = await createWallet(page, { name: walletName, initialBalance: '100', accountingStartDate: isoDateDaysAgo(10) });
  await ensureCurrency(page, 'GBP');
  await ensureOperationType(page, EXPENSE_TYPE, 'Расход');
  await ensureRate(page, 'EUR', 'GBP');

  const dialog = await openExpenseForm(page, { walletName, currencyCode: 'GBP', amount: '10' });
  const split = dialog.getByRole('region', { name: 'Списание по счетам' });
  await expect(split).toBeVisible();
  await expect(split.locator('.split__row').first()).toContainText('счёт операции (будет создан)');
  await expect(split.locator('.split__row', { hasText: 'EUR' })).toContainText(/покрывает 10(\.0+)?\s*GBP/);
  await submitOperation(page, dialog);

  const gbp = await accountIn(page, walletId, 'GBP');
  expect(gbp, 'the GBP account is created by the expense').toBeTruthy();
  expect(gbp!.hasHistory).toBe(true);
  expect(Number(gbp!.currentBalance.amount)).toBe(0);
  const eurAccount = await accountIn(page, walletId, 'EUR');
  expect(Number(eurAccount!.currentBalance.amount)).toBeLessThan(100);

  const drawer = await openWalletDetail(page, walletId, walletName);
  await expect(accountRow(drawer, 'GBP')).toBeVisible();
});

test('a transfer between currencies prefills the target amount by the rate and takes an edited one (М2)', async ({ page }) => {
  const walletName = `E2E перевод валют ${Date.now()}`;
  const startDate = isoDateDaysAgo(10);
  const walletId = await createWallet(page, { name: walletName, initialBalance: '100', accountingStartDate: startDate });
  await addAccountViaApi(page, walletId, 'USD', '0', startDate);
  await ensureRate(page, 'EUR', 'USD');

  await page.goto('/transfers');
  await page.locator('.page-heading').getByRole('button', { name: 'Добавить перевод' }).click();
  const dialog = page.getByRole('dialog', { name: 'Новый перевод' });
  await expect(dialog).toBeVisible();
  await chooseOption(dialog, 'sourceWalletId', walletName);
  await chooseOption(dialog, 'sourceAccountId', 'EUR');
  await chooseOption(dialog, 'targetWalletId', walletName);
  // Within one wallet there is no mode switch (К13): the target account is chosen; the only other one is preselected.
  await expect(dialog.getByRole('radio')).toHaveCount(0);
  await chooseOption(dialog, 'targetCurrencyId', 'USD');
  await dialog.locator('input[formcontrolname="amount"]').fill('10');

  // The target amount comes from the current rate; the rate line names both currencies.
  const targetAmount = dialog.locator('input[formcontrolname="targetAmount"]');
  await expect(targetAmount).not.toHaveValue('');
  await expect(dialog.locator('.rate-line__text')).toContainText(/Курс: 1 EUR = [\d.]+ USD/);

  // The user's own target amount: 11 USD → «Ваш курс: 1 EUR = 1.1 USD», «По курсу» brings the rate back.
  await targetAmount.fill('11');
  await expect(dialog).toContainText(/Ваш курс: 1 EUR = 1\.1 USD/);
  await expect(dialog.getByRole('button', { name: 'По курсу' })).toBeVisible();

  const [response] = await Promise.all([
    page.waitForResponse((res) => res.request().method() === 'POST' && new URL(res.url()).pathname === '/api/v1/transfers'),
    dialog.getByRole('button', { name: 'Создать', exact: true }).click(),
  ]);
  expect(response.status(), `POST /transfers answered ${response.status()}`).toBe(201);
  await expect(dialog).toBeHidden();

  expect(Number((await accountIn(page, walletId, 'EUR'))!.currentBalance.amount)).toBe(90);
  expect(Number((await accountIn(page, walletId, 'USD'))!.currentBalance.amount)).toBe(11);
});

test('a conversion with a fee: the fee changes only the debit, both rates are shown, the rounded prefill is not a manual rate (issue #120)', async ({ page }) => {
  const walletName = `E2E комиссия конвертации ${Date.now()}`;
  const startDate = isoDateDaysAgo(10);
  const walletId = await createWallet(page, { name: walletName, initialBalance: '100', accountingStartDate: startDate });
  await addAccountViaApi(page, walletId, 'USD', '0', startDate);
  await ensureRate(page, 'EUR', 'USD');

  await page.goto('/transfers');
  await page.locator('.page-heading').getByRole('button', { name: 'Добавить перевод' }).click();
  const dialog = page.getByRole('dialog', { name: 'Новый перевод' });
  await chooseOption(dialog, 'sourceWalletId', walletName);
  await chooseOption(dialog, 'sourceAccountId', 'EUR');
  await chooseOption(dialog, 'targetWalletId', walletName);
  await chooseOption(dialog, 'targetCurrencyId', 'USD');
  await dialog.locator('input[formcontrolname="amount"]').fill('10');
  const targetAmount = dialog.locator('input[formcontrolname="targetAmount"]');
  await expect(targetAmount).not.toHaveValue('');
  const withoutFee = Number(await targetAmount.inputValue());

  // A fixed fee of 1 EUR on top of 10 EUR: 11 EUR are debited, the prefill (from 10 EUR) stays, the summary names both rates.
  await dialog.getByRole('checkbox', { name: 'Комиссия' }).check();
  await dialog.locator('input[formcontrolname="feeValue"]').fill('1');
  const summary = dialog.locator('.transfer-fee-summary');
  await expect(summary).toContainText(/Сумма перевода\s*10(\.00)? EUR/);
  await expect(summary).toContainText(/Спишется\s*11(\.00)? EUR/);
  expect(Number(await targetAmount.inputValue())).toBe(withoutFee);
  await expect(summary).toContainText('Курс конвертации');
  await expect(summary).toContainText('С учётом комиссии');
  const prefilled = await targetAmount.inputValue();

  const [response] = await Promise.all([
    page.waitForResponse((res) => res.request().method() === 'POST' && new URL(res.url()).pathname === '/api/v1/transfers'),
    dialog.getByRole('button', { name: 'Создать', exact: true }).click(),
  ]);
  expect(response.status(), `POST /transfers answered ${response.status()}`).toBe(201);
  const created = await response.json();
  // The prefill (rounded to cents) is stored as sent and is not a manual rate.
  expect(created.isManualRate).toBe(false);
  expect(Number(created.targetAmount.amount)).toBe(Number(prefilled));
  expect(Number(created.transferAmount.amount)).toBe(10);
  expect(Number(created.amount.amount)).toBe(11);
  expect(Number(created.fee.amount.amount)).toBe(1);

  expect(Number((await accountIn(page, walletId, 'EUR'))!.currentBalance.amount)).toBe(89);
  expect(Number((await accountIn(page, walletId, 'USD'))!.currentBalance.amount)).toBe(Number(prefilled));
});

test('a transfer to another wallet: «Конвертация» into its display currency by default, «Перемещение» keeps the currency (К13)', async ({ page }) => {
  const stamp = Date.now();
  const sourceName = `E2E К13 источник ${stamp}`;
  const targetName = `E2E К13 получатель ${stamp}`;
  const startDate = isoDateDaysAgo(10);
  const sourceId = await createWallet(page, { name: sourceName, initialBalance: '100', accountingStartDate: startDate });
  const targetId = await createWallet(page, { name: targetName, initialBalance: '0', accountingStartDate: startDate, currencyCode: 'USD' });
  await ensureRate(page, 'EUR', 'USD');

  async function openTransfer(): Promise<Locator> {
    await page.goto('/transfers');
    await page.locator('.page-heading').getByRole('button', { name: 'Добавить перевод' }).click();
    const dialog = page.getByRole('dialog', { name: 'Новый перевод' });
    await expect(dialog).toBeVisible();
    await chooseOption(dialog, 'sourceWalletId', sourceName);
    await chooseOption(dialog, 'targetWalletId', targetName);
    return dialog;
  }

  async function submitTransfer(dialog: Locator): Promise<void> {
    const [response] = await Promise.all([
      page.waitForResponse((res) => res.request().method() === 'POST' && new URL(res.url()).pathname === '/api/v1/transfers'),
      dialog.getByRole('button', { name: 'Создать', exact: true }).click(),
    ]);
    expect(response.status(), `POST /transfers answered ${response.status()}`).toBe(201);
    await expect(dialog).toBeHidden();
  }

  // «Конвертация» is the default: into the receiver's display currency USD, the target amount at the rate.
  let dialog = await openTransfer();
  await expect(dialog.getByRole('radio', { name: /^Конвертация в USD/ })).toBeChecked();
  await expect(dialog.locator('.transfer-mode__target')).toHaveText('Зачисление на счёт USD');
  await dialog.locator('input[formcontrolname="amount"]').fill('10');
  const targetAmount = dialog.locator('input[formcontrolname="targetAmount"]');
  await expect(targetAmount).not.toHaveValue('');
  await expect(dialog.locator('.rate-line__text')).toContainText(/Курс: 1 EUR = [\d.]+ USD/);
  await targetAmount.fill('11');
  await submitTransfer(dialog);
  expect(Number((await accountIn(page, targetId, 'USD'))!.currentBalance.amount)).toBe(11);

  // «Перемещение»: the same currency EUR, no conversion; the receiver gets a new EUR account.
  dialog = await openTransfer();
  await dialog.getByRole('radio', { name: /^Перемещение в EUR/ }).check();
  await expect(dialog.locator('.transfer-mode__target')).toHaveText('Счёта в EUR в кошельке нет — он будет создан при переводе');
  await dialog.locator('input[formcontrolname="amount"]').fill('5');
  await expect(dialog.locator('input[formcontrolname="targetAmount"]')).toHaveCount(0);
  await submitTransfer(dialog);

  expect(Number((await accountIn(page, sourceId, 'EUR'))!.currentBalance.amount)).toBe(85);
  expect(Number((await accountIn(page, targetId, 'EUR'))!.currentBalance.amount)).toBe(5);
  expect(Number((await accountIn(page, targetId, 'USD'))!.currentBalance.amount)).toBe(11);
});

test('changing the primary account shows the wallet balance in its currency at the current rate (ADR-0032 §1)', async ({ page }) => {
  const walletName = `E2E валюта отображения ${Date.now()}`;
  const walletId = await createWallet(page, { name: walletName, initialBalance: '100' });
  await ensureCurrency(page, 'USD');
  const rate = await ensureRate(page, 'EUR', 'USD');
  // ADR-0032 §1: the wallet currency is the currency of its primary account — an empty USD account becomes primary.
  await addAccountViaApi(page, walletId, 'USD', '0', isoDateDaysAgo(0));
  await page.reload();

  const card = page.locator('.wallet-card', { hasText: walletName });
  await clickWalletMenuTrigger(card.getByRole('button', { name: `Действия: ${walletName}` }));
  await page.locator('.wallet-card__menu-popover').getByRole('button', { name: 'Изменить' }).click();
  const edit = page.getByRole('dialog', { name: `Изменить кошелек «${walletName}»` });
  await expect(edit).toBeVisible();
  await chooseOption(edit, 'primaryAccountId', 'USD');
  const [saved] = await Promise.all([
    page.waitForResponse((res) => res.request().method() === 'PATCH' && new URL(res.url()).pathname === `/api/v1/wallets/${walletId}`),
    edit.getByRole('button', { name: 'Сохранить' }).click(),
  ]);
  expect(saved.status()).toBe(200);
  await expect(edit).toBeHidden();

  const wallet = await getWallet(page, walletId);
  expect(wallet.displayCurrencyId).toBe(await currencyId(page, 'USD'));
  expect(Math.abs(Number(wallet.currentBalance.amount) - 100 * rate)).toBeLessThan(0.01);
  // The account keeps its EUR money; the card shows the converted balance in USD.
  expect(Number(wallet.accounts[0].currentBalance.amount)).toBe(100);
  await expect(card.locator('.wallet-card__balance')).toContainText('USD');
  const shown = (await card.locator('.wallet-card__balance').innerText()).replace(/[^\d.,-]/g, '').replace(',', '.');
  expect(Math.abs(Number(shown) - 100 * rate)).toBeLessThan(0.01);
});

test('an account with operations is archived, and a new operation in its currency returns it (К10 «Б»)', async ({ page }) => {
  const walletName = `E2E архив счёта ${Date.now()}`;
  const startDate = isoDateDaysAgo(10);
  const walletId = await createWallet(page, { name: walletName, initialBalance: '100', accountingStartDate: startDate });
  await addAccountViaApi(page, walletId, 'USD', '50', startDate);
  await ensureOperationType(page, INCOME_TYPE, 'Доход');
  const usd = await currencyId(page, 'USD');
  const incomeTypeId = await operationTypeId(page, INCOME_TYPE);
  const income = await apiRequest(page, 'POST', '/operations', {
    walletId,
    operationTypeId: incomeTypeId,
    amount: '5',
    operationDate: isoDateDaysAgo(1),
    currencyId: usd,
  });
  expect(income.status).toBe(201);

  // An account with history offers «Архивировать», not «Удалить» (М16, К8).
  const drawer = await openWalletDetail(page, walletId, walletName);
  await expect(drawer.getByRole('button', { name: 'Удалить счёт USD' })).toHaveCount(0);
  await drawer.getByRole('button', { name: 'Архивировать счёт USD' }).click();
  const confirm = page.getByRole('dialog', { name: 'Архивировать счёт' });
  await expect(confirm).toContainText(`Счёт USD кошелька «${walletName}» будет архивирован`);
  await confirm.getByRole('button', { name: 'Архивировать', exact: true }).click();
  await expect(confirm).toBeHidden();
  await expect(accountRow(drawer, 'USD')).toContainText('Архивный');
  // The archived account's balance still counts: 55 USD stays on it.
  await expect(accountRow(drawer, 'USD')).toContainText(/55(\.0+)?\s*USD/);
  expect((await accountIn(page, walletId, 'USD'))!.isArchived).toBe(true);

  // A new income in USD through the form returns the account from the archive (М18).
  await page.goto('/operations');
  await page.locator('.page-heading').getByRole('button', { name: 'Добавить операцию' }).click();
  const dialog = page.getByRole('dialog', { name: 'Новая операция' });
  await selectOperationKind(dialog, 'Доход');
  await chooseOption(dialog, 'walletId', walletName);
  await chooseOperationType(dialog, INCOME_TYPE);
  const currencyTrigger = dialog.locator('app-select[formcontrolname="currencyId"]').getByRole('combobox');
  await currencyTrigger.click();
  await page.getByRole('option', { name: /^USD — / }).click();
  await dialog.locator('input[formcontrolname="amount"]').fill('7');
  await submitOperation(page, dialog);

  const account = await accountIn(page, walletId, 'USD');
  expect(account!.isArchived).toBe(false);
  expect(Number(account!.currentBalance.amount)).toBe(62);
  const detail = await openWalletDetail(page, walletId, walletName);
  await expect(accountRow(detail, 'USD')).not.toContainText('Архивный');
});

test('an account without operations is deleted (М16)', async ({ page }) => {
  const walletName = `E2E удаление счёта ${Date.now()}`;
  const startDate = isoDateDaysAgo(10);
  const walletId = await createWallet(page, { name: walletName, initialBalance: '100', accountingStartDate: startDate });
  await addAccountViaApi(page, walletId, 'GBP', '0', startDate);

  const drawer = await openWalletDetail(page, walletId, walletName);
  await expect(drawer.getByRole('button', { name: 'Архивировать счёт GBP' })).toHaveCount(0);
  await drawer.getByRole('button', { name: 'Удалить счёт GBP' }).click();
  const confirm = page.getByRole('dialog', { name: 'Удалить счёт' });
  await expect(confirm).toContainText(`Счёт GBP кошелька «${walletName}» будет удалён`);
  const [deleted] = await Promise.all([
    page.waitForResponse((res) => res.request().method() === 'DELETE' && new URL(res.url()).pathname.startsWith(`/api/v1/wallets/${walletId}/accounts/`)),
    confirm.getByRole('button', { name: 'Удалить', exact: true }).click(),
  ]);
  expect(deleted.status()).toBe(204);
  await expect(confirm).toBeHidden();
  await expect(accountRow(drawer, 'GBP')).toHaveCount(0);
  // The last active account offers neither action.
  await expect(accountRow(drawer, 'EUR').locator('.account__action')).toHaveCount(0);
  expect((await getWallet(page, walletId)).accounts).toHaveLength(1);
});
