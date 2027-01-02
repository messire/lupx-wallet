import { test, expect, login, createWallet, apiRequest, isoDateDaysAgo, ruDate, chooseOption } from './fixtures';
import type { Locator, Page } from '@playwright/test';

/**
 * «Планирование» on the real API (ADR-0017 §11, §13, P4): a USD wallet with a planned income and a planned expense in
 * the current month and a budget limit on the expense's category. The Обзор shows «Запланировано», «Осталось» and «На
 * конец периода», the matrix and the calendar show the plans, executing the expense plan updates the numbers, the old
 * forecast links redirect to the Обзор, and the «Бюджеты» tab shows «осталось N · в день M» by the owner's rule
 * (max(0, limit − fact) spread over the days left in the month, both computed by the server).
 *
 * Every page is narrowed to the scenario's own wallet (`scope=Wallets`) and its currency, so the numbers do not depend
 * on what other scenarios left in the shared database.
 */

interface IdDto {
  id: string;
}

interface CurrencyDto {
  id: string;
  code: string;
}

interface BudgetDto {
  id: string;
  month: string;
  currencyId: string;
}

/** Decimal strings from the API and the UI compared as numbers ("300", "300.00" and "300.00 USD" are the same). */
function numberIn(text: string | null): number {
  const match = (text ?? '').replace(/ /g, '').replace(/\s+(?=\d)/g, '').match(/-?\d+(?:[.,]\d+)?/);
  return match ? Number(match[0].replace(',', '.')) : NaN;
}

async function created<T = IdDto>(page: Page, path: string, body: unknown): Promise<T> {
  const { status, body: result } = await apiRequest<T>(page, 'POST', path, body);
  expect(status, `POST ${path} answered ${status}: ${JSON.stringify(result)}`).toBe(201);
  return result as T;
}

/** A value line of an Обзор card (`data-card` / `data-line` of the default renderer). */
function cardLine(page: Page, card: string, line: string): Locator {
  return page.locator(`article[data-card="${card}"] [data-line="${line}"] dd`);
}

/** Expands «Расчёт и исполнение» of the Обзор (#164: collapsed by default). */
async function openDetails(page: Page): Promise<void> {
  const toggle = page.getByRole('button', { name: /Расчёт и исполнение/ });
  await expect(toggle).toHaveAttribute('aria-expanded', 'false');
  await toggle.click();
  await expect(toggle).toHaveAttribute('aria-expanded', 'true');
}

async function expectAmount(locator: Locator, amount: number): Promise<void> {
  await expect.poll(async () => numberIn(await locator.textContent())).toBe(amount);
}

test.beforeEach(async ({ page }) => {
  await login(page);
});

test('Планирование: Обзор, матрица, календарь, исполнение плана, старые ссылки и «осталось · в день» бюджета', async ({ page }) => {
  const stamp = Date.now();
  const walletName = `E2E план кошелёк ${stamp}`;
  const incomeType = `E2E плановый доход ${stamp}`;
  const expenseType = `E2E плановый расход ${stamp}`;
  const categoryName = `E2E категория плана ${stamp}`;
  const today = isoDateDaysAgo(0);
  const month = today.slice(0, 7);

  const walletId = await createWallet(page, { name: walletName, initialBalance: '1000', currencyCode: 'USD' });
  expect(walletId, 'the wallet id is needed for the scope').not.toBe('');

  const { body: currencies } = await apiRequest<{ data: CurrencyDto[] }>(page, 'GET', '/currencies?limit=100');
  const usdId = currencies?.data.find((currency) => currency.code === 'USD')?.id;
  expect(usdId, 'USD is active after the wallet is created').toBeTruthy();

  const income = await created(page, '/operation-types', { name: incomeType, behaviorKind: 'Income' });
  const expense = await created(page, '/operation-types', { name: expenseType, behaviorKind: 'Expense' });
  const category = await created(page, '/expense-categories', { name: categoryName, operationTypeIds: [expense.id] });
  const incomePlan = await created(page, '/planned-transactions', {
    operationTypeId: income.id,
    amount: '300',
    currencyId: usdId,
    walletId,
    description: `E2E зарплата ${stamp}`,
    startDate: today,
    recurrence: null,
  });
  const expenseTitle = `E2E покупка ${stamp}`;
  const expensePlan = await created(page, '/planned-transactions', {
    operationTypeId: expense.id,
    amount: '100',
    currencyId: usdId,
    walletId,
    description: expenseTitle,
    startDate: today,
    recurrence: null,
  });

  // A budget of the month in USD: a rerun or another scenario may already have one (one per month and currency).
  let budgetId: string;
  const budget = await apiRequest<BudgetDto>(page, 'POST', '/budgets', { month, currencyId: usdId });
  if (budget.status === 201) {
    budgetId = budget.body!.id;
  } else {
    const { body: budgets } = await apiRequest<{ data: BudgetDto[] }>(page, 'GET', `/budgets?month=${month}&limit=100`);
    budgetId = budgets!.data.find((entry) => entry.currencyId === usdId)!.id;
  }
  const limit = await apiRequest(page, 'PUT', `/budgets/${budgetId}/limits/${category.id}`, { limit: '500' });
  expect(limit.status, `PUT limit answered ${limit.status}`).toBeLessThan(300);

  let operationId: string | null = null;
  const scope = `scope=Wallets&walletIds=${walletId}&currencyId=${usdId}`;
  try {
    // ---- Обзор: «Запланировано», «Осталось», «На конец периода» ----
    await page.goto(`/planning?${scope}`);
    // #164: the summary first, the eight groups behind the collapsed «Расчёт и исполнение».
    await expectAmount(page.locator('[data-summary="net-flow"] dd').first(), 200);
    await expect(page.locator('article[data-card="planned"]')).toHaveCount(0);
    await openDetails(page);
    await expect(page.locator('article[data-card="planned"]')).toContainText('Запланировано');
    await expectAmount(cardLine(page, 'planned', 'active-income'), 300);
    await expectAmount(cardLine(page, 'planned', 'active-expense'), 100);
    await expectAmount(cardLine(page, 'execution', 'remaining-income'), 300);
    await expectAmount(cardLine(page, 'execution', 'remaining-expense'), 100);
    await expectAmount(cardLine(page, 'execution', 'executed-expense'), 0);
    await expect(page.locator('article[data-card="end"]')).toContainText('На конец периода');
    // 1000 + 300 − 100; the budget estimate stays out of the trajectory with scope=Wallets (ADR-0017 §13).
    await expectAmount(cardLine(page, 'end', 'cash-end'), 1200);

    // ---- Финансовый план: the matrix has both plans in the current month ----
    await page.goto(`/planning/plan?${scope}`);
    const matrix = page.getByRole('region', { name: 'Финансовый план по месяцам' });
    await expect(matrix).toBeVisible();
    const incomeRow = matrix.locator('tr', { has: page.locator('th', { hasText: incomeType }) });
    const expenseRow = matrix.locator('tr', { has: page.locator('th', { hasText: expenseType }) });
    await expect(incomeRow).toContainText(/300/);
    await expect(expenseRow).toContainText(/100/);

    // ---- Календарь: the sums in today's cell ----
    await page.goto(`/planning/calendar?${scope}`);
    const day = page.locator(`.month__grid button.day[data-date="${today}"]`);
    await expect(day.locator('.day__sums')).toContainText('300');
    await expect(day.locator('.day__sums')).toContainText('100');

    // Keyboard: the grid is one Tab stop, arrows move the focus by a day (WAI-ARIA grid).
    await day.focus();
    const neighbour = today.endsWith(`-01`) ? 'ArrowRight' : 'ArrowLeft';
    await page.keyboard.press(neighbour);
    await expect(page.locator('.month__grid button.day:focus')).not.toHaveAttribute('data-date', today);
    await page.keyboard.press(neighbour === 'ArrowLeft' ? 'ArrowRight' : 'ArrowLeft');
    await expect(page.locator('.month__grid button.day:focus')).toHaveAttribute('data-date', today);

    // ---- Исполнить план расхода: the day panel → «Действия» → «Исполнить…» → «Создать операцию» ----
    await day.click();
    await page.getByRole('button', { name: `Действия с наступлением: ${expenseTitle}, ${ruDate(today)}` }).click();
    const actions = page.getByRole('dialog', { name: 'Действия с наступлением' });
    await actions.getByRole('button', { name: 'Исполнить…' }).click();
    const execute = page.getByRole('dialog', { name: 'Новая операция по плану' });
    await expect(execute).toBeVisible();
    await expect(execute.locator('input[formcontrolname="amount"]')).toHaveValue(/^100(\.00)?$/);
    const [executed] = await Promise.all([
      page.waitForResponse(
        (res) => res.request().method() === 'POST' && new URL(res.url()).pathname.endsWith(`/occurrences/${today}/execute`),
      ),
      execute.getByRole('button', { name: 'Создать операцию' }).click(),
    ]);
    expect(executed.status(), 'execute answered').toBe(201);
    operationId = ((await executed.json()) as { operationId: string }).operationId;
    await expect(execute).toBeHidden();
    await expect(day.locator('.day__sums')).not.toContainText('100');

    // The Обзор after the execution: executed 100, nothing left to spend by the plan, the end balance is unchanged.
    await page.goto(`/planning?${scope}`);
    await openDetails(page);
    await expectAmount(cardLine(page, 'execution', 'executed-expense'), 100);
    await expectAmount(cardLine(page, 'execution', 'remaining-expense'), 0);
    await expectAmount(cardLine(page, 'planned', 'active-expense'), 100);
    await expectAmount(cardLine(page, 'end', 'cash-end'), 1200);

    // ---- Old links of the forecast redirect to the Обзор ----
    await page.goto('/forecast');
    await expect(page).toHaveURL(/\/planning(\?.*)?$/);
    await page.goto('/analytics/forecast?months=3');
    await expect(page).toHaveURL(/\/planning\?period=3$/);

    // ---- Бюджеты: «осталось 400 · в день 400 / days left» (limit 500, fact 100) ----
    await page.goto('/planning/budgets');
    // Leftover budgets of other currencies in the shared database: open the USD budget of this test explicitly.
    await expect(page.locator('app-budgets-list').first()).toBeVisible();
    const budgetCurrency = page.locator('app-field', { hasText: 'Валюта бюджета' }).getByRole('combobox');
    const row = page.locator('app-budgets-list tr', { hasText: categoryName });
    // The currency selector appears once the month's budgets are loaded; wait for it or for the USD row itself.
    await expect(row.or(budgetCurrency).first()).toBeVisible();
    if ((await budgetCurrency.count()) > 0 && ((await budgetCurrency.textContent()) ?? '').trim() !== 'USD') {
      await chooseOption(budgetCurrency, 'USD');
    }
    const pace = row.locator('[data-remaining-per-day]');
    await expect(pace).toContainText('осталось');
    const text = ((await pace.textContent()) ?? '').replace(/\s+/g, ' ').trim();
    const match = text.match(/^осталось (.+) USD · в день (.+) USD$/);
    expect(match, `«${text}»`).not.toBeNull();
    const [year, monthNumber, dayNumber] = today.split('-').map(Number);
    const daysLeft = new Date(Date.UTC(year, monthNumber, 0)).getUTCDate() - dayNumber + 1;
    expect(numberIn(match![1])).toBe(400);
    expect(numberIn(match![2])).toBeCloseTo(400 / daysLeft, 2);
  } finally {
    // Best-effort teardown: the operation first (then the wallet can be deleted), the plans, the limit and category.
    if (operationId) {
      await apiRequest(page, 'DELETE', `/operations/${operationId}`).catch(() => undefined);
    }
    for (const plan of [incomePlan, expensePlan]) {
      const removed = await apiRequest(page, 'DELETE', `/planned-transactions/${plan.id}`).catch(() => null);
      if (removed && removed.status >= 400) {
        await apiRequest(page, 'POST', `/planned-transactions/${plan.id}/finish`, {}).catch(() => undefined);
      }
    }
    await apiRequest(page, 'DELETE', `/budgets/${budgetId}/limits/${category.id}`).catch(() => undefined);
    await apiRequest(page, 'DELETE', `/expense-categories/${category.id}`).catch(() => undefined);
  }
});
