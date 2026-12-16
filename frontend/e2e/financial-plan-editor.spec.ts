import { mkdirSync, readFileSync } from 'node:fs';
import path from 'node:path';
import type { Locator, Page } from '@playwright/test';
import {
  test,
  expect,
  login,
  addPlanEveryday,
  apiRequest,
  archiveOpenPlansOverlapping,
  chooseOperationType,
  chooseOption,
  dateField,
  ensureOperationType,
  linkPlanSource,
  removePlansNamed,
} from './fixtures';

/**
 * Issue #116 (S5, ADR-0025 §1/§4–§5): the editor and «План/факт» of a saved plan on the real API.
 *
 * The business date cannot be set from a test (the server reads the clock; R0 #84 only sets the time zone), so the
 * scenario takes the nearest honest variant: the plan of the acceptance — an empty plan of 2027 — lies wholly in the future
 * of today's business date (all its months are open, no fact yet), and the fact is shown by a second plan of the business
 * date's month with a real expense of today («факт на сегодня»).
 *
 * 2027: «Новый план» → the editor (empty plan); «+ Доход» creates the salary 5000 (a planned transaction through its own
 * form) and adds it in a second command — the first add answers 409 and the second times out (`page.route`), «Повторить
 * добавление» re-sends only the add, the salary is created once; «+ Платёж» links the existing rent 750; a loan of 500 a
 * month and a fund of 1000 a month are linked; «+ Лимит» adds Продукты 400 and Развлечения 200 → January: assigned 2850,
 * unallocated 2150 (equal to GET …/matrix). June: Продукты 500 (the cell is marked as a month change, not by colour only)
 * and a one-month trip 800 → 3750 / 1250; «Вернуть к шаблону» → 3650 / 1350; «Исключить в месяце» Развлечения → 3450 /
 * 1550. A plan over 2027-03 answers 409 with the name and months of the conflicting plan and a link to it.
 * Business month: «План/факт» shows the expense of today as «Факт на сегодня», without a baseline or «Сравнить».
 * Screenshots of the editor and «План/факт» in every theme at 1440 and 390 px (no horizontal page overflow) go to
 * `E2E_SCREENSHOTS_DIR` (default `e2e/screenshots/issue116`). Everything created is removed at the end. One `login()`.
 */

interface ThemeMeta {
  readonly id: string;
}

const catalog = JSON.parse(readFileSync(path.join(__dirname, '../src/app/themes/themes.json'), 'utf8')) as {
  storageKey: string;
  themes: ThemeMeta[];
};

interface SavedPlanDto {
  id: string;
  name: string;
  status: 'Open' | 'Archived';
  version: number;
  template: { kind: string; sourceId: string }[];
}

interface MatrixMonthDto {
  month: string;
  effectiveAssigned: string | null;
  unallocated: string | null;
  items: { kind: string; sourceId: string; hasOverride: boolean; excluded: boolean; amounts: { planned: string | null; actual: string | null } }[];
}

interface MatrixDto {
  months: MatrixMonthDto[];
}

type Amount = string | { amount: string } | null;

interface DailyFinanceDto {
  asOf: string;
  currencyId: string;
  freeEnd: Amount;
}

const PLAN_PREFIX = 'E2E Редактор';
const SCREENSHOTS = process.env['E2E_SCREENSHOTS_DIR'] ?? path.join(__dirname, 'screenshots/issue116');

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

async function matrix(page: Page, id: string): Promise<MatrixDto> {
  const result = await apiRequest<MatrixDto>(page, 'GET', `/reporting/financial-plans/${id}/matrix`);
  expect(result.status).toBe(200);
  return result.body!;
}

async function monthOf(page: Page, id: string, month: string): Promise<MatrixMonthDto> {
  return (await matrix(page, id)).months.find((m) => m.month === month)!;
}

async function expectNoHorizontalOverflow(page: Page, where: string): Promise<void> {
  const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
  expect(overflow, `horizontal overflow on ${where}`).toBeLessThanOrEqual(0);
}

function lastDay(month: string): string {
  const [year, number] = month.split('-').map(Number);
  return `${month}-${String(new Date(Date.UTC(year, number, 0)).getUTCDate()).padStart(2, '0')}`;
}

/** The entry drawer of the editor. */
function entryDialog(page: Page): Locator {
  return page.locator('[data-entry-dialog]');
}

async function selectMonth(page: Page, month: string): Promise<void> {
  await page.locator(`[data-month-head="${month}"] button`).click();
  await expect(page.locator('[data-kpis]')).toHaveAttribute('data-month', month);
}

async function addEveryday(page: Page, name: string, amount: string, typeName: string, month?: string): Promise<void> {
  await addPlanEveryday(page, { name, amount, typeName, month });
}

async function linkExisting(page: Page, group: string, kind: string | null, search: string, id: string): Promise<void> {
  await linkPlanSource(page, { group, kind: kind ?? undefined, search, id });
}

async function cellDialog(page: Page, sourceId: string, month: string): Promise<Locator> {
  await page.locator(`[data-editor] [data-row][data-source="${sourceId}"] [data-cell="${month}"] button`).click();
  const dialog = page.locator('[data-item-dialog]');
  await expect(dialog).toBeVisible();
  return dialog;
}

test.use({ actionTimeout: 15_000 });

test.beforeEach(async ({ page }) => {
  await login(page);
});

test('#116: редактор пустого плана 2027, июнь с исключениями, 409 пересечения, план/факт месяца, все темы', async ({ page }) => {
  test.setTimeout(600_000);
  await removePlansNamed(page, PLAN_PREFIX);
  const stamp = Date.now();
  const incomeType = 'E2E Редактор зарплата';
  const rentType = 'E2E Редактор аренда';
  const foodType = 'E2E Редактор продукты';
  const funType = 'E2E Редактор развлечения';
  const tripType = 'E2E Редактор поездка';
  await ensureOperationType(page, incomeType, 'Доход');
  const rentTypeId = await ensureOperationType(page, rentType, 'Расход');
  const foodTypeId = await ensureOperationType(page, foodType, 'Расход');
  await ensureOperationType(page, funType, 'Расход');
  await ensureOperationType(page, tripType, 'Расход');

  const daily = await apiRequest<DailyFinanceDto>(page, 'GET', '/reporting/daily-finance');
  expect(daily.status, 'the e2e user needs a primary wallet').toBe(200);
  const { asOf, currencyId } = daily.body!;
  const currencies = await apiRequest<{ data: { id: string; code: string }[] }>(page, 'GET', '/currencies?limit=100');
  const code = currencies.body!.data.find((c) => c.id === currencyId)!.code;
  const wallets = await apiRequest<{ data: { id: string; name: string; isPrimary: boolean }[] }>(page, 'GET', '/wallets?limit=100');
  const primary = wallets.body!.data.find((w) => w.isPrimary)!;
  const businessMonth = asOf.slice(0, 7);
  expect(businessMonth < '2027-01', 'the scenario expects 2027 to be in the future of the business date').toBe(true);

  const created: { planned: string[]; loans: string[]; funds: string[]; operations: string[] } = { planned: [], loans: [], funds: [], operations: [] };
  try {
    await archiveOpenPlansOverlapping(page, '2027-01-01', '2027-12-31');
    await archiveOpenPlansOverlapping(page, `${businessMonth}-01`, lastDay(businessMonth));

    // ---- Existing sources: rent (linked in the editor), a loan of 500 a month, a fund of 1000 a month ----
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

    const creditor = await apiRequest<{ id: string }>(page, 'POST', '/creditors', { name: `E2E Редактор банк ${stamp}` });
    expect(creditor.status).toBe(201);
    const loanName = `E2E Редактор кредит ${stamp}`;
    const loan = await apiRequest<{ id: string }>(page, 'POST', '/loans', {
      creditorId: creditor.body!.id,
      name: loanName,
      currencyId,
      amountToRepay: '6000',
      startDate: '2027-01-01',
    });
    expect(loan.status, JSON.stringify(loan.body)).toBe(201);
    created.loans.push(loan.body!.id);
    const schedule = await apiRequest(page, 'PUT', `/loans/${loan.body!.id}/schedule`, {
      items: Array.from({ length: 12 }, (_, i) => ({ dueDate: `2027-${String(i + 1).padStart(2, '0')}-20`, amount: '500' })),
    });
    expect(schedule.status, JSON.stringify(schedule.body)).toBe(200);

    const fundName = `E2E Редактор отпуск ${stamp}`;
    const fund = await apiRequest<{ id: string }>(page, 'POST', '/funds', {
      name: fundName,
      targetAmount: '100000',
      currencyId,
      priority: 0,
      strategy: 'Fixed',
      contribution: { walletId: primary.id, currencyId, day: 15, amount: '1000' },
    });
    expect(fund.status, JSON.stringify(fund.body)).toBe(201);
    created.funds.push(fund.body!.id);

    // ---- «Новый план» of 2027: empty → the editor ----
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

    // ---- Salary 5000: created through its own form, added by a second command; the add fails twice, only it is retried ----
    let creates = 0;
    page.on('request', (request) => {
      if (request.method() === 'POST' && new URL(request.url()).pathname === '/api/v1/planned-transactions') {
        creates += 1;
      }
    });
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
    await dialog.locator('[data-retry-attach] button').click();
    await expect(dialog.locator('[data-attach-failed]')).toBeVisible();
    await expect.poll(() => failures).toBe(2);
    await dialog.locator('[data-retry-attach] button').click();
    await expect(dialog).toBeHidden();
    expect(creates, 'the salary is created once; the retries re-send only the add').toBe(1);
    await page.unroute(`**/api/v1/financial-plans/${planId}/template`);
    const plan = (await apiRequest<SavedPlanDto>(page, 'GET', `/financial-plans/${planId}`)).body!;
    const salaryId = plan.template.find((entry) => entry.kind === 'PlannedTransaction')!.sourceId;
    created.planned.push(salaryId);
    await expect(page.locator(`[data-editor] [data-row][data-source="${salaryId}"]`)).toContainText(salaryName);
    // The first entry does not switch the mode: the editor stays.
    await expect(page.locator('[data-tab="editor"]')).toHaveAttribute('aria-selected', 'true');

    // ---- Rent 750 (an existing record), loan 500, fund 1000 ----
    await linkExisting(page, 'Payments', null, rentName, rent.body!.id);
    await linkExisting(page, 'Payments', 'Loan', loanName, loan.body!.id);
    await linkExisting(page, 'Goals', null, fundName, fund.body!.id);

    // ---- Limits Продукты 400, Развлечения 200 ----
    await addEveryday(page, 'Продукты', '400', foodType);
    await addEveryday(page, 'Развлечения', '200', funType);
    await expect(page.locator('[data-save-state="saved"]')).toBeVisible();

    await selectMonth(page, '2027-01');
    const january = await monthOf(page, planId, '2027-01');
    expect([january.effectiveAssigned, january.unallocated].map(Number)).toEqual([2850, 2150]);
    await expectKpi(page, 'income', '5000');
    await expectKpi(page, 'assigned', '2850');
    await expectKpi(page, 'unallocated', '2150');

    const foodRow = page.locator('[data-editor] [data-row][data-kind="Everyday"]', { hasText: 'Продукты' });
    const foodId = (await foodRow.getAttribute('data-source'))!;
    const funId = (await page.locator('[data-editor] [data-row][data-kind="Everyday"]', { hasText: 'Развлечения' }).getAttribute('data-source'))!;

    // ---- June: Продукты 500 and a trip 800 of June only → 3750 / 1250 ----
    let item = await cellDialog(page, foodId, '2027-06');
    await item.locator('[data-amount-input]').fill('500');
    await item.getByRole('button', { name: 'Сохранить' }).click();
    await expect(item).toBeHidden();
    const juneFood = page.locator(`[data-editor] [data-row][data-source="${foodId}"] [data-cell="2027-06"]`);
    await expect(juneFood).toHaveAttribute('data-override', 'true');
    await expect(juneFood.getByRole('button')).toHaveAccessibleName(/изменено в месяце/);
    await addEveryday(page, 'Поездка', '800', tripType, '2027-06');
    await selectMonth(page, '2027-06');
    await expectKpi(page, 'assigned', '3750');
    await expectKpi(page, 'unallocated', '1250');
    expect(Number((await monthOf(page, planId, '2027-06')).unallocated)).toBe(1250);
    // The other months keep the template.
    expect(Number((await monthOf(page, planId, '2027-07')).unallocated)).toBe(2150);

    // ---- Back to the template → 3650 / 1350; Развлечения excluded in June → 3450 / 1550 ----
    item = await cellDialog(page, foodId, '2027-06');
    await item.locator('[data-item-reset] button').click();
    await expect(item).toBeHidden();
    await expect(juneFood).not.toHaveAttribute('data-override', 'true');
    await expectKpi(page, 'assigned', '3650');
    await expectKpi(page, 'unallocated', '1350');
    item = await cellDialog(page, funId, '2027-06');
    await item.locator('[data-item-exclude] button').click();
    await expect(item).toBeHidden();
    await expect(page.locator(`[data-editor] [data-row][data-source="${funId}"] [data-cell="2027-06"]`)).toHaveAttribute('data-excluded', 'true');
    await expectKpi(page, 'assigned', '3450');
    await expectKpi(page, 'unallocated', '1550');
    const june = await monthOf(page, planId, '2027-06');
    expect([june.effectiveAssigned, june.unallocated].map(Number)).toEqual([3450, 1550]);

    // The mode and the month survive a reload.
    await page.reload();
    await expect(page.locator('[data-tab="editor"]')).toHaveAttribute('aria-selected', 'true');
    await expect(page.locator('[data-kpis]')).toHaveAttribute('data-month', '2027-06');

    // ---- 409: another plan over March 2027 names this plan and the months, with a link ----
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

    // ---- The business month: a fact of today in «План/факт», no baseline ----
    const monthName = `${PLAN_PREFIX} месяц ${stamp}`;
    const monthPlan = await apiRequest<SavedPlanDto>(page, 'POST', '/financial-plans', {
      name: monthName,
      from: `${businessMonth}-01`,
      to: lastDay(businessMonth),
      currencyId,
      scope: 'SpendableIncluded',
    });
    expect(monthPlan.status, JSON.stringify(monthPlan.body)).toBe(201);
    const withLimit = await apiRequest<SavedPlanDto>(page, 'PUT', `/financial-plans/${monthPlan.body!.id}/template`, {
      version: monthPlan.body!.version,
      entries: [{ kind: 'Everyday', name: 'Продукты', amount: '300', operationTypeIds: [foodTypeId] }],
    });
    expect(withLimit.status, JSON.stringify(withLimit.body)).toBe(200);
    const expense = await apiRequest<{ id: string }>(page, 'POST', '/operations', {
      walletId: primary.id,
      operationTypeId: foodTypeId,
      amount: '120',
      operationDate: asOf,
      currencyId,
    });
    expect(expense.status, JSON.stringify(expense.body)).toBe(201);
    created.operations.push(expense.body!.id);

    await page.goto(`/planning/saved/${monthPlan.body!.id}`);
    await expect(page.locator('[data-tab="plan-fact"]')).toHaveAttribute('aria-selected', 'true');
    const drill = page.locator(`[data-drilldown][data-month="${businessMonth}"]`);
    await expect(drill.locator('thead')).toContainText('Факт на сегодня');
    const factModel = await monthOf(page, monthPlan.body!.id, businessMonth);
    const limit = factModel.items.find((i) => i.kind === 'Everyday')!;
    expect(Number(limit.amounts.actual)).toBeGreaterThanOrEqual(120);
    await expect.poll(async () => normalized(await drill.locator(`tr[data-item="${limit.sourceId}"] [data-cell="actual"]`).textContent())).toContain(
      shown(limit.amounts.actual!),
    );
    await expect(page.getByText(/Сравнить с|Сэкономлено/)).toHaveCount(0);
    await expect(page.locator('[data-baseline-select]')).toHaveCount(0);

    // ---- Every theme at 1440 and 390 px: the editor (2027) and «План/факт» (the business month) ----
    mkdirSync(SCREENSHOTS, { recursive: true });
    for (const theme of catalog.themes) {
      await page.evaluate(({ key, id }) => localStorage.setItem(key, id), { key: catalog.storageKey, id: theme.id });
      for (const viewport of [{ width: 1440, height: 900 }, { width: 390, height: 844 }]) {
        await page.setViewportSize(viewport);
        await page.goto(`/planning/saved/${planId}?tab=editor&month=2027-06`);
        await expect(page.locator('html')).toHaveAttribute('data-theme-ready', theme.id);
        await expect(page.locator(`[data-editor] [data-row][data-source="${foodId}"]`)).toBeVisible();
        await expectNoHorizontalOverflow(page, `${theme.id} ${viewport.width} editor`);
        await page.screenshot({ path: path.join(SCREENSHOTS, `${theme.id}_${viewport.width}_editor.png`), fullPage: true });
        await page.goto(`/planning/saved/${monthPlan.body!.id}?tab=plan-fact`);
        await expect(page.locator('html')).toHaveAttribute('data-theme-ready', theme.id);
        await expect(page.locator('[data-drilldown]')).toBeVisible();
        await expectNoHorizontalOverflow(page, `${theme.id} ${viewport.width} plan-fact`);
        await page.screenshot({ path: path.join(SCREENSHOTS, `${theme.id}_${viewport.width}_plan-fact.png`), fullPage: true });
      }
    }
  } finally {
    await page.unrouteAll({ behavior: 'ignoreErrors' }).catch(() => undefined);
    await page.evaluate(({ key }) => localStorage.removeItem(key), { key: catalog.storageKey }).catch(() => undefined);
    await removePlansNamed(page, PLAN_PREFIX);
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
  }
});
