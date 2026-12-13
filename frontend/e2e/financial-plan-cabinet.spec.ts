import { readFileSync } from 'node:fs';
import path from 'node:path';
import type { Locator, Page } from '@playwright/test';
import { test, expect, login, apiRequest, ensureOperationType } from './fixtures';

/**
 * Годовой финансовый кабинет (ADR-0020 §5–§6, R5, issue #81) on the real API: a plan of the business date's month and the
 * next one in the daily-limit currency; in «Редактор» a one-off planned income of 6000 next month is linked to the template
 * and an everyday assignment of 4600 is added, so next month shows 1400 unallocated; an override of next month changes the
 * assignment to 5000 (1000 unallocated) and «Как в шаблоне» returns it. «Матрица» shows the server's numbers (the cells are
 * compared with GET …/matrix, no money is computed here), the drill-down of the income lists its scheduled movement, the
 * reconciliation with the main page is «Совпадает» once the plan is active and equals GET /reporting/daily-finance. Archiving
 * returns the main page and the default projection to the numbers before the plan. Every theme at 1440 and 390 px shows the
 * matrix and the editor without horizontal overflow. The plans, the planned income are removed at the end.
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
  status: 'Draft' | 'Active' | 'Archived';
  version: number;
}

interface MatrixDto {
  status: string;
  months: { month: string; unallocated: string | null; income: { planned: string | null }; assigned: { planned: string | null }; closing: { free: string | null } }[];
  mainPage: { status: string; matrixFreeEnd: string | null; freeEnd: string | null; availableToMonthEnd: string | null; matches: boolean | null };
}

type Amount = string | { amount: string } | null;

interface DailyFinanceDto {
  asOf: string;
  currencyId: string;
  freeEnd: Amount;
  availableToMonthEnd: Amount;
  assignedBudget: { status: string; planId: string | null };
}

const PLAN_PREFIX = 'E2E Кабинет';

function amountOf(value: Amount): string | null {
  return value === null ? null : typeof value === 'string' ? value : value.amount;
}

/** The app's display of an amount (`formatAmount`: no-break space thousands, decimals as the API sends them, at most two). */
function shown(amount: string | null): string {
  if (amount === null) {
    return '—';
  }
  const negative = amount.startsWith('-');
  const [integer, fraction = ''] = (negative ? amount.slice(1) : amount).split('.');
  const decimals = fraction ? `.${fraction.slice(0, 2)}` : '';
  return `${negative ? '-' : ''}${integer.replace(/\B(?=(\d{3})+(?!\d))/g, '\u00a0')}${decimals}`;
}

function normalized(text: string | null): string {
  return (text ?? '').replace(/\s+/g, ' ').replace(/ /g, ' ').trim();
}

async function expectAmount(locator: Locator, amount: string | null): Promise<void> {
  await expect.poll(async () => normalized(await locator.first().textContent())).toBe(normalized(shown(amount)));
}

async function plans(page: Page): Promise<SavedPlanDto[]> {
  const result = await apiRequest<SavedPlanDto[]>(page, 'GET', '/financial-plans');
  expect(result.status).toBe(200);
  return result.body!;
}

async function matrix(page: Page, id: string): Promise<MatrixDto> {
  const result = await apiRequest<MatrixDto>(page, 'GET', `/reporting/financial-plans/${id}/matrix`);
  expect(result.status).toBe(200);
  return result.body!;
}

async function removeTestPlans(page: Page): Promise<void> {
  for (const plan of (await plans(page)).filter((p) => p.name.startsWith(PLAN_PREFIX))) {
    let version = plan.version;
    if (plan.status === 'Active') {
      const archived = await apiRequest<SavedPlanDto>(page, 'POST', `/financial-plans/${plan.id}/archive`, { version });
      expect(archived.status).toBe(200);
      version = archived.body!.version;
    }
    expect((await apiRequest(page, 'DELETE', `/financial-plans/${plan.id}?version=${version}`)).status).toBe(204);
  }
}

async function expectNoHorizontalOverflow(page: Page, where: string): Promise<void> {
  const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
  expect(overflow, `horizontal overflow on ${where}`).toBeLessThanOrEqual(0);
}

function monthAfter(month: string): string {
  const [year, number] = month.split('-').map(Number);
  return number === 12 ? `${year + 1}-01` : `${year}-${String(number + 1).padStart(2, '0')}`;
}

function lastDay(month: string): string {
  const [year, number] = month.split('-').map(Number);
  return `${month}-${String(new Date(Date.UTC(year, number, 0)).getUTCDate()).padStart(2, '0')}`;
}

test.beforeEach(async ({ page }) => {
  await login(page);
});

test('Кабинет плана: редактор, матрица план/факт, сверка с главной, активация, архив, все темы и 390 px', async ({ page }) => {
  test.setTimeout(300_000);
  await removeTestPlans(page);
  const expenseType = 'E2E Кабинет повседневное';
  const incomeType = 'E2E Кабинет доход';
  const expenseTypeId = await ensureOperationType(page, expenseType, 'Расход');
  const incomeTypeId = await ensureOperationType(page, incomeType, 'Доход');
  expect(expenseTypeId).toBeTruthy();

  const daily = await apiRequest<DailyFinanceDto>(page, 'GET', '/reporting/daily-finance');
  expect(daily.status, 'the e2e user needs a primary wallet').toBe(200);
  const { asOf, currencyId } = daily.body!;
  const currencies = await apiRequest<{ data: { id: string; code: string }[] }>(page, 'GET', '/currencies?limit=100');
  const code = currencies.body!.data.find((c) => c.id === currencyId)!.code;
  const wallets = await apiRequest<{ data: { id: string; isPrimary: boolean }[] }>(page, 'GET', '/wallets?limit=100');
  const walletId = wallets.body!.data.find((w) => w.isPrimary)!.id;
  const month = asOf.slice(0, 7);
  const next = monthAfter(month);
  const stamp = Date.now();
  const name = `${PLAN_PREFIX} ${stamp}`;

  // An existing active plan of another test stays untouched: it is archived only by our activation after a confirmation.
  const otherActive = (await plans(page)).find((p) => p.status === 'Active');

  const income = await apiRequest<{ id: string }>(page, 'POST', '/planned-transactions', {
    operationTypeId: incomeTypeId,
    amount: '6000',
    currencyId,
    walletId,
    description: `E2E Кабинет зарплата ${stamp}`,
    startDate: `${next}-05`,
    recurrence: null,
  });
  expect(income.status, JSON.stringify(income.body)).toBe(201);
  const incomeId = income.body!.id;

  const projectionPath = `/reporting/financial-plan?from=${month}-01&to=${lastDay(next)}&currencyId=${currencyId}`;
  const dailyBefore = (await apiRequest<DailyFinanceDto>(page, 'GET', '/reporting/daily-finance')).body!;
  const projectionBefore = await apiRequest(page, 'GET', projectionPath);
  expect(projectionBefore.status).toBe(200);

  let planId: string | null = null;
  try {
    // ---- Create through the API (the creation dialog is covered by financial-plan.spec) ----
    const created = await apiRequest<SavedPlanDto>(page, 'POST', '/financial-plans', {
      name,
      from: `${month}-01`,
      to: lastDay(next),
      currencyId,
    });
    expect(created.status).toBe(201);
    planId = created.body!.id;

    // ---- Editor: link the planned income, add the everyday assignment ----
    await page.goto(`/planning/saved/${planId}?tab=editor`);
    await expect(page.getByRole('heading', { level: 1, name })).toBeVisible();
    const template = page.locator('[data-editor-template]');
    await template.getByRole('button', { name: 'Источник' }).click();
    const link = page.getByRole('dialog');
    await link.locator('[data-link-kind]').selectOption('PlannedTransaction');
    await link.locator('[data-link-source]').selectOption(incomeId);
    await link.getByRole('button', { name: 'Добавить' }).click();
    await expect(link).toBeHidden();
    await expect(page.locator(`[data-template-entry][data-source="${incomeId}"]`)).toBeVisible();

    await template.getByRole('button', { name: 'Назначение' }).click();
    const assignment = page.getByRole('dialog', { name: 'Повседневное назначение' });
    await assignment.locator('input[formcontrolname="name"]').fill('Еда');
    await assignment.locator('input[formcontrolname="amount"]').fill('4600');
    await assignment.getByLabel(expenseType).check();
    await assignment.getByRole('button', { name: 'Сохранить' }).click();
    await expect(assignment).toBeHidden();
    await expect(page.locator('[data-template-entry][data-kind="Everyday"]')).toContainText(expenseType);

    // 6000 income, 4600 assigned → 1400 unallocated next month (the server's number).
    let model = await matrix(page, planId);
    expect(model.months.map((m) => m.month)).toEqual([month, next]);
    expect(model.months[1].unallocated).toBe('1400');

    // ---- Month override: next month's assignment 5000, then back to the template ----
    await page.locator('[data-month-select]').selectOption(next);
    const monthPanel = page.locator(`[data-editor-month][data-month="${next}"]`);
    await monthPanel.locator('[data-month-entry][data-kind="Everyday"]').getByRole('button', { name: 'Сумма' }).click();
    const amountDialog = page.getByRole('dialog');
    await amountDialog.locator('[data-amount-input]').fill('5000');
    await amountDialog.getByRole('button', { name: 'Сохранить' }).click();
    await expect(amountDialog).toBeHidden();
    await expect(monthPanel.locator('[data-month-entry][data-kind="Everyday"]')).toContainText('Изменено в месяце');
    model = await matrix(page, planId);
    expect(model.months[1].unallocated).toBe('1000');
    expect(model.months[0].assigned.planned).toBe('4600');

    await page.getByRole('tab', { name: 'Матрица' }).click();
    await expectAmount(page.locator(`tr[data-month="${next}"] [data-cell="unallocated"]`), model.months[1].unallocated);

    await page.getByRole('tab', { name: 'Редактор' }).click();
    await page.locator('[data-month-select]').selectOption(next);
    await monthPanel.locator('.panel__toolbar').getByRole('button', { name: 'Как в шаблоне' }).click();
    await expect(monthPanel.getByText('Изменено в месяце')).toHaveCount(0);
    model = await matrix(page, planId);
    expect(model.months[1].unallocated).toBe('1400');

    // ---- Matrix: cells equal the API, drill-down of the income ----
    await page.getByRole('tab', { name: 'Матрица' }).click();
    for (const entry of model.months) {
      const row = page.locator(`tr[data-month="${entry.month}"]`).first();
      await expectAmount(row.locator('[data-cell="unallocated"]'), entry.unallocated);
      await expectAmount(row.locator('[data-cell="free"]'), entry.closing.free);
    }
    await expect(page.locator('[data-main-page]')).toHaveAttribute('data-status', 'NotActive');
    await page.locator(`tr[data-month="${next}"]`).first().getByRole('button', { name: 'Подробнее' }).click();
    const drill = page.locator(`[data-drilldown][data-month="${next}"]`);
    const incomeRow = drill.locator(`tr[data-item="${incomeId}"]`);
    await expectAmount(incomeRow.locator('[data-cell="planned"]'), '6000');
    await incomeRow.locator('.item-toggle').click();
    await expect(incomeRow.locator('[data-details]')).toContainText(`${next}-05`);

    // ---- Activate: the reconciliation with the main page ----
    await page.getByRole('button', { name: 'Активировать' }).click();
    if (otherActive) {
      const confirm = page.getByRole('dialog', { name: 'Заменить активный план?' });
      await confirm.getByRole('button', { name: 'Заменить' }).click();
    }
    await expect(page.locator('[data-plan-status]')).toHaveText('Активный');
    model = await matrix(page, planId);
    const withPlan = (await apiRequest<DailyFinanceDto>(page, 'GET', '/reporting/daily-finance')).body!;
    expect(withPlan.assignedBudget.planId).toBe(planId);
    expect(model.mainPage.status).toBe('Comparable');
    expect(model.mainPage.freeEnd).toBe(amountOf(withPlan.freeEnd));
    expect(model.mainPage.availableToMonthEnd).toBe(amountOf(withPlan.availableToMonthEnd));
    expect(model.mainPage.matches).toBe(true);
    const main = page.locator('[data-main-page]');
    await expect(main).toHaveAttribute('data-status', 'Comparable');
    await expectAmount(main.locator('[data-metric="matrix-free-end"]'), model.mainPage.matrixFreeEnd);
    await expectAmount(main.locator('[data-metric="main-free-end"]'), model.mainPage.freeEnd);
    await expectAmount(main.locator('[data-metric="available-to-month-end"]'), model.mainPage.availableToMonthEnd);
    await expect(main).toContainText('Совпадает');

    // ---- Approve: the matrix compares with revision 1 ----
    await page.getByRole('button', { name: 'Утвердить' }).click();
    await expect(page.locator('[data-baseline-select]')).toBeVisible();
    await expect(page.locator(`tr[data-month="${next}"] [data-cell="baseline"]`).first()).toBeVisible();

    // ---- Every theme at 1440 and 390 px: the matrix and the editor without horizontal overflow ----
    await page.addInitScript(() => localStorage.setItem('lw.theme.preview', '1'));
    for (const theme of catalog.themes) {
      await page.evaluate(({ key, id }) => localStorage.setItem(key, id), { key: catalog.storageKey, id: theme.id });
      for (const viewport of [{ width: 1440, height: 900 }, { width: 390, height: 844 }]) {
        await page.setViewportSize(viewport);
        await page.goto(`/planning/saved/${planId}`);
        await expect(page.locator('html')).toHaveAttribute('data-theme-ready', theme.id);
        await expect(page.locator(`tr[data-month="${next}"]`).first()).toBeVisible();
        await page.locator(`tr[data-month="${next}"]`).first().getByRole('button', { name: 'Подробнее' }).click();
        await expect(page.locator('[data-drilldown]')).toBeVisible();
        await expectNoHorizontalOverflow(page, `matrix · ${theme.id} · ${viewport.width}px`);
        await page.goto(`/planning/saved/${planId}?tab=editor`);
        await expect(page.locator('[data-editor-template]')).toBeVisible();
        await expectNoHorizontalOverflow(page, `editor · ${theme.id} · ${viewport.width}px`);
      }
    }
    await page.evaluate(({ key }) => localStorage.removeItem(key), { key: catalog.storageKey });
    await page.setViewportSize({ width: 1440, height: 900 });

    // ---- Archive: the main page and the default projection are back to the numbers before the plan ----
    await page.goto(`/planning/saved/${planId}`);
    await page.getByRole('button', { name: 'В архив' }).click();
    await page.getByRole('dialog', { name: 'Перенести в архив?' }).getByRole('button', { name: 'В архив' }).click();
    await expect(page.locator('[data-plan-status]')).toHaveText('В архиве');
    await expect(page.locator('[data-main-page]')).toHaveAttribute('data-status', 'NotActive');
    if (!otherActive) {
      const dailyAfter = (await apiRequest<DailyFinanceDto>(page, 'GET', '/reporting/daily-finance')).body!;
      expect(dailyAfter).toEqual(dailyBefore);
      const projectionAfter = await apiRequest(page, 'GET', projectionPath);
      expect(projectionAfter.body).toEqual(projectionBefore.body);
      await page.goto('/dashboard');
      await expect(page.locator('#main-content').getByRole('heading', { level: 1 }).first()).toBeVisible();
      await expect(page.locator('[data-metric="assigned-budget"]')).toHaveCount(0);
    }
  } finally {
    await page.evaluate(({ key }) => localStorage.removeItem(key), { key: catalog.storageKey });
    await removeTestPlans(page);
    await apiRequest(page, 'DELETE', `/planned-transactions/${incomeId}`).catch(() => undefined);
  }
});
