import { mkdirSync, readFileSync } from 'node:fs';
import path from 'node:path';
import type { Locator, Page, Route } from '@playwright/test';
import {
  test,
  expect,
  login,
  addPlanEveryday,
  apiRequest,
  archiveOpenPlansOverlapping,
  chooseOperationType,
  chooseOption,
  createOperation,
  dateField,
  ensureOperationType,
  linkPlanSource,
  removePlansNamed,
  resetBusinessNow,
  setBusinessNow,
} from './fixtures';

/**
 * Issue #116 (S5, ADR-0025 §1/§4–§5, review S5 №1/№5/№6/№7/№13): the editor and «План/факт» of a saved plan on the real API
 * with a controllable business date (`setBusinessNow`, ADR-0020 §1 — the API must run in Development with
 * `E2E__ControllableClock=true`, e2e/README.md). The file runs serially: the clock is one for the whole stand.
 *
 * а) 2026-12-20 — filling the empty plan of 2027: «+ Доход» creates the salary 5000 through its own form and adds it in a
 *    second command (the add answers 409 — the header shows an error, not «Сохранение…» — then times out; «Повторить
 *    добавление» re-sends only the add); rent 750, loan 500, a fund linked (#139: a fund link has no planned amount of its own); limits Продукты 400,
 *    Развлечения 200 → January 1850 / 3150. June: Продукты 500 (the template column stays 400, the other 11 months 400 without an
 *    override), a trip 800 of June only → 2750 / 2250; «Вернуть к шаблону» → 2650 / 2350; Развлечения excluded in June → 2450 / 2550.
 *    A plan over 2027-03 answers 409 with the name and months of this plan.
 * б) 2027-06-15 — an expense Продукты 130 through the operation form of the app (today); a taxi expense of a type that is not
 *    in the plan («Вне плана»). «План/факт» June: «Факт на сегодня», no baseline; July (future): no fact deviation, a
 *    forecast; May (closed): read-only in the editor, the fund link without a planned amount and without a fact (#139).
 * в) Продукты of June → 450 through the cell: the deviation of June recomputed (equal to GET …/matrix); the previous history
 *    record has the previous limit; a reload keeps the mode, the month and the value.
 * г) The answer of a create is lost (`route.fetch()` then `abort('timedout')`): the created record is found in «Связать» and
 *    linked, one POST.
 * д) Another plan opened while the add of a created record is held: the other plan has no link, the record exists.
 * е) A category limit (#143): the budget of June limits the category by 100 through the API; the category is linked in the editor
 *    with the plan's own 300 — every month plans 300, the budget of June stays 100; the June cell → 250 only in June (the budget
 *    is not written), July (no budget) is edited the same way, «Вернуть к шаблону» puts June back to 300.
 * ж) Old links: `?tab=matrix` → «План/факт», `?revision=N` → the history with the record N.
 * Screenshots of every theme at 1440 and 390 px: the editor and «План/факт»; the drawer «Добавить статью» (create, link) and the
 * cell dialog — every theme at 1440, two themes at 390; the closed month and the history — three themes at 1440
 * (`E2E_SCREENSHOTS_DIR`, default `e2e/screenshots/issue116`). Everything created is removed at the end.
 */

test.describe.configure({ mode: 'serial' });

interface ThemeMeta {
  readonly id: string;
}

const catalog = JSON.parse(readFileSync(path.join(__dirname, '../src/app/themes/themes.json'), 'utf8')) as {
  storageKey: string;
  themes: ThemeMeta[];
};

interface SavedPlanEntryDto {
  kind: string;
  sourceId: string;
  name: string | null;
  amount: string | null;
}

interface SavedPlanDto {
  id: string;
  name: string;
  status: 'Open' | 'Archived';
  version: number;
  latestRevision: number;
  template: SavedPlanEntryDto[];
}

interface RevisionDto {
  number: number;
  parameters: { months: { month: string; entries: SavedPlanEntryDto[] }[] };
}

interface AmountsDto {
  planned: string | null;
  actual: string | null;
  deviation: string | null;
  forecast: string | null;
  unavailable: Record<string, string | null>;
}

interface MatrixItemDto {
  kind: string;
  sourceId: string;
  hasOverride: boolean;
  excluded: boolean;
  amounts: AmountsDto;
}

interface MatrixMonthDto {
  month: string;
  timeframe: 'Past' | 'Current' | 'Future';
  effectiveAssigned: string | null;
  unallocated: string | null;
  items: MatrixItemDto[];
  offPlan: { income: { amounts: AmountsDto }; expense: { amounts: AmountsDto } };
}

interface MatrixDto {
  rows: { kind: string; sourceId: string; template: { state: string; amount: string | null } }[];
  months: MatrixMonthDto[];
}

type Amount = string | { amount: string } | null;

interface DailyFinanceDto {
  asOf: string;
  currencyId: string;
  freeEnd: Amount;
}

interface BudgetDto {
  id: string;
  month: string;
  currencyId: string;
  limits: { expenseCategoryId: string; limit: string }[];
}

const PLAN_PREFIX = 'E2E Редактор';
const SCREENSHOTS = process.env['E2E_SCREENSHOTS_DIR'] ?? path.join(__dirname, 'screenshots/issue116');
const FILLING_NOW = '2026-12-20T09:00:00Z';
const JUNE_NOW = '2027-06-15T09:00:00Z';
const TODAY = '2027-06-15';

function shown(amount: string): string {
  const negative = amount.startsWith('-');
  const [integer, fraction = ''] = (negative ? amount.slice(1) : amount).split('.');
  const decimals = fraction ? `.${fraction.slice(0, 2)}` : '';
  return `${negative ? '-' : ''}${integer.replace(/\B(?=(\d{3})+(?!\d))/g, ' ')}${decimals}`;
}

function normalized(text: string | null): string {
  return (text ?? '').replace(/\s+/g, ' ').trim();
}

async function expectKpi(page: Page, kpi: string, amount: string): Promise<void> {
  await expect.poll(async () => normalized(await page.locator(`[data-kpi="${kpi}"] dd`).textContent())).toBe(shown(amount));
}

async function expectText(locator: Locator, text: string): Promise<void> {
  await expect.poll(async () => normalized(await locator.textContent())).toContain(text);
}

async function matrix(page: Page, id: string): Promise<MatrixDto> {
  const result = await apiRequest<MatrixDto>(page, 'GET', `/reporting/financial-plans/${id}/matrix`);
  expect(result.status).toBe(200);
  return result.body!;
}

async function monthOf(page: Page, id: string, month: string): Promise<MatrixMonthDto> {
  return (await matrix(page, id)).months.find((m) => m.month === month)!;
}

async function itemOf(page: Page, id: string, month: string, sourceId: string): Promise<MatrixItemDto> {
  return (await monthOf(page, id, month)).items.find((i) => i.sourceId === sourceId)!;
}

async function planOf(page: Page, id: string): Promise<SavedPlanDto> {
  const result = await apiRequest<SavedPlanDto>(page, 'GET', `/financial-plans/${id}`);
  expect(result.status).toBe(200);
  return result.body!;
}

async function expectNoHorizontalOverflow(page: Page, where: string): Promise<void> {
  const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
  expect(overflow, `horizontal overflow on ${where}`).toBeLessThanOrEqual(0);
}

/** The entry drawer of the editor. */
function entryDialog(page: Page): Locator {
  return page.locator('[data-entry-dialog]');
}

function editorCell(page: Page, sourceId: string, month: string): Locator {
  return page.locator(`[data-editor] [data-row][data-source="${sourceId}"] [data-cell="${month}"]`);
}

async function selectMonth(page: Page, month: string): Promise<void> {
  await page.locator(`[data-month-head="${month}"] button`).click();
  await expect(page.locator('[data-kpis]')).toHaveAttribute('data-month', month);
}

async function addEveryday(page: Page, name: string, amount: string, typeName: string, month?: string): Promise<void> {
  await addPlanEveryday(page, { name, amount, typeName, month });
}

async function linkExisting(page: Page, group: string, kind: string | null, search: string, id: string, limit?: string): Promise<void> {
  await linkPlanSource(page, { group, kind: kind ?? undefined, search, id, limit });
}

async function cellDialog(page: Page, sourceId: string, month: string): Promise<Locator> {
  await editorCell(page, sourceId, month).locator('button').click();
  const dialog = page.locator('[data-item-dialog]');
  await expect(dialog).toBeVisible();
  return dialog;
}

async function openEditor(page: Page, planId: string, month: string): Promise<void> {
  await page.goto(`/planning/saved/${planId}?tab=editor&month=${month}`);
  await expect(page.locator('[data-tab="editor"]')).toHaveAttribute('aria-selected', 'true');
  await expect(page.locator('[data-kpis]')).toHaveAttribute('data-month', month);
}

async function openPlanFact(page: Page, planId: string, month: string): Promise<Locator> {
  await page.goto(`/planning/saved/${planId}?tab=plan-fact&month=${month}`);
  await expect(page.locator('[data-tab="plan-fact"]')).toHaveAttribute('aria-selected', 'true');
  const drill = page.locator(`[data-drilldown][data-month="${month}"]`);
  await expect(drill).toBeVisible();
  return drill;
}

/** Fills the planning form of the drawer: an expense of `typeName`, one occurrence on `date`. */
async function fillPlanned(dialog: Locator, typeName: string, amount: string, description: string, date: string): Promise<void> {
  const planForm = dialog.locator('app-plan-form');
  await chooseOperationType(planForm, typeName);
  await planForm.locator('input[formcontrolname="amount"]').fill(amount);
  await planForm.locator('input[formcontrolname="description"]').fill(description);
  await dateField(planForm, 'startDate').fill(date);
}

/** Removes what an interrupted run left: the operations of a type of this spec dated in 2027. */
async function removeOperationsOfType(page: Page, typeId: string): Promise<void> {
  const list = await apiRequest<{ data: { id: string; isDeleted: boolean }[] }>(page, 'GET', `/operations?operationTypeId=${typeId}&dateFrom=2027-01-01&dateTo=2027-12-31&limit=100`);
  for (const operation of list.body!.data.filter((o) => !o.isDeleted)) {
    await apiRequest(page, 'DELETE', `/operations/${operation.id}`);
  }
}

async function closeDialog(page: Page, dialog: Locator): Promise<void> {
  await page.keyboard.press('Escape');
  await expect(dialog).toBeHidden();
}

test.use({ actionTimeout: 15_000 });

test.beforeEach(async ({ page }) => {
  await login(page);
});

test('#116: план 2027 — заполнение в декабре, июнь с фактом, закрытый май, лимит бюджета, история, неизвестный исход, все темы', async ({ page }) => {
  test.setTimeout(900_000);
  const stamp = Date.now();
  const incomeType = 'E2E Редактор зарплата';
  const rentType = 'E2E Редактор аренда';
  const foodType = 'E2E Редактор продукты';
  const funType = 'E2E Редактор развлечения';
  const tripType = 'E2E Редактор поездка';
  const taxiType = 'E2E Редактор такси';

  const created: { planned: string[]; loans: string[]; funds: string[]; operations: string[]; budgets: string[]; limits: { budgetId: string; categoryId: string }[]; categories: string[] } = {
    planned: [],
    loans: [],
    funds: [],
    operations: [],
    budgets: [],
    limits: [],
    categories: [],
  };
  try {
    await setBusinessNow(page, FILLING_NOW);
    await removePlansNamed(page, PLAN_PREFIX);
    await ensureOperationType(page, incomeType, 'Доход');
    const rentTypeId = await ensureOperationType(page, rentType, 'Расход');
    const foodTypeId = await ensureOperationType(page, foodType, 'Расход');
    await ensureOperationType(page, funType, 'Расход');
    await ensureOperationType(page, tripType, 'Расход');
    const taxiTypeId = await ensureOperationType(page, taxiType, 'Расход');

    const daily = await apiRequest<DailyFinanceDto>(page, 'GET', '/reporting/daily-finance');
    expect(daily.status, 'the e2e user needs a primary wallet').toBe(200);
    expect(daily.body!.asOf, 'the business date follows the controllable clock').toBe('2026-12-20');
    const { currencyId } = daily.body!;
    const currencies = await apiRequest<{ data: { id: string; code: string }[] }>(page, 'GET', '/currencies?limit=100');
    const code = currencies.body!.data.find((c) => c.id === currencyId)!.code;
    const wallets = await apiRequest<{ data: { id: string; name: string; isPrimary: boolean }[] }>(page, 'GET', '/wallets?limit=100');
    const primary = wallets.body!.data.find((w) => w.isPrimary)!;

    await archiveOpenPlansOverlapping(page, '2027-01-01', '2028-12-31');

    // ================= а) 2026-12-20: filling the empty plan of 2027 =================
    const rentName = `E2E Редактор аренда ${stamp}`;
    const rent = await apiRequest<{ id: string }>(page, 'POST', '/planned-transactions', {
      operationTypeId: rentTypeId,
      amount: '750',
      currencyId,
      walletId: primary.id,
      description: rentName,
      startDate: '2027-01-05',
      recurrence: { frequency: 'Monthly', interval: 1 },
    });
    expect(rent.status, JSON.stringify(rent.body)).toBe(201);
    created.planned.push(rent.body!.id);

    const loanName = `E2E Редактор кредит ${stamp}`;
    // #121: the loan is created with its schedule from the monthly payment and the term (12 × 500 from 20 Jan 2027).
    const loan = await apiRequest<{ id: string }>(page, 'POST', '/loans', {
      creditorName: `E2E Редактор банк ${stamp}`,
      name: loanName,
      currencyId,
      monthlyPaymentAmount: '500',
      firstPaymentDate: '2027-01-20',
      numberOfPayments: 12,
    });
    expect(loan.status, JSON.stringify(loan.body)).toBe(201);
    created.loans.push(loan.body!.id);

    const fundName = `E2E Редактор отпуск ${stamp}`;
    const fund = await apiRequest<{ id: string }>(page, 'POST', '/funds', {
      name: fundName,
      targetAmount: '100000',
      currencyId,
      priority: 0,
      kind: 'Goal',
    });
    expect(fund.status, JSON.stringify(fund.body)).toBe(201);
    created.funds.push(fund.body!.id);
    const fundId = fund.body!.id;

    // «Новый план» of 2027: empty → the editor
    const name = `${PLAN_PREFIX} 2027 ${stamp}`;
    await page.goto('/planning/saved');
    await page.getByRole('button', { name: 'Новый план' }).click();
    const createDialog = page.getByRole('dialog', { name: 'Новый финансовый план' });
    await createDialog.locator('input[formcontrolname="name"]').fill(name);
    await createDialog.locator('input[formcontrolname="fromMonth"]').fill('2027-01');
    await createDialog.locator('input[formcontrolname="toMonth"]').fill('2027-12');
    await chooseOption(createDialog, 'currencyId', code);
    await createDialog.getByRole('button', { name: 'Создать' }).click();
    await expect(page).toHaveURL(/\/planning\/saved\/[0-9a-f-]+\?tab=editor$/);
    const planId = new URL(page.url()).pathname.split('/').at(-1)!;
    await expect(page.locator('[data-tab="editor"]')).toHaveAttribute('aria-selected', 'true');
    await expect(page.locator('[data-empty-start]')).toBeVisible();
    await expect(page.getByRole('button', { name: /Активировать|Утвердить/ })).toHaveCount(0);

    // Salary 5000: created through its own form, added by a second command; the add fails twice, only it is retried
    let creates = 0;
    const countCreates = (request: { method(): string; url(): string }): void => {
      if (request.method() === 'POST' && new URL(request.url()).pathname === '/api/v1/planned-transactions') {
        creates += 1;
      }
    };
    page.on('request', countCreates);
    let failures = 0;
    await page.route(`**/api/v1/financial-plans/${planId}/template`, async (route) => {
      if (route.request().method() !== 'PUT' || failures >= 2) {
        return route.continue();
      }
      failures += 1;
      if (failures === 1) {
        return route.fulfill({
          status: 409,
          contentType: 'application/problem+json',
          body: JSON.stringify({ type: 'https://lupexwallet/errors/concurrency-conflict', title: 'Conflict', status: 409, detail: 'Версия плана устарела' }),
        });
      }
      return route.abort('timedout');
    });
    await page.locator('[data-editor] [data-add="Income"]').first().click();
    const dialog = entryDialog(page);
    await expect(dialog).toBeVisible();
    const planForm = dialog.locator('app-plan-form');
    await chooseOperationType(planForm, incomeType);
    // The currency of the plan is preset.
    await expect(planForm.locator('app-select[formcontrolname="currencyId"]').getByRole('combobox')).toContainText(code);
    await planForm.locator('input[formcontrolname="amount"]').fill('5000');
    const salaryName = `E2E Редактор зарплата ${stamp}`;
    await planForm.locator('input[formcontrolname="description"]').fill(salaryName);
    await dateField(planForm, 'startDate').fill('2027-01-10');
    await planForm.getByText('Повторять').click();
    await planForm.getByRole('button', { name: 'Создать', exact: true }).click();
    await expect(dialog.locator('[data-attach-failed]')).toHaveText('Запись создана, не добавлена в план');
    // №7: after the 409 the header shows the error of the step, not «Сохранение…».
    await expect(page.locator('[data-save-state]')).toHaveAttribute('data-save-state', 'error');
    await dialog.locator('[data-retry-attach] button').click();
    await expect(dialog.locator('[data-attach-failed]')).toBeVisible();
    await expect.poll(() => failures).toBe(2);
    await expect(page.locator('[data-save-state]')).not.toHaveAttribute('data-save-state', 'saving');
    await dialog.locator('[data-retry-attach] button').click();
    await expect(dialog).toBeHidden();
    expect(creates, 'the salary is created once; the retries re-send only the add').toBe(1);
    await page.unroute(`**/api/v1/financial-plans/${planId}/template`);
    const salaryId = (await planOf(page, planId)).template.find((entry) => entry.kind === 'PlannedTransaction')!.sourceId;
    created.planned.push(salaryId);
    await expect(page.locator(`[data-editor] [data-row][data-source="${salaryId}"]`)).toContainText(salaryName);
    await expect(page.locator('[data-tab="editor"]')).toHaveAttribute('aria-selected', 'true');

    // Rent 750 (an existing record), loan 500, the fund (#139: no planned amount of its own)
    await linkExisting(page, 'Payments', null, rentName, rent.body!.id);
    await linkExisting(page, 'Payments', 'Loan', loanName, loan.body!.id);
    await linkExisting(page, 'Goals', 'Fund', fundName, fundId);

    // Limits Продукты 400, Развлечения 200
    await addEveryday(page, 'Продукты', '400', foodType);
    await addEveryday(page, 'Развлечения', '200', funType);
    await expect(page.locator('[data-save-state="saved"]')).toBeVisible();

    await selectMonth(page, '2027-01');
    const january = await monthOf(page, planId, '2027-01');
    expect([january.effectiveAssigned, january.unallocated].map(Number)).toEqual([1850, 3150]);
    await expectKpi(page, 'income', '5000');
    await expectKpi(page, 'assigned', '1850');
    await expectKpi(page, 'unallocated', '3150');

    const foodRow = page.locator('[data-editor] [data-row][data-kind="Everyday"]', { hasText: 'Продукты' });
    const foodId = (await foodRow.getAttribute('data-source'))!;
    const funId = (await page.locator('[data-editor] [data-row][data-kind="Everyday"]', { hasText: 'Развлечения' }).getAttribute('data-source'))!;

    // June: Продукты 500 and a trip 800 of June only → 2750 / 2250
    let item = await cellDialog(page, foodId, '2027-06');
    await item.locator('[data-amount-input]').fill('500');
    await item.getByRole('button', { name: 'Сохранить' }).click();
    await expect(item).toBeHidden();
    const juneFood = editorCell(page, foodId, '2027-06');
    await expect(juneFood).toHaveAttribute('data-override', 'true');
    await expect(juneFood.getByRole('button')).toHaveAccessibleName(/изменено в месяце/);
    // №1: the template column ignores the change of one month; the other 11 months keep 400 without an override.
    const afterJune = await matrix(page, planId);
    const foodTemplate = afterJune.rows.find((r) => r.sourceId === foodId)!.template;
    expect(foodTemplate.state).toBe('Amount');
    expect(Number(foodTemplate.amount)).toBe(400);
    await expectText(foodRow.locator('[data-template-cell]'), shown(foodTemplate.amount!));
    const others = afterJune.months.filter((m) => m.month !== '2027-06').map((m) => m.items.find((i) => i.sourceId === foodId)!);
    expect(others).toHaveLength(11);
    for (const other of others) {
      expect(Number(other.amounts.planned)).toBe(400);
      expect(other.hasOverride).toBe(false);
    }
    expect(Number(afterJune.months.find((m) => m.month === '2027-06')!.items.find((i) => i.sourceId === foodId)!.amounts.planned)).toBe(500);

    await addEveryday(page, 'Поездка', '800', tripType, '2027-06');
    await selectMonth(page, '2027-06');
    await expectKpi(page, 'assigned', '2750');
    await expectKpi(page, 'unallocated', '2250');
    expect(Number((await monthOf(page, planId, '2027-06')).unallocated)).toBe(2250);
    expect(Number((await monthOf(page, planId, '2027-07')).unallocated)).toBe(3150);

    // Back to the template → 2650 / 2350; Развлечения excluded in June → 2450 / 2550
    item = await cellDialog(page, foodId, '2027-06');
    await item.locator('[data-item-reset] button').click();
    await expect(item).toBeHidden();
    await expect(juneFood).not.toHaveAttribute('data-override', 'true');
    await expectKpi(page, 'assigned', '2650');
    await expectKpi(page, 'unallocated', '2350');
    item = await cellDialog(page, funId, '2027-06');
    await item.locator('[data-item-exclude] button').click();
    await expect(item).toBeHidden();
    await expect(editorCell(page, funId, '2027-06')).toHaveAttribute('data-excluded', 'true');
    await expectKpi(page, 'assigned', '2450');
    await expectKpi(page, 'unallocated', '2550');
    const june = await monthOf(page, planId, '2027-06');
    expect([june.effectiveAssigned, june.unallocated].map(Number)).toEqual([2450, 2550]);

    // 409: another plan over March 2027 names this plan and the months, with a link
    await page.goto('/planning/saved');
    await page.getByRole('button', { name: 'Новый план' }).click();
    await createDialog.locator('input[formcontrolname="name"]').fill(`${PLAN_PREFIX} пересечение ${stamp}`);
    await createDialog.locator('input[formcontrolname="fromMonth"]').fill('2027-03');
    await createDialog.locator('input[formcontrolname="toMonth"]').fill('2027-04');
    await chooseOption(createDialog, 'currencyId', code);
    await createDialog.getByRole('button', { name: 'Создать' }).click();
    const overlap = createDialog.locator('[data-overlap]');
    await expect(overlap).toContainText(`«${name}»`);
    await expect(overlap).toContainText('март 2027');
    await expect(overlap).toContainText('апрель 2027');
    await expect(overlap.locator('[data-overlap-open]')).toHaveAttribute('href', `/planning/saved/${planId}`);
    await createDialog.getByRole('button', { name: 'Отмена' }).click();

    // ================= б) 2027-06-15: the fact of June, the future July, the closed May =================
    await setBusinessNow(page, JUNE_NOW);
    const juneDaily = await apiRequest<DailyFinanceDto>(page, 'GET', '/reporting/daily-finance');
    expect(juneDaily.body!.asOf).toBe(TODAY);
    await removeOperationsOfType(page, foodTypeId);
    await removeOperationsOfType(page, taxiTypeId);

    // An expense Продукты 130 through the operation form of the app, dated today.
    await createOperation(page, { walletName: primary.name, typeName: foodType, amount: '130' });
    const foodOps = await apiRequest<{ data: { id: string; isDeleted: boolean; operationDate: string }[] }>(
      page,
      'GET',
      `/operations?operationTypeId=${foodTypeId}&dateFrom=${TODAY}&dateTo=${TODAY}&limit=100`,
    );
    expect(foodOps.status).toBe(200);
    const formExpenses = foodOps.body!.data.filter((o) => !o.isDeleted);
    expect(formExpenses, 'the expense of the form is dated today (the business date)').toHaveLength(1);
    created.operations.push(formExpenses[0].id);
    // An expense of a type that is not in the plan → «Вне плана».
    const taxi = await apiRequest<{ id: string }>(page, 'POST', '/operations', {
      walletId: primary.id,
      operationTypeId: taxiTypeId,
      amount: '70',
      operationDate: TODAY,
      currencyId,
    });
    expect(taxi.status, JSON.stringify(taxi.body)).toBe(201);
    created.operations.push(taxi.body!.id);

    // «План/факт» June: «Факт на сегодня», the deviation without a baseline, «Вне плана».
    let drill = await openPlanFact(page, planId, '2027-06');
    await expect(drill.locator('[data-timeframe]')).toHaveAttribute('data-value', 'Current');
    await expect(drill.locator('thead')).toContainText('Факт на сегодня');
    const juneModel = await monthOf(page, planId, '2027-06');
    expect(juneModel.timeframe).toBe('Current');
    const juneFoodBefore = juneModel.items.find((i) => i.sourceId === foodId)!;
    expect([juneFoodBefore.amounts.planned, juneFoodBefore.amounts.actual].map(Number)).toEqual([400, 130]);
    expect(juneFoodBefore.amounts.deviation).not.toBeNull();
    const foodLine = drill.locator(`tr[data-item="${foodId}"]`);
    await expectText(foodLine.locator('[data-cell="actual"]'), shown(juneFoodBefore.amounts.actual!));
    await expectText(foodLine.locator('[data-cell="deviation"]'), shown(juneFoodBefore.amounts.deviation!));
    const offPlan = juneModel.offPlan.expense.amounts;
    expect(Number(offPlan.actual)).toBeGreaterThanOrEqual(70);
    await expectText(drill.locator('[data-detail-off-plan="expense"] [data-cell="actual"]'), shown(offPlan.actual!));
    await drill.locator('[data-detail-off-plan="expense"] button.row-name').click();
    await expect(drill.locator('[data-detail-off-plan="expense"] [data-details] li', { hasText: `Исполнено · ${TODAY}` }).locator('.details__amount')).toHaveText(/^70(\.00)?$/);
    await expect(page.getByText(/Сравнить с|Сэкономлено/)).toHaveCount(0);
    await expect(page.locator('[data-baseline-select]')).toHaveCount(0);

    // July (future): no fact deviation, a forecast.
    const julyFood = await itemOf(page, planId, '2027-07', foodId);
    expect(julyFood.amounts.deviation).toBeNull();
    expect(julyFood.amounts.unavailable['deviation']).toBe('FutureMonth');
    expect(Number(julyFood.amounts.forecast)).toBe(400);
    drill = await openPlanFact(page, planId, '2027-07');
    await expect(drill.locator('[data-timeframe]')).toHaveAttribute('data-value', 'Future');
    const julyLine = drill.locator(`tr[data-item="${foodId}"]`);
    await expectText(julyLine.locator('[data-cell="deviation"]'), '—');
    await expect(julyLine.locator('[data-cell="deviation"] .cell-note')).toHaveText('будущий месяц');
    await expectText(julyLine.locator('[data-cell="forecast"]'), shown(julyFood.amounts.forecast!));

    // May (closed): the fund link has no planned amount of its own (#139) and no reserve movement — no fact.
    const mayFund = await itemOf(page, planId, '2027-05', fundId);
    expect(mayFund.amounts.planned).toBeNull();
    expect(Number(mayFund.amounts.actual)).toBe(0);
    drill = await openPlanFact(page, planId, '2027-05');
    await expect(drill.locator('[data-timeframe]')).toHaveAttribute('data-value', 'Past');
    const fundLine = drill.locator(`tr[data-item="${fundId}"]`);
    await expectText(fundLine.locator('[data-cell="actual"]'), shown(mayFund.amounts.actual!));

    // May in the editor: read-only (a lock, no edit button).
    await openEditor(page, planId, '2027-06');
    await expect(page.locator('[data-editor] [data-month-head="2027-05"] app-icon')).toBeVisible();
    await expect(page.locator('[data-editor] [data-month-head="2027-06"] app-icon')).toHaveCount(0);
    const mayFood = editorCell(page, foodId, '2027-05');
    await expect(mayFood.locator('.cell-static')).toBeVisible();
    await expect(mayFood.locator('button')).toHaveCount(0);
    await expect(mayFood.locator('.cell-static')).toHaveAttribute('aria-label', /закрыт/);
    await expect(editorCell(page, foodId, '2027-06').locator('button')).toBeVisible();

    // ================= в) Продукты of June → 450: the deviation recomputed, the history, a reload =================
    const revisionBefore = (await planOf(page, planId)).latestRevision;
    item = await cellDialog(page, foodId, '2027-06');
    await item.locator('[data-amount-input]').fill('450');
    await item.getByRole('button', { name: 'Сохранить' }).click();
    await expect(item).toBeHidden();
    await expect(page.locator('[data-save-state="saved"]')).toBeVisible();
    const juneFoodAfter = await itemOf(page, planId, '2027-06', foodId);
    expect([juneFoodAfter.amounts.planned, juneFoodAfter.amounts.actual].map(Number)).toEqual([450, 130]);
    expect(Number(juneFoodAfter.amounts.deviation)).not.toBe(Number(juneFoodBefore.amounts.deviation));
    expect(Math.abs(Number(juneFoodAfter.amounts.deviation) - Number(juneFoodBefore.amounts.deviation))).toBe(50);
    const revisionAfter = (await planOf(page, planId)).latestRevision;
    expect(revisionAfter).toBe(revisionBefore + 1);
    const juneFoodOf = (revision: RevisionDto): SavedPlanEntryDto | undefined =>
      revision.parameters.months.find((m) => m.month === '2027-06')!.entries.find((e) => e.kind === 'Everyday' && e.name === 'Продукты');
    const previous = (await apiRequest<RevisionDto>(page, 'GET', `/financial-plans/${planId}/revisions/${revisionBefore}`)).body!;
    const latest = (await apiRequest<RevisionDto>(page, 'GET', `/financial-plans/${planId}/revisions/${revisionAfter}`)).body!;
    expect(Number(juneFoodOf(previous)!.amount)).toBe(400);
    expect(Number(juneFoodOf(latest)!.amount)).toBe(450);

    drill = await openPlanFact(page, planId, '2027-06');
    await expectText(drill.locator(`tr[data-item="${foodId}"] [data-cell="planned"]`), shown(juneFoodAfter.amounts.planned!));
    await expectText(drill.locator(`tr[data-item="${foodId}"] [data-cell="deviation"]`), shown(juneFoodAfter.amounts.deviation!));

    await page.locator('[data-tab="history"]').click();
    await page.locator(`[data-history-entry="${revisionBefore}"]`).click();
    const previousRecord = page.locator(`[data-revision][data-number="${revisionBefore}"]`);
    await expect(previousRecord).toBeVisible();
    await expect(previousRecord.locator('[data-history-source]', { hasText: 'Продукты' })).toContainText(shown(juneFoodOf(previous)!.amount!));

    await openEditor(page, planId, '2027-06');
    await page.reload();
    await expect(page.locator('[data-tab="editor"]')).toHaveAttribute('aria-selected', 'true');
    await expect(page.locator('[data-kpis]')).toHaveAttribute('data-month', '2027-06');
    await expectText(editorCell(page, foodId, '2027-06'), shown(juneFoodAfter.amounts.planned!));
    await expect(editorCell(page, foodId, '2027-06')).toHaveAttribute('data-override', 'true');

    // ================= г) The answer of a create is lost: found in «Связать», linked, one POST =================
    creates = 0;
    let lostId: string | null = null;
    await page.route('**/api/v1/planned-transactions', async (route: Route) => {
      if (route.request().method() !== 'POST') {
        return route.continue();
      }
      const response = await route.fetch();
      lostId = ((await response.json()) as { id: string }).id;
      return route.abort('timedout');
    });
    const lostName = `E2E Редактор потерянный ${stamp}`;
    await page.locator('[data-editor] [data-add="Payments"]').first().click();
    await expect(dialog).toBeVisible();
    await fillPlanned(dialog, rentType, '90', lostName, '2027-07-10');
    await dialog.locator('app-plan-form').getByRole('button', { name: 'Создать', exact: true }).click();
    await expect(dialog.locator('[data-create-unknown]')).toBeVisible();
    await page.unroute('**/api/v1/planned-transactions');
    expect(lostId, 'the create reached the server').not.toBeNull();
    created.planned.push(lostId!);
    await dialog.locator('[data-mode="link"]').click();
    await dialog.locator('[data-entry-search]').fill(lostName);
    await dialog.locator(`[data-option="${lostId}"]`).click();
    await dialog.locator('[data-link-submit] button').click();
    await expect(dialog).toBeHidden();
    await expect(page.locator(`[data-editor] [data-row][data-source="${lostId}"]`)).toContainText(lostName);
    expect(creates, 'one POST: the record is linked, not created again').toBe(1);
    expect((await planOf(page, planId)).template.filter((e) => e.sourceId === lostId)).toHaveLength(1);

    // ================= д) Another plan opened while the add is held: the other plan has no link =================
    const otherName = `${PLAN_PREFIX} 2028 ${stamp}`;
    const other = await apiRequest<SavedPlanDto>(page, 'POST', '/financial-plans', {
      name: otherName,
      from: '2028-01-01',
      to: '2028-12-31',
      currencyId,
      scope: 'SpendableIncluded',
    });
    expect(other.status, JSON.stringify(other.body)).toBe(201);
    let held: Route | null = null;
    await page.route(`**/api/v1/financial-plans/${planId}/template`, async (route) => {
      if (route.request().method() !== 'PUT' || held) {
        return route.continue();
      }
      held = route;
    });
    const switchName = `E2E Редактор при смене плана ${stamp}`;
    await page.locator('[data-editor] [data-add="Payments"]').first().click();
    await expect(dialog).toBeVisible();
    await fillPlanned(dialog, rentType, '60', switchName, '2027-08-10');
    const [createResponse] = await Promise.all([
      page.waitForResponse((r) => r.request().method() === 'POST' && new URL(r.url()).pathname === '/api/v1/planned-transactions'),
      dialog.locator('app-plan-form').getByRole('button', { name: 'Создать', exact: true }).click(),
    ]);
    expect(createResponse.status()).toBe(201);
    const switchId = ((await createResponse.json()) as { id: string }).id;
    created.planned.push(switchId);
    await expect.poll(() => held !== null).toBe(true);
    await page.evaluate((target) => {
      history.pushState(null, '', target);
      window.dispatchEvent(new PopStateEvent('popstate', { state: null }));
    }, `/planning/saved/${other.body!.id}`);
    await expect(page.getByRole('heading', { level: 1, name: otherName })).toBeVisible();
    await (held as Route | null)!.continue().catch(() => undefined);
    await page.unroute(`**/api/v1/financial-plans/${planId}/template`);
    await expect(entryDialog(page)).toBeHidden();
    await expect(page.locator(`[data-editor] [data-row][data-source="${switchId}"]`)).toHaveCount(0);
    await expect.poll(async () => (await planOf(page, other.body!.id)).template.some((e) => e.sourceId === switchId)).toBe(false);
    expect((await apiRequest(page, 'GET', `/planned-transactions/${switchId}`)).status, 'the record exists on its own').toBe(200);
    const sentToOriginal = (await planOf(page, planId)).template.some((e) => e.sourceId === switchId);
    test.info().annotations.push({ type: 'д', description: sentToOriginal ? 'the held add reached the original plan' : 'the held add was dropped' });

    // ================= е) A category limit (#143): the plan's own amount, the budget of June is not written =================
    const categoryName = `E2E Редактор категория ${stamp}`;
    const category = await apiRequest<{ id: string }>(page, 'POST', '/expense-categories', { name: categoryName, operationTypeIds: [] });
    expect(category.status, JSON.stringify(category.body)).toBe(201);
    const categoryId = category.body!.id;
    created.categories.push(categoryId);
    let budget = await apiRequest<BudgetDto>(page, 'POST', '/budgets', { month: '2027-06', currencyId });
    if (budget.status === 409) {
      const existing = await apiRequest<{ data: BudgetDto[] }>(page, 'GET', '/budgets?month=2027-06&limit=100');
      budget = { status: 200, body: existing.body!.data.find((b) => b.currencyId === currencyId)! };
    } else {
      expect(budget.status, JSON.stringify(budget.body)).toBe(201);
      created.budgets.push(budget.body!.id);
    }
    const budgetId = budget.body!.id;
    created.limits.push({ budgetId, categoryId });
    expect((await apiRequest(page, 'PUT', `/budgets/${budgetId}/limits/${categoryId}`, { limit: '100' })).status).toBe(200);
    const julyBudgets = await apiRequest<{ data: BudgetDto[] }>(page, 'GET', '/budgets?month=2027-07&limit=100');
    expect(julyBudgets.body!.data, 'July 2027 has no budget on the stand').toHaveLength(0);

    await openEditor(page, planId, '2027-06');
    await linkExisting(page, 'Everyday', 'BudgetCategory', categoryName, categoryId, '300');
    expect(Number((await itemOf(page, planId, '2027-06', categoryId)).amounts.planned)).toBe(300);
    expect(Number((await itemOf(page, planId, '2027-07', categoryId)).amounts.planned)).toBe(300);
    await expectText(editorCell(page, categoryId, '2027-06'), shown((await itemOf(page, planId, '2027-06', categoryId)).amounts.planned!));
    item = await cellDialog(page, categoryId, '2027-06');
    await expect(item.locator('[data-amount-input]')).toBeVisible();
    await expect(item.locator('[data-amount-code]')).toHaveText(code);
    await expect(item.locator('[data-action-note]')).toHaveCount(0);
    await item.locator('[data-amount-input]').fill('250');
    await item.getByRole('button', { name: 'Сохранить' }).click();
    await expect(item).toBeHidden();
    const limitOfJune = async (): Promise<number> =>
      Number((await apiRequest<BudgetDto>(page, 'GET', `/budgets/${budgetId}`)).body!.limits.find((l) => l.expenseCategoryId === categoryId)!.limit);
    expect(await limitOfJune(), 'the budget of June is not written by the plan').toBe(100);
    expect((await apiRequest<{ data: BudgetDto[] }>(page, 'GET', '/budgets?month=2027-07&limit=100')).body!.data).toHaveLength(0);
    const juneCategory = await itemOf(page, planId, '2027-06', categoryId);
    expect(Number(juneCategory.amounts.planned)).toBe(250);
    expect(Number((await itemOf(page, planId, '2027-07', categoryId)).amounts.planned)).toBe(300);
    await expectText(editorCell(page, categoryId, '2027-06'), shown(juneCategory.amounts.planned!));
    await page.reload();
    await expectText(editorCell(page, categoryId, '2027-06'), shown(juneCategory.amounts.planned!));
    // July has no budget of the month: the cell is edited the same way, nothing says «Нет бюджета месяца».
    item = await cellDialog(page, categoryId, '2027-07');
    await expect(item.locator('[data-amount-input]')).toHaveValue(/^300/);
    await expect(item.locator('[data-action-reason]')).toHaveCount(0);
    await closeDialog(page, item);
    item = await cellDialog(page, categoryId, '2027-06');
    await item.locator('[data-item-reset] button').click();
    await expect(item).toBeHidden();
    expect(Number((await itemOf(page, planId, '2027-06', categoryId)).amounts.planned)).toBe(300);
    expect(await limitOfJune()).toBe(100);

    // ================= ж) Old links =================
    await page.goto(`/planning/saved/${planId}?tab=matrix`);
    await expect(page.locator('[data-tab="plan-fact"]')).toHaveAttribute('aria-selected', 'true');
    await expect(page.locator('[data-plan-fact]')).toBeVisible();
    await page.goto(`/planning/saved/${planId}?revision=${revisionBefore}`);
    await expect(page.locator('[data-tab="history"]')).toHaveAttribute('aria-pressed', 'true');
    await expect(page.locator(`[data-revision][data-number="${revisionBefore}"]`)).toBeVisible();
    await expect(page.locator(`[data-history-entry="${revisionBefore}"]`)).toHaveAttribute('aria-current', 'true');
    await expect(page.locator('[data-baseline-select]')).toHaveCount(0);
    await expect(page.getByText(/Сравнить с/)).toHaveCount(0);

    // ================= Screenshots: every theme =================
    mkdirSync(SCREENSHOTS, { recursive: true });
    const shot = (file: string): Promise<Buffer> => page.screenshot({ path: path.join(SCREENSHOTS, file), fullPage: true });
    const statesAt390 = new Set(catalog.themes.slice(0, 2).map((t) => t.id));
    const closedAndHistory = new Set(catalog.themes.slice(0, 3).map((t) => t.id));
    for (const theme of catalog.themes) {
      await page.evaluate(({ key, id }) => localStorage.setItem(key, id), { key: catalog.storageKey, id: theme.id });
      for (const viewport of [{ width: 1440, height: 900 }, { width: 390, height: 844 }]) {
        await page.setViewportSize(viewport);
        const prefix = `${theme.id}_${viewport.width}`;
        await page.goto(`/planning/saved/${planId}?tab=editor&month=2027-06`);
        await expect(page.locator('html')).toHaveAttribute('data-theme-ready', theme.id);
        await expect(page.locator(`[data-editor] [data-row][data-source="${foodId}"]`)).toBeVisible();
        await expectNoHorizontalOverflow(page, `${prefix} editor`);
        await shot(`${prefix}_editor.png`);

        if (viewport.width === 1440 || statesAt390.has(theme.id)) {
          await page.locator('[data-editor] [data-add="Payments"]').first().click();
          await expect(dialog).toBeVisible();
          await expect(dialog.locator('app-plan-form')).toBeVisible();
          await shot(`${prefix}_drawer-create.png`);
          await dialog.locator('[data-mode="link"]').click();
          await expect(dialog.locator('[data-entry-options]')).toBeVisible();
          await shot(`${prefix}_drawer-link.png`);
          await closeDialog(page, dialog);
          item = await cellDialog(page, foodId, '2027-06');
          await shot(`${prefix}_cell.png`);
          await closeDialog(page, item);
        }

        await page.goto(`/planning/saved/${planId}?tab=plan-fact&month=2027-06`);
        await expect(page.locator('html')).toHaveAttribute('data-theme-ready', theme.id);
        await expect(page.locator('[data-drilldown][data-month="2027-06"]')).toBeVisible();
        await expectNoHorizontalOverflow(page, `${prefix} plan-fact`);
        await shot(`${prefix}_plan-fact.png`);

        if (viewport.width === 1440 && closedAndHistory.has(theme.id)) {
          await page.goto(`/planning/saved/${planId}?tab=plan-fact&month=2027-05`);
          await expect(page.locator('html')).toHaveAttribute('data-theme-ready', theme.id);
          await expect(page.locator('[data-drilldown][data-month="2027-05"]')).toBeVisible();
          await shot(`${prefix}_closed-month.png`);
          await page.goto(`/planning/saved/${planId}?revision=${revisionAfter}`);
          await expect(page.locator('html')).toHaveAttribute('data-theme-ready', theme.id);
          await expect(page.locator(`[data-revision][data-number="${revisionAfter}"]`)).toBeVisible();
          await shot(`${prefix}_history.png`);
        }
      }
    }
  } finally {
    await page.unrouteAll({ behavior: 'ignoreErrors' }).catch(() => undefined);
    await page.evaluate(({ key }) => localStorage.removeItem(key), { key: catalog.storageKey }).catch(() => undefined);
    await removePlansNamed(page, PLAN_PREFIX).catch(() => undefined);
    for (const id of created.operations) {
      await apiRequest(page, 'DELETE', `/operations/${id}`).catch(() => undefined);
    }
    for (const id of created.planned) {
      await apiRequest(page, 'DELETE', `/planned-transactions/${id}`).catch(() => undefined);
    }
    for (const id of created.loans) {
      await apiRequest(page, 'DELETE', `/loans/${id}`).catch(() => undefined);
    }
    for (const id of created.funds) {
      await apiRequest(page, 'POST', `/funds/${id}/close`, {}).catch(() => undefined);
    }
    for (const limit of created.limits.filter((l) => !created.budgets.includes(l.budgetId))) {
      await apiRequest(page, 'DELETE', `/budgets/${limit.budgetId}/limits/${limit.categoryId}`).catch(() => undefined);
    }
    for (const id of created.budgets) {
      await apiRequest(page, 'DELETE', `/budgets/${id}`).catch(() => undefined);
    }
    for (const id of created.categories) {
      await apiRequest(page, 'DELETE', `/expense-categories/${id}`).catch(() => undefined);
    }
    await resetBusinessNow(page);
  }
});
