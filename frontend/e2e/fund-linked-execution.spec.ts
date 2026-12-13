import { test, expect, login, apiRequest, ensureOperationType, isoDateDaysAgo, ruDate } from './fixtures';

/**
 * Release blocker #96 (ADR-0020 §2, §4): a planned payment linked to a fund is paid from the fund. The calendar offers
 * «Оплатить из фонда…», the dialog names the fund, and the execution is one operation that is also a spending of the
 * fund: cash −400, the fund reserve −400, spent +400, the free money of the wallet unchanged (not decreased twice).
 */

interface IdDto {
  id: string;
}

interface CurrencyDto {
  id: string;
  code: string;
}

interface MoneyDto {
  amount: string;
}

interface FundDto {
  reserved: MoneyDto;
  spent: MoneyDto;
  spendings: Array<{ operationId: string }>;
}

interface ReservationDto {
  balance: MoneyDto;
  reserved: MoneyDto;
  free: MoneyDto;
}

test.beforeEach(async ({ page }) => {
  await login(page);
});

test('pays a fund-linked planned expense from the fund: one operation, the reserve released, free unchanged', async ({ page }) => {
  const stamp = Date.now();
  const today = isoDateDaysAgo(0);

  const listCurrencies = async () => {
    const response = await apiRequest<{ data: CurrencyDto[] } | CurrencyDto[]>(page, 'GET', '/currencies?limit=100');
    return Array.isArray(response.body) ? response.body : (response.body?.data ?? []);
  };
  let currencies = await listCurrencies();
  if (currencies.length === 0) {
    const activated = await apiRequest(page, 'POST', '/currencies', { code: 'EUR' });
    expect([201, 409], 'POST /currencies EUR').toContain(activated.status);
    currencies = await listCurrencies();
  }
  const currency = currencies[0];
  const walletType = await apiRequest<IdDto>(page, 'POST', '/wallet-types', { name: `E2E #96 тип ${stamp}` });
  const wallet = await apiRequest<IdDto & { accounts: IdDto[] }>(page, 'POST', '/wallets', {
    name: `E2E #96 кошелёк ${stamp}`,
    walletTypeId: walletType.body!.id,
    currencyCode: currency.code,
    initialBalanceAmount: 1000,
    accountingStartDate: today,
  });
  expect(wallet.status).toBe(201);
  const walletId = wallet.body!.id;
  const accountId = wallet.body!.accounts[0].id;
  const typeId = await ensureOperationType(page, `E2E #96 отпуск ${stamp}`, 'Расход');
  const fundName = `E2E #96 отпуск ${stamp}`;
  const fund = await apiRequest<IdDto>(page, 'POST', '/funds', { name: fundName, targetAmount: '1000', currencyId: currency.id });
  expect(fund.status).toBe(201);
  const reserve = await apiRequest(page, 'POST', `/funds/${fund.body!.id}/reserve`, { accountId, amount: '400' });
  expect(reserve.status).toBe(200);
  const title = `E2E #96 путёвка ${stamp}`;
  const plan = await apiRequest<IdDto>(page, 'POST', '/planned-transactions', {
    operationTypeId: typeId,
    amount: '400',
    currencyId: currency.id,
    walletId,
    description: title,
    startDate: today,
    recurrence: null,
  });
  expect(plan.status).toBe(201);
  const link = await apiRequest(page, 'PUT', `/planned-transactions/${plan.body!.id}/fund-link`, { fundId: fund.body!.id });
  expect(link.status).toBe(200);

  const before = await apiRequest<ReservationDto>(page, 'GET', `/funds/wallet-reservations/${walletId}`);
  expect(Number(before.body!.free.amount)).toBe(600);

  await page.goto(`/planning/calendar?scope=Wallets&walletIds=${walletId}&currencyId=${currency.id}`);
  const day = page.locator(`.month__grid button.day[data-date="${today}"]`);
  await day.click();
  await page.getByRole('button', { name: `Действия с наступлением: ${title}, ${ruDate(today)}` }).click();
  const actions = page.getByRole('dialog', { name: 'Действия с наступлением' });
  await expect(actions.getByRole('button', { name: 'Исполнить…' })).toHaveCount(0);
  await actions.getByRole('button', { name: 'Оплатить из фонда…' }).click();

  const dialog = page.getByRole('dialog', { name: 'Трата фонда по плану' });
  await expect(dialog).toBeVisible();
  await expect(dialog.getByTestId('execute-fund')).toHaveText(`Трата фонда «${fundName}»`);
  const [executed] = await Promise.all([
    page.waitForResponse(
      (res) => res.request().method() === 'POST' && new URL(res.url()).pathname.endsWith(`/occurrences/${today}/execute`),
    ),
    dialog.getByRole('button', { name: 'Оплатить из фонда' }).click(),
  ]);
  expect(executed.status(), 'execute answered').toBe(201);
  const operationId = ((await executed.json()) as { operationId: string }).operationId;
  await expect(dialog).toBeHidden();

  const after = await apiRequest<FundDto>(page, 'GET', `/funds/${fund.body!.id}`);
  expect(Number(after.body!.reserved.amount), 'reserved −400').toBe(0);
  expect(Number(after.body!.spent.amount), 'spent +400').toBe(400);
  expect(after.body!.spendings.map((spending) => spending.operationId)).toEqual([operationId]);
  const reservation = await apiRequest<ReservationDto>(page, 'GET', `/funds/wallet-reservations/${walletId}`);
  expect(Number(reservation.body!.balance.amount), 'cash −400').toBe(600);
  expect(Number(reservation.body!.free.amount), 'free is not decreased twice').toBe(600);
  const operations = await apiRequest<{ data: Array<{ id: string; kind: string }> }>(page, 'GET', `/operations?walletId=${walletId}&limit=100`);
  expect(operations.body!.data.filter((operation) => operation.kind === 'Expense').map((operation) => operation.id)).toEqual([operationId]);

  // Deleting the operation gives the reserve back and the occurrence is expected again.
  const removed = await apiRequest(page, 'DELETE', `/operations/${operationId}`);
  expect(removed.status).toBe(204);
  const restored = await apiRequest<FundDto>(page, 'GET', `/funds/${fund.body!.id}`);
  expect(Number(restored.body!.reserved.amount)).toBe(400);
  expect(Number(restored.body!.spent.amount)).toBe(0);
});
