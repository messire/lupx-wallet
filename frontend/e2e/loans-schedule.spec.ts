import { test, expect, login, apiRequest, chooseOption, ensureOperationType, dateField, primaryWalletCurrency } from './fixtures';
import type { Page } from '@playwright/test';

/**
 * #121 (ADR-0026): a loan is its schedule of expected payments. On the real API: the loan is created in one dialog from
 * the monthly payment and the number of payments (the total is the schedule sum, no second dialog) → the first payment
 * is paid → an independent expense of another type is recorded (it never changes the loan) → «Изменить сумму платежа»
 * from the planning calendar changes the second and the following payments → «Изменить сумму» of a schedule row changes
 * only the third → the card, the list, the calendar, the upcoming payments and the forecast show the same amounts.
 */

interface IdDto {
  id: string;
}

interface CurrencyDto {
  id: string;
  code: string;
  name: string;
}

interface MoneyDto {
  amount: string;
}

interface LoanDto {
  id: string;
  amountToRepay: MoneyDto;
  scheduledAmount: MoneyDto;
  paidAmount: MoneyDto;
  remainingAmount: MoneyDto;
  isLegacy: boolean;
  executedAmount?: MoneyDto;
  schedule: Array<{ position: number; dueDate: string; amount: MoneyDto; status: string; canChangeAmount: boolean; isExecuted?: boolean }>;
}

interface ForecastMovementDto {
  kind: string;
  date: string;
  amount: MoneyDto & { currencyId: string };
  convertedAmount: MoneyDto;
  loanId: string | null;
}

interface ForecastDto {
  startBalance: MoneyDto & { currencyId: string };
  days: Array<{ date: string; movements: ForecastMovementDto[] }>;
  excludedWallets: Array<{ walletId: string }>;
  missingRates: Array<{ currencyId: string }>;
}

const num = (value: MoneyDto | undefined) => Number(value?.amount);

/** `iso` + `months` calendar months (the day clamped to the month end, as the server does). */
function addMonths(iso: string, months: number): string {
  const [year, month, day] = iso.split('-').map(Number);
  const target = new Date(Date.UTC(year, month - 1 + months, 1));
  const last = new Date(Date.UTC(target.getUTCFullYear(), target.getUTCMonth() + 1, 0)).getUTCDate();
  target.setUTCDate(Math.min(day, last));
  return target.toISOString().slice(0, 10);
}

async function getLoan(page: Page, id: string): Promise<LoanDto> {
  const loan = await apiRequest<LoanDto>(page, 'GET', `/loans/${id}`);
  expect(loan.status).toBe(200);
  return loan.body!;
}

test.beforeEach(async ({ page }) => {
  await login(page);
});

test('кредит из ежемесячного платежа: создание → оплата → независимый расход → массовая правка из календаря → правка строки графика → сверка', async ({ page }) => {
  const stamp = Date.now();
  const today = new Date().toISOString().slice(0, 10);

  // ---- Arrange through the API: a currency, a wallet, two expense types and a creditor ----
  // The primary wallet currency, not the first active one: the forecast is calculated in it, so the wallet and the loan
  // need no rate (a currency without a rate, e.g. JPY left active by layout-state-missing-rate.spec.ts, would exclude them).
  const currency: CurrencyDto = await primaryWalletCurrency(page);
  const walletType = await apiRequest<IdDto>(page, 'POST', '/wallet-types', { name: `E2E #121 тип ${stamp}` });
  const walletName = `E2E #121 кошелёк ${stamp}`;
  const wallet = await apiRequest<IdDto>(page, 'POST', '/wallets', {
    name: walletName,
    walletTypeId: walletType.body!.id,
    currencyCode: currency.code,
    initialBalanceAmount: 10000,
    accountingStartDate: today,
  });
  expect(wallet.status).toBe(201);
  const loanTypeId = await ensureOperationType(page, `E2E #121 кредит ${stamp}`, 'Расход');
  const otherTypeId = await ensureOperationType(page, `E2E #121 прочее ${stamp}`, 'Расход');
  // #140: no creditor dictionary — the creditor is typed in the loan form as a new name.
  const creditorName = `E2E #121 банк ${stamp}`;

  // ---- 1. Create: monthly 1000 × 3 from today — one dialog, the total comes from the server preview ----
  const loanName = `E2E #121 кредит ${stamp}`;
  await page.goto('/obligations/loans');
  await page.getByRole('button', { name: 'Добавить кредит' }).click();
  const form = page.getByRole('dialog', { name: 'Новый кредит' });
  await expect(form).toBeVisible();
  await expect(form.getByText('Сумма к погашению')).toHaveCount(0);
  await form.getByTestId('loan-creditor-name').locator('input').fill(creditorName);
  await form.locator('input[formcontrolname="name"]').fill(loanName);
  await chooseOption(form, 'currencyId', `${currency.code} — ${currency.name}`);
  await form.getByTestId('loan-monthly-payment').fill('1000');
  await dateField(form, 'firstPaymentDate').fill(today);
  await form.getByTestId('loan-number-of-payments').fill('3');
  await expect(form.getByTestId('loan-terms-preview')).toContainText(/Платежей\s*3/);
  await expect(form.getByTestId('loan-terms-preview')).toContainText(/3\s?000/);
  const [createdResponse] = await Promise.all([
    page.waitForResponse((res) => res.request().method() === 'POST' && new URL(res.url()).pathname === '/api/v1/loans'),
    form.getByRole('button', { name: 'Создать' }).click(),
  ]);
  expect(createdResponse.status()).toBe(201);
  const loanId = ((await createdResponse.json()) as IdDto).id;
  await expect(form).toBeHidden();
  // No second dialog: the schedule exists already.
  await expect(page.getByRole('dialog', { name: 'График платежей' })).toHaveCount(0);

  let loan = await getLoan(page, loanId);
  expect(loan.schedule.map((item) => item.position)).toEqual([0, 1, 2]);
  expect(num(loan.amountToRepay)).toBe(3000);
  expect(loan.isLegacy).toBe(false);
  const [first, second, third] = loan.schedule;

  // ---- 2. Pay the first payment ----
  const payment = await apiRequest(page, 'POST', `/loans/${loanId}/payments`, {
    walletId: wallet.body!.id,
    operationTypeId: loanTypeId,
    amount: '1000',
    paymentDate: today,
  });
  expect(payment.status, JSON.stringify(payment.body)).toBe(201);

  // ---- 3. An independent expense of another type: a regular fact, the loan is unchanged ----
  const expense = await apiRequest(page, 'POST', '/operations', {
    walletId: wallet.body!.id,
    operationTypeId: otherTypeId,
    amount: '1000',
    currencyId: currency.id,
    operationDate: today,
  });
  expect(expense.status, JSON.stringify(expense.body)).toBe(201);
  loan = await getLoan(page, loanId);
  expect(num(loan.paidAmount)).toBe(1000);
  expect(num(loan.remainingAmount)).toBe(2000);
  expect(loan.schedule[0].canChangeAmount).toBe(false);

  // ---- 4. From the calendar: «Изменить сумму платежа» of the second payment → 600 for it and the following ----
  await page.goto(`/planning/calendar?month=${second.dueDate.slice(0, 7)}`);
  await page.getByRole('group', { name: 'Вид календаря' }).getByRole('button', { name: 'Список' }).click();
  const calendarEvent = page.locator('li', { hasText: loanName }).filter({ has: page.getByTestId('calendar-loan-change-amount') }).first();
  await calendarEvent.getByTestId('calendar-loan-change-amount').click();
  await expect(page).toHaveURL(/\/obligations\/loans/);
  const amountDialog = page.getByRole('dialog', { name: 'Изменить сумму платежа' });
  await expect(amountDialog).toBeVisible();
  await amountDialog.getByTestId('amount-change-amount').fill('600');
  await amountDialog.getByText('Этот и все последующие').click();
  await expect(amountDialog.getByTestId('amount-change-affected')).toHaveText('2');
  await expect(amountDialog.getByTestId('amount-change-total')).toContainText(/2\s?200/);
  await expect(amountDialog.getByTestId('amount-change-save').getByRole('button')).toBeDisabled();
  await amountDialog.getByText('Перезаписать суммы платежей: 2').click();
  await amountDialog.getByTestId('amount-change-save').getByRole('button').click();
  await expect(amountDialog).toBeHidden();

  loan = await getLoan(page, loanId);
  expect(loan.schedule.map((item) => num(item.amount))).toEqual([1000, 600, 600]);
  expect(loan.schedule.map((item) => item.dueDate)).toEqual([first.dueDate, second.dueDate, third.dueDate]);
  expect(num(loan.amountToRepay)).toBe(2200);
  expect(num(loan.remainingAmount)).toBe(1200);

  // ---- 5. From the schedule of the card: «Изменить сумму» of the third payment only → 800 ----
  // A saved amount change reopens the loan detail after the dialog's close animation (onAmountChanged → afterClose):
  // wait for it instead of racing it with a click on the list row behind it.
  const details = page.getByRole('dialog', { name: loanName });
  await expect(details).toBeVisible();
  await details.locator('tr[data-position="2"]').getByTestId('schedule-change-amount').getByRole('button').click();
  await expect(amountDialog).toBeVisible();
  await amountDialog.getByTestId('amount-change-amount').fill('800');
  await expect(amountDialog.getByTestId('amount-change-affected')).toHaveText('1');
  await amountDialog.getByTestId('amount-change-save').getByRole('button').click();
  await expect(amountDialog).toBeHidden();

  // ---- 6. Reconciliation: the card, the list, the calendar, the upcoming payments and the forecast ----
  loan = await getLoan(page, loanId);
  expect(loan.schedule.map((item) => num(item.amount))).toEqual([1000, 600, 800]);
  expect(num(loan.amountToRepay)).toBe(2400);
  expect(num(loan.scheduledAmount)).toBe(2400);
  expect(num(loan.remainingAmount)).toBe(1400);

  const list = await apiRequest<{ data: LoanDto[] }>(page, 'GET', `/loans?creditorName=${encodeURIComponent(creditorName)}`);
  expect(num(list.body!.data.find((item) => item.id === loanId)?.remainingAmount)).toBe(1400);

  // Upcoming payments: the open items of the loan with their new outstanding amounts (600 and 800), the paid one is gone.
  const upcoming = await apiRequest<{ items: Array<{ kind: string; loanId?: string | null; date: string; amount: MoneyDto }> }>(
    page,
    'GET',
    '/reporting/upcoming-payments?days=120',
  );
  expect(upcoming.status).toBe(200);
  const loanItems = upcoming.body!.items.filter((item) => item.loanId === loanId);
  expect(loanItems.map((item) => [item.date, num(item.amount)])).toEqual([
    [second.dueDate, 600],
    [third.dueDate, 800],
  ]);

  // The cash-flow forecast counts the loan's future payments once, with the new amounts (600 + 800): exactly these two
  // structured movements of this loan, by date and amount, in the forecast currency (no conversion, nothing left out).
  const forecast = await apiRequest<ForecastDto>(page, 'GET', '/reporting/cash-flow-forecast?months=6');
  expect(forecast.status).toBe(200);
  const body = forecast.body!;
  expect(body.startBalance.currencyId, 'the forecast currency is the primary wallet currency').toBe(currency.id);
  expect(body.excludedWallets.map((item) => item.walletId), 'the test wallet is not excluded').not.toContain(wallet.body!.id);
  expect(body.missingRates.map((item) => item.currencyId), 'the loan currency needs no rate').not.toContain(currency.id);
  const loanMovements = body.days.flatMap((day) =>
    day.movements.filter((movement) => movement.loanId === loanId).map((movement) => ({ day: day.date, ...movement })),
  );
  expect(
    loanMovements.map((movement) => [
      movement.day,
      movement.date,
      movement.kind,
      num(movement.amount),
      movement.amount.currencyId,
      num(movement.convertedAmount),
    ]),
  ).toEqual([
    [second.dueDate, second.dueDate, 'LoanPayment', -600, currency.id, -600],
    [third.dueDate, third.dueDate, 'LoanPayment', -800, currency.id, -800],
  ]);

  await page.goto(`/planning/calendar?month=${third.dueDate.slice(0, 7)}`);
  await page.getByRole('group', { name: 'Вид календаря' }).getByRole('button', { name: 'Список' }).click();
  await expect(page.locator('li', { hasText: loanName }).last()).toContainText(/800/);
});

/**
 * ADR-0026 §10 (owner, 2026-12-16): the first payment 3 months ago, 12 × 500 → the past payments are executed at creation
 * (no operations), the form preview says so, the schedule and the calendar mark them «Исполнен», their amount is not
 * editable, the remaining is 6000 − executed, and the upcoming payments have no overdue item of this loan.
 */
test('кредит с прошлыми датами: прошлые платежи исполнены без операций', async ({ page }) => {
  const stamp = Date.now();
  const today = new Date().toISOString().slice(0, 10);
  const firstDate = addMonths(today, -3);
  // Normally 3 (a month end may clamp the first date to an earlier day — then one more): the server rule, mirrored.
  const executedCount = Array.from({ length: 12 }, (_, i) => addMonths(firstDate, i)).filter((date) => date < today).length;
  const remaining = 6000 - 500 * executedCount;

  const currency: CurrencyDto = await primaryWalletCurrency(page);
  const creditorName = `E2E #121 банк прошлое ${stamp}`;

  const loanName = `E2E #121 прошлое ${stamp}`;
  await page.goto('/obligations/loans');
  await page.getByRole('button', { name: 'Добавить кредит' }).click();
  const form = page.getByRole('dialog', { name: 'Новый кредит' });
  await form.getByTestId('loan-creditor-name').locator('input').fill(creditorName);
  await form.locator('input[formcontrolname="name"]').fill(loanName);
  await chooseOption(form, 'currencyId', `${currency.code} — ${currency.name}`);
  await form.getByTestId('loan-monthly-payment').fill('500');
  await dateField(form, 'firstPaymentDate').fill(firstDate);
  await form.getByTestId('loan-number-of-payments').fill('12');
  await expect(form.getByTestId('loan-terms-executed')).toContainText(new RegExp(`Исполнено платежей\\s*${executedCount}`));
  const [createdResponse] = await Promise.all([
    page.waitForResponse((res) => res.request().method() === 'POST' && new URL(res.url()).pathname === '/api/v1/loans'),
    form.getByRole('button', { name: 'Создать' }).click(),
  ]);
  expect(createdResponse.status()).toBe(201);
  const loanId = ((await createdResponse.json()) as IdDto).id;

  const loan = await getLoan(page, loanId);
  expect(loan.schedule.filter((item) => item.isExecuted).length).toBe(executedCount);
  expect(loan.schedule[executedCount].isExecuted).toBe(false);
  expect(loan.schedule.slice(0, executedCount).every((item) => item.status === 'Paid' && !item.canChangeAmount)).toBe(true);
  expect(num(loan.amountToRepay)).toBe(6000);
  expect(num(loan.paidAmount)).toBe(0);
  expect(num(loan.executedAmount)).toBe(6000 - remaining);
  expect(num(loan.remainingAmount)).toBe(remaining);

  // The schedule of the card: the executed rows are marked and their amount cannot be changed.
  // Creating a loan does not open its detail: open it from the list once the create dialog is gone.
  await expect(form).toBeHidden();
  const details = page.getByRole('dialog', { name: loanName });
  await page.getByRole('button', { name: loanName }).first().click();
  await expect(details).toBeVisible();
  const executedRow = details.locator('tr[data-position="0"]');
  await expect(executedRow).toHaveAttribute('data-executed', 'true');
  await expect(executedRow).toContainText('Исполнен');
  await expect(executedRow.getByTestId('schedule-change-amount')).toHaveCount(0);

  // The calendar shows the past payment as executed, without «Изменить сумму платежа».
  await page.goto(`/planning/calendar?month=${loan.schedule[0].dueDate.slice(0, 7)}`);
  await page.getByRole('group', { name: 'Вид календаря' }).getByRole('button', { name: 'Список' }).click();
  const calendarEvent = page.locator('li', { hasText: loanName }).first();
  await expect(calendarEvent).toContainText('Исполнен');
  await expect(calendarEvent.getByTestId('calendar-loan-change-amount')).toHaveCount(0);

  // Upcoming payments: nothing overdue for this loan.
  const upcoming = await apiRequest<{ items: Array<{ loanId?: string | null; isOverdue: boolean; date: string }> }>(
    page,
    'GET',
    '/reporting/upcoming-payments?days=40',
  );
  expect(upcoming.status).toBe(200);
  const loanItems = upcoming.body!.items.filter((item) => item.loanId === loanId);
  expect(loanItems.every((item) => !item.isOverdue && item.date >= today)).toBe(true);
});
