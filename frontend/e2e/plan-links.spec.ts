import { test, expect, login, apiRequest, chooseOption, ensureOperationType } from './fixtures';

/**
 * R1b (issue #83, ADR-0020 §2/§8): explicit links instead of guessing. A planned expense is linked to a loan and the
 * link is confirmed in the plan detail (then the plan is executed only by a loan payment); a loan gets its payment
 * wallet and expense type in its form; an expense category is marked necessary in its editor.
 */

interface IdDto {
  id: string;
}

interface CurrencyDto {
  id: string;
  code: string;
}

interface PlanDto {
  id: string;
  loanId: string | null;
  loanLinkState: string | null;
}

interface LoanDto {
  id: string;
  defaultWalletId: string | null;
  expenseOperationTypeId: string | null;
}

interface CategoryDto {
  id: string;
  isNecessary: boolean;
}

test.beforeEach(async ({ page }) => {
  await login(page);
});

/** A wallet in an already active currency, created through the API (no rates service needed). */
async function arrange(page: import('@playwright/test').Page, stamp: number) {
  const listCurrencies = async () => {
    const response = await apiRequest<{ data: CurrencyDto[] } | CurrencyDto[]>(page, 'GET', '/currencies?limit=100');
    return Array.isArray(response.body) ? response.body : (response.body?.data ?? []);
  };
  let list = await listCurrencies();
  if (list.length === 0) {
    // An empty stand: EUR must be in the available list (seeded or refreshed, see e2e/README.md).
    const activated = await apiRequest(page, 'POST', '/currencies', { code: 'EUR' });
    expect([201, 409], 'POST /currencies EUR').toContain(activated.status);
    list = await listCurrencies();
  }
  expect(list.length, 'an active currency is needed').toBeGreaterThan(0);
  const currency = list[0];
  const walletType = await apiRequest<IdDto>(page, 'POST', '/wallet-types', { name: `E2E R1b тип ${stamp}` });
  const wallet = await apiRequest<IdDto>(page, 'POST', '/wallets', {
    name: `E2E R1b кошелёк ${stamp}`,
    walletTypeId: walletType.body!.id,
    currencyCode: currency.code,
    initialBalanceAmount: 5000,
    accountingStartDate: new Date().toISOString().slice(0, 10),
  });
  expect(wallet.status).toBe(201);
  const typeId = await ensureOperationType(page, `E2E R1b ипотека ${stamp}`, 'Расход');
  const creditor = await apiRequest<IdDto>(page, 'POST', '/creditors', { name: `E2E R1b банк ${stamp}` });
  const loanName = `E2E R1b ипотека ${stamp}`;
  const loan = await apiRequest<IdDto>(page, 'POST', '/loans', {
    creditorId: creditor.body!.id,
    name: loanName,
    currencyId: currency.id,
    monthlyPaymentAmount: 1000,
    firstPaymentDate: new Date().toISOString().slice(0, 10),
    numberOfPayments: 12,
  });
  expect(loan.status).toBe(201);
  return { currency, walletId: wallet.body!.id, walletName: `E2E R1b кошелёк ${stamp}`, typeId, loanId: loan.body!.id, loanName };
}

test('links a planned expense to a loan and confirms it in the plan detail', async ({ page }) => {
  const stamp = Date.now();
  const s = await arrange(page, stamp);
  const start = new Date(Date.now() + 5 * 86_400_000).toISOString().slice(0, 10);
  const plan = await apiRequest<IdDto>(page, 'POST', '/planned-transactions', {
    operationTypeId: s.typeId,
    amount: '1000',
    currencyId: s.currency.id,
    walletId: s.walletId,
    startDate: start,
    recurrence: { frequency: 'Monthly', interval: 1 },
  });
  expect(plan.status).toBe(201);

  await page.goto(`/planning/plans?planId=${plan.body!.id}`);
  const links = page.getByTestId('plan-links');
  await expect(links).toBeVisible();
  await chooseOption(links, 'loanId', s.loanName);
  await chooseOption(links, 'state', 'Это платёж кредита');
  await links.getByRole('button', { name: 'Сохранить связь с кредитом' }).click();
  await expect(page.getByText('Связь с кредитом сохранена')).toBeVisible();

  const saved = await apiRequest<PlanDto>(page, 'GET', `/planned-transactions/${plan.body!.id}`);
  expect(saved.body).toMatchObject({ loanId: s.loanId, loanLinkState: 'Confirmed' });

  // A confirmed plan is executed only by a loan payment: the server refuses its own execution.
  const execute = await apiRequest(page, 'POST', `/planned-transactions/${plan.body!.id}/occurrences/${start}/execute`, {});
  expect(execute.status).toBe(409);
});

test('sets the payment wallet and the expense type of a loan in its form', async ({ page }) => {
  const stamp = Date.now();
  const s = await arrange(page, stamp);

  await page.goto('/obligations/loans');
  await page.getByRole('button', { name: `Действия с кредитом: ${s.loanName}` }).click();
  await page.getByRole('dialog', { name: 'Действия с кредитом' }).getByRole('button', { name: 'Изменить условия' }).click();
  const form = page.getByRole('dialog', { name: 'Изменить кредит' });
  await expect(form).toBeVisible();
  await chooseOption(form, 'defaultWalletId', s.walletName);
  await chooseOption(form, 'expenseOperationTypeId', `E2E R1b ипотека ${stamp}`);
  await form.getByRole('button', { name: 'Сохранить' }).click();
  await expect(form).toBeHidden();

  const loan = await apiRequest<LoanDto>(page, 'GET', `/loans/${s.loanId}`);
  expect(loan.body).toMatchObject({ defaultWalletId: s.walletId, expenseOperationTypeId: s.typeId });
});

test('marks an expense category as necessary', async ({ page }) => {
  const stamp = Date.now();
  const name = `E2E R1b продукты ${stamp}`;
  const category = await apiRequest<CategoryDto>(page, 'POST', '/expense-categories', { name, operationTypeIds: [] });
  expect(category.status).toBe(201);

  await page.goto('/planning/budgets');
  await page.getByRole('tab', { name: 'Категории расходов' }).click();
  await page.getByRole('button', { name: `Изменить категорию: ${name}` }).click();
  const dialog = page.getByRole('dialog');
  await dialog.getByText('Обязательная категория').click();
  await dialog.getByRole('button', { name: 'Сохранить' }).click();
  await expect(page.getByRole('row', { name: new RegExp(name) }).getByText('Обязательная')).toBeVisible();

  const saved = await apiRequest<CategoryDto>(page, 'GET', `/expense-categories?includeInactive=true&limit=100`);
  const list = (saved.body as unknown as { data: Array<CategoryDto & { name: string }> }).data;
  expect(list.find((item) => item.id === category.body!.id)?.isNecessary).toBe(true);
});

test('chooses the budgets of the month when they overlap (mobile)', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 });
  const stamp = Date.now();
  const month = new Date().toISOString().slice(0, 7);
  for (const code of ['EUR', 'USD']) {
    const activated = await apiRequest(page, 'POST', '/currencies', { code });
    expect([201, 409], `POST /currencies ${code}`).toContain(activated.status);
  }
  const currencies = await apiRequest<{ data: CurrencyDto[] }>(page, 'GET', '/currencies?limit=100');
  const byCode = new Map((currencies.body?.data ?? []).map((currency) => [currency.code, currency.id]));
  const typeId = await ensureOperationType(page, `E2E R1b еда ${stamp}`, 'Расход');
  const category = await apiRequest<CategoryDto>(page, 'POST', '/expense-categories', { name: `E2E R1b еда ${stamp}`, operationTypeIds: [typeId] });
  expect(category.status).toBe(201);

  const budgetIds: string[] = [];
  const existing = await apiRequest<{ data: Array<IdDto & { currencyId: string }> }>(page, 'GET', `/budgets?month=${month}&limit=100`);
  for (const code of ['EUR', 'USD']) {
    const currencyId = byCode.get(code)!;
    const found = existing.body?.data.find((budget) => budget.currencyId === currencyId);
    const id = found?.id ?? (await apiRequest<IdDto>(page, 'POST', '/budgets', { month, currencyId })).body!.id;
    budgetIds.push(id);
    const limit = await apiRequest(page, 'PUT', `/budgets/${id}/limits/${category.body!.id}`, { limit: '100' });
    expect(limit.status).toBe(200);
  }
  await apiRequest(page, 'PUT', `/budget-selections/${month}`, { budgetIds: [] });

  await page.goto('/planning/budgets');
  const block = page.getByTestId('budget-selection');
  await expect(block).toBeVisible();
  await expect(block.getByRole('status')).toContainText('Бюджеты пересекаются');
  await block.getByRole('checkbox', { name: 'USD' }).uncheck();
  await block.getByRole('button', { name: 'Сохранить выбор' }).click();
  await expect(block.getByRole('status')).toHaveText('В прогнозе — выбранные бюджеты');
  const box = await block.boundingBox();
  expect(box!.width, 'the block fits a 390px screen').toBeLessThanOrEqual(390);

  const saved = await apiRequest<{ mode: string; selectedBudgetIds: string[] }>(page, 'GET', `/budget-selections/${month}`);
  expect(saved.body).toMatchObject({ mode: 'Explicit', selectedBudgetIds: [budgetIds[0]] });

  // Leave the stand as it was: the month back to all budgets, the test limits removed.
  await block.getByRole('button', { name: 'Все бюджеты' }).click();
  await expect(block.getByRole('status')).toContainText('Бюджеты пересекаются');
  for (const id of budgetIds) {
    await apiRequest(page, 'DELETE', `/budgets/${id}/limits/${category.body!.id}`);
  }
});
