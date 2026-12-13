import type { Locator, Page } from '@playwright/test';
import { test, expect, login, apiRequest, ensureCurrency, ensureOperationType, chooseOperationType } from './fixtures';

/**
 * Сквозной сценарий R6 (ADR-0020 §8, issue #82) on the real API, one currency (USD, no exchange rates): доход → расход
 * быстрой формой главной (без плана) → дневной лимит → цель и долг с резервом → годовой план (12 месяцев) → факт
 * плановой траты и её отмена → пересчёт без двойного учёта.
 *
 * A new USD wallet becomes the primary one for the test (the previous primary is restored at the end). Every step is
 * compared with GET /reporting/daily-finance as a delta to the previous step (other scenarios may have left data in the
 * shared database); the main page shows the server numbers, the matrix of the active plan reconciles with the main
 * page. Executing the planned expense turns the forecast into the fact: the free balance at the month end does not
 * move (not counted twice); deleting the operation returns the plan to «ожидается» and every number to the step
 * before. The API is used where the UI is not the subject (the forms have their own scenarios).
 */

interface Money {
  amount: string;
  currencyId: string;
}

interface DailyFinanceDto {
  asOf: string;
  currencyId: string;
  balances: { free: Money; total: Money };
  spending: { today: Money; week: Money; month: Money };
  freeEnd: Money;
  availableToMonthEnd: Money;
  dailyLimit: { amount: Money | null; coverage: { status: 'Complete' | 'Partial' } };
}

interface WalletDto {
  id: string;
  isPrimary: boolean;
  accounts: { id: string; currencyId: string }[];
}

interface SavedPlanDto {
  id: string;
  status: 'Draft' | 'Active' | 'Archived';
  version: number;
}

interface MatrixDto {
  status: string;
  months: { month: string }[];
  mainPage: { status: string; matrixFreeEnd: string | null; freeEnd: string | null; matches: boolean | null };
}

const num = (money: Money | null | undefined): number => Number(money?.amount ?? NaN);

/** Decimal strings in the UI compared as numbers ("1 600.00 USD" → 1600). */
function numberIn(text: string | null): number {
  const match = (text ?? '').replace(/[\s  ]/g, '').replace('−', '-').match(/[-+]?\d+(?:[.,]\d+)?/);
  return match ? Number(match[0].replace(',', '.')) : NaN;
}

/** The UI shows 2 decimals; a converted server amount may have more (3230.375 is shown as 3230.38). */
async function expectAmount(locator: Locator, amount: number): Promise<void> {
  await expect.poll(async () => Math.abs(numberIn(await locator.textContent()) - amount)).toBeLessThanOrEqual(0.0051);
}

async function daily(page: Page): Promise<DailyFinanceDto> {
  const result = await apiRequest<DailyFinanceDto>(page, 'GET', '/reporting/daily-finance');
  expect(result.status).toBe(200);
  return result.body!;
}

/**
 * Waits until GET /reporting/daily-finance stops changing. Creating a wallet and making it primary request a rate refresh
 * in the background (PrimaryWalletChangedHandler); where the stand reaches the rates service, the wallets of other
 * scenarios in other currencies get their rates a few seconds later and every total jumps — the deltas of the steps must
 * start after that.
 */
async function settledDaily(page: Page): Promise<DailyFinanceDto> {
  const key = (d: DailyFinanceDto) => JSON.stringify([d.balances, d.spending, d.freeEnd, d.availableToMonthEnd, d.dailyLimit]);
  let last = await daily(page);
  let stableSince = Date.now();
  const deadline = Date.now() + 90_000;
  while (Date.now() - stableSince < 6_000 && Date.now() < deadline) {
    await page.waitForTimeout(1_000);
    const next = await daily(page);
    if (key(next) !== key(last)) {
      stableSince = Date.now();
    }
    last = next;
  }
  return last;
}

/** The main page shows the server metrics (R2): spending, month end, available and the daily limit. */
async function expectMainPage(page: Page, model: DailyFinanceDto): Promise<void> {
  await page.goto('/dashboard');
  await expect(page.getByRole('heading', { level: 1, name: 'Главная' })).toBeVisible();
  const metric = (key: string) => page.locator(`[data-metric="${key}"] dd`);
  await expectAmount(metric('spent-today'), num(model.spending.today));
  await expectAmount(metric('spent-month'), num(model.spending.month));
  await expectAmount(metric('free-end'), num(model.freeEnd));
  await expectAmount(metric('available'), num(model.availableToMonthEnd));
  if (model.dailyLimit.amount) {
    await expectAmount(page.locator('[data-metric="daily-limit"] .daily__limit-value'), num(model.dailyLimit.amount));
  }
}

/** Free balance, total, today's spending and the month end moved by exactly these deltas. */
function expectDelta(after: DailyFinanceDto, before: DailyFinanceDto, delta: { free: number; total: number; today: number; freeEnd: number }, step: string): void {
  expect(num(after.balances.free) - num(before.balances.free), `${step}: free`).toBeCloseTo(delta.free, 2);
  expect(num(after.balances.total) - num(before.balances.total), `${step}: total`).toBeCloseTo(delta.total, 2);
  expect(num(after.spending.today) - num(before.spending.today), `${step}: spent today`).toBeCloseTo(delta.today, 2);
  expect(num(after.freeEnd) - num(before.freeEnd), `${step}: free at the month end`).toBeCloseTo(delta.freeEnd, 2);
}

function addMonths(month: string, count: number): string {
  const [year, number] = month.split('-').map(Number);
  const index = year * 12 + (number - 1) + count;
  return `${Math.floor(index / 12)}-${String((index % 12) + 1).padStart(2, '0')}`;
}

function lastDay(month: string): string {
  const [year, number] = month.split('-').map(Number);
  return `${month}-${String(new Date(Date.UTC(year, number, 0)).getUTCDate()).padStart(2, '0')}`;
}

test.beforeEach(async ({ page }) => {
  await login(page);
});

test('доход → расход → дневной лимит → цель/долг → годовой план → факт/отмена → пересчёт без двойного учёта', async ({ page }) => {
  test.setTimeout(240_000);
  const stamp = Date.now();
  await ensureCurrency(page, 'USD');
  const currencies = await apiRequest<{ data: { id: string; code: string }[] }>(page, 'GET', '/currencies?limit=100');
  const usd = currencies.body!.data.find((c) => c.code === 'USD')!.id;
  const incomeTypeId = await ensureOperationType(page, 'E2E R6 зарплата', 'Доход');
  const expenseType = 'E2E R6 продукты';
  await ensureOperationType(page, expenseType, 'Расход');
  const rentTypeId = await ensureOperationType(page, 'E2E R6 аренда', 'Расход');
  const { body: settings } = await apiRequest<{ businessDate: string }>(page, 'GET', '/settings');
  const today = settings!.businessDate;
  const month = today.slice(0, 7);

  const walletsBefore = await apiRequest<{ data: WalletDto[] }>(page, 'GET', '/wallets?limit=100');
  const previousPrimary = walletsBefore.body!.data.find((w) => w.isPrimary)?.id ?? null;
  const previousActive = (await apiRequest<SavedPlanDto[]>(page, 'GET', '/financial-plans')).body!.find((p) => p.status === 'Active');
  expect(previousActive, 'an active plan of another scenario would be archived by this one').toBeUndefined();

  const walletType = await apiRequest<{ id: string }>(page, 'POST', '/wallet-types', { name: `E2E R6 тип ${stamp}` });
  const created = await apiRequest<{ id: string }>(page, 'POST', '/wallets', {
    name: `E2E R6 кошелёк ${stamp}`,
    walletTypeId: walletType.body!.id,
    currencyCode: 'USD',
    initialBalanceAmount: 1000,
    accountingStartDate: today,
  });
  expect(created.status).toBe(201);
  const walletId = created.body!.id;
  const operations: string[] = [];
  const funds: string[] = [];
  let plannedId: string | null = null;
  let planId: string | null = null;

  try {
    expect((await apiRequest(page, 'POST', `/wallets/${walletId}/set-primary`)).status).toBeLessThan(300);
    const wallet = (await apiRequest<WalletDto>(page, 'GET', `/wallets/${walletId}`)).body!;
    const accountId = wallet.accounts.find((a) => a.currencyId === usd)!.id;
    const d0 = await settledDaily(page);
    expect(d0.currencyId).toBe(usd);

    // ---- 1. Доход 2000 сегодня: деньги и свободные +2000, траты те же ----
    const income = await apiRequest<{ id: string }>(page, 'POST', '/operations', {
      walletId,
      operationTypeId: incomeTypeId,
      amount: '2000',
      operationDate: today,
      currencyId: usd,
    });
    expect(income.status).toBe(201);
    operations.push(income.body!.id);
    const d1 = await daily(page);
    expectDelta(d1, d0, { free: 2000, total: 2000, today: 0, freeEnd: 2000 }, 'income');
    if (d1.dailyLimit.amount) {
      expect(num(d1.dailyLimit.amount)).toBeGreaterThan(0);
    } else {
      // Data of other scenarios in another currency without a rate (a stand without Frankfurter): no limit, «неполно».
      expect(d1.dailyLimit.coverage.status).toBe('Partial');
    }

    // ---- 2. Расход 40 быстрой формой главной: без плана, сегодня, основной кошелёк ----
    await page.goto('/dashboard');
    const quick = page.locator('app-dashboard-quick-entry');
    await quick.locator('input[name="quick-amount"]').fill('40');
    await chooseOperationType(quick, expenseType);
    const [response] = await Promise.all([
      page.waitForResponse((res) => res.request().method() === 'POST' && new URL(res.url()).pathname === '/api/v1/operations'),
      quick.getByRole('button', { name: 'Добавить расход' }).click(),
    ]);
    expect(response.status()).toBe(201);
    const expense = (await response.json()) as { id: string; walletId: string; operationDate: string };
    operations.push(expense.id);
    expect(expense.walletId).toBe(walletId);
    expect(expense.operationDate).toBe(today);
    const d2 = await daily(page);
    expectDelta(d2, d1, { free: -40, total: -40, today: 40, freeEnd: -40 }, 'quick expense');

    // ---- 3. Дневной лимит и показатели главной = сервер ----
    await expectMainPage(page, d2);

    // ---- 4. Цель (резерв 300) и долг (фонд с кредитором, резерв 100): деньги те же, свободные −400 ----
    for (const [name, creditorName, reserve] of [
      [`E2E R6 цель ${stamp}`, null, '300'],
      [`E2E R6 долг ${stamp}`, 'Друг', '100'],
    ] as const) {
      const fund = await apiRequest<{ id: string }>(page, 'POST', '/funds', { name, targetAmount: '500', currencyId: usd, creditorName });
      expect(fund.status).toBe(201);
      funds.push(fund.body!.id);
      expect((await apiRequest(page, 'POST', `/funds/${fund.body!.id}/reserve`, { accountId, amount: reserve })).status).toBe(200);
    }
    const d4 = await daily(page);
    expectDelta(d4, d2, { free: -400, total: 0, today: 0, freeEnd: -400 }, 'goal and debt reserves');
    await page.goto('/funds');
    await expect(page.getByText(`E2E R6 цель ${stamp}`).first()).toBeVisible();
    await expect(page.getByText(`E2E R6 долг ${stamp}`).first()).toBeVisible();
    await expect(page.getByRole('navigation', { name: 'Разделы приложения' }).filter({ visible: true }).first().locator('a[aria-current="page"]')).toHaveAttribute(
      'title',
      'Цели и обязательства',
    );

    // ---- 5. Плановая аренда 200 сегодня (ещё не оплачена) и годовой план на 12 месяцев ----
    const planned = await apiRequest<{ id: string }>(page, 'POST', '/planned-transactions', {
      operationTypeId: rentTypeId,
      amount: '200',
      currencyId: usd,
      walletId,
      description: `E2E R6 аренда ${stamp}`,
      startDate: today,
      recurrence: null,
    });
    expect(planned.status, JSON.stringify(planned.body)).toBe(201);
    plannedId = planned.body!.id;
    const d5 = await daily(page);
    expectDelta(d5, d4, { free: 0, total: 0, today: 0, freeEnd: -200 }, 'planned rent');

    const plan = await apiRequest<SavedPlanDto>(page, 'POST', '/financial-plans', {
      name: `E2E R6 год ${stamp}`,
      from: `${month}-01`,
      to: lastDay(addMonths(month, 11)),
      currencyId: usd,
    });
    expect(plan.status).toBe(201);
    planId = plan.body!.id;
    const activated = await apiRequest<SavedPlanDto>(page, 'POST', `/financial-plans/${planId}/activate`, { version: plan.body!.version });
    expect(activated.status).toBe(200);

    const reconcile = async (model: DailyFinanceDto, step: string) => {
      const matrix = await apiRequest<MatrixDto>(page, 'GET', `/reporting/financial-plans/${planId}/matrix`);
      expect(matrix.status).toBe(200);
      expect(matrix.body!.months, step).toHaveLength(12);
      expect(matrix.body!.mainPage.status, step).toBe('Comparable');
      expect(matrix.body!.mainPage.matches, step).toBe(true);
      expect(Number(matrix.body!.mainPage.matrixFreeEnd), step).toBeCloseTo(num(model.freeEnd), 2);
    };
    const d6 = await daily(page);
    await reconcile(d6, 'active plan');
    await page.goto(`/planning/saved/${planId}`);
    await expect(page.getByRole('heading', { level: 1, name: `E2E R6 год ${stamp}` })).toBeVisible();
    await expect(page.getByText('Совпадает').first()).toBeVisible();

    // ---- 6. Факт: аренда оплачена исполнением плана — сегодняшние траты +200, конец месяца не меняется ----
    const executed = await apiRequest<{ operationId: string }>(page, 'POST', `/planned-transactions/${plannedId}/occurrences/${today}/execute`, {});
    expect(executed.status).toBe(201);
    const rentOperation = executed.body!.operationId;
    operations.push(rentOperation);
    const d7 = await daily(page);
    expectDelta(d7, d6, { free: -200, total: -200, today: 200, freeEnd: 0 }, 'fact of the planned rent');
    await reconcile(d7, 'after the fact');
    await expectMainPage(page, d7);

    // ---- 7. Отмена: операция удалена — план снова ожидается, всё как до факта ----
    expect((await apiRequest(page, 'DELETE', `/operations/${rentOperation}`)).status).toBe(204);
    operations.splice(operations.indexOf(rentOperation), 1);
    const d8 = await daily(page);
    expectDelta(d8, d6, { free: 0, total: 0, today: 0, freeEnd: 0 }, 'cancelled fact');
    await reconcile(d8, 'after the cancel');
    await expectMainPage(page, d8);
  } finally {
    if (planId) {
      const current = (await apiRequest<SavedPlanDto[]>(page, 'GET', '/financial-plans')).body!.find((p) => p.id === planId);
      let version = current?.version ?? 0;
      if (current?.status === 'Active') {
        version = (await apiRequest<SavedPlanDto>(page, 'POST', `/financial-plans/${planId}/archive`, { version })).body?.version ?? version;
      }
      await apiRequest(page, 'DELETE', `/financial-plans/${planId}?version=${version}`);
    }
    if (plannedId) {
      await apiRequest(page, 'DELETE', `/planned-transactions/${plannedId}`);
    }
    for (const fund of funds) {
      await apiRequest(page, 'POST', `/funds/${fund}/close`, {});
    }
    for (const operation of operations) {
      await apiRequest(page, 'DELETE', `/operations/${operation}`);
    }
    if (previousPrimary) {
      await apiRequest(page, 'POST', `/wallets/${previousPrimary}/set-primary`);
    }
    await apiRequest(page, 'POST', `/wallets/${walletId}/archive`);
  }
});
