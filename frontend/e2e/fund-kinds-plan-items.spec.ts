import { mkdirSync, readFileSync } from 'node:fs';
import path from 'node:path';
import type { Locator, Page } from '@playwright/test';
import { test, expect, login, apiRequest, archiveOpenPlansOverlapping, chooseOption, ensureCurrency, removePlansNamed } from './fixtures';

/**
 * #125/#126/#127 on the real API + DB:
 * - #125: the fund form starts with the type (Накопление / Долг), the creditor only for a debt, no start date or loan link; every
 *   fund dialog closes by its cross («Закрыть окно»); a legacy fund without a type is marked «Тип не выбран»; the list filters by type.
 * - #127 acceptance 1–2: in a yearly plan two separate items — «Погашение долгов» USD 100/мес and «Накопление на цель» USD 100/мес
 *   for the bike — are added through compact forms (no creditor, start, strategy, priority, debt choice), shown together and edited
 *   independently; a month amount of 0 skips only that month, the template keeps 100.
 * - #126: the debt budget goes over the debt queue by priority (debt A 300 p100, debt B 200 p99): A covered in April (March is
 *   skipped), B in June — B misses its due date 2027-02-15 («не успевает»); the goal is not in the queue.
 * Every theme shows the editor with the queue at 390 px without horizontal overflow; screenshots at 1440 and 390.
 */

const catalog = JSON.parse(readFileSync(path.join(__dirname, '../src/app/themes/themes.json'), 'utf8')) as {
  storageKey: string;
  themes: { id: string }[];
};

const SHOTS = process.env['E2E_SCREENSHOTS_DIR'] ?? '';
const PLAN_PREFIX = 'E2E #127';

interface IdDto {
  id: string;
}

interface PlanDto {
  id: string;
  version: number;
  template: { kind: string; sourceId: string; amount: string | null; currencyId?: string | null }[];
  months: { month: string; entries: { kind: string; sourceId: string; amount: string | null }[] }[];
}

interface MatrixDto {
  debtQueue: { fundId: string; coveredMonth: string | null; status: string; overdueRisk: boolean }[];
}

async function shot(page: Page, name: string): Promise<void> {
  if (SHOTS) {
    mkdirSync(SHOTS, { recursive: true });
    await page.screenshot({ path: path.join(SHOTS, `${name}.png`), fullPage: false });
  }
}

async function expectNoHorizontalOverflow(page: Page, where: string): Promise<void> {
  const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
  expect(overflow, `horizontal overflow on ${where}`).toBeLessThanOrEqual(0);
}

async function openGoalsDialog(page: Page): Promise<Locator> {
  await page.locator('[data-editor] [data-add="Goals"]').first().click();
  const dialog = page.locator('[data-entry-dialog]');
  await expect(dialog).toBeVisible();
  return dialog;
}

test('#125–#127: fund types, plan items «Накопление на цель» / «Погашение долгов», the debt queue', async ({ page }) => {
  test.setTimeout(240_000);
  await login(page);
  await ensureCurrency(page, 'USD');
  const currencies = await apiRequest<{ data: { id: string; code: string }[] }>(page, 'GET', '/currencies?limit=100');
  const usd = currencies.body!.data.find((c) => c.code === 'USD')!.id;
  const stamp = Date.now();
  // The plan editor needs a primary wallet: on a fresh database (this spec alone) one is created and kept.
  const wallets = await apiRequest<{ data: { id: string; isPrimary: boolean }[] }>(page, 'GET', '/wallets?limit=100');
  if (!wallets.body!.data.some((w) => w.isPrimary)) {
    const walletType = await apiRequest<IdDto>(page, 'POST', '/wallet-types', { name: `E2E #125 тип ${stamp}` });
    const wallet = await apiRequest<IdDto>(page, 'POST', '/wallets', {
      name: `E2E #125 основной ${stamp}`,
      walletTypeId: walletType.body!.id,
      currencyCode: 'USD',
      initialBalanceAmount: 1000,
      accountingStartDate: new Date().toISOString().slice(0, 10),
    });
    expect(wallet.status).toBe(201);
    expect((await apiRequest(page, 'POST', `/wallets/${wallet.body!.id}/set-primary`)).status).toBeLessThan(300);
  }
  // Leftovers of an interrupted run of this spec would stand in the debt queue before the new debts — closed first.
  const open = await apiRequest<{ data: { id: string; name: string; closedAt: string | null }[] }>(page, 'GET', '/funds?limit=200');
  for (const left of open.body!.data.filter((f) => f.closedAt === null && /^E2E #12[567] /.test(f.name))) {
    await apiRequest(page, 'POST', `/funds/${left.id}/close`, {});
  }
  const funds: string[] = [];
  let planId: string | null = null;

  const createFund = async (body: Record<string, unknown>): Promise<string> => {
    const created = await apiRequest<IdDto>(page, 'POST', '/funds', { currencyId: usd, ...body });
    expect(created.status, `POST /funds ${JSON.stringify(body)}`).toBe(201);
    funds.push(created.body!.id);
    return created.body!.id;
  };

  try {
    const bikeName = `E2E #127 велосипед ${stamp}`;
    const bike = await createFund({ kind: 'Goal', name: bikeName, targetAmount: '1000' });
    const debtA = await createFund({ kind: 'Debt', name: `E2E #126 долг A ${stamp}`, targetAmount: '300', priority: 100, creditorName: 'Иван' });
    const debtB = await createFund({ kind: 'Debt', name: `E2E #126 долг B ${stamp}`, targetAmount: '200', priority: 99, targetDate: '2027-02-15' });
    const legacyName = `E2E #125 без типа ${stamp}`;
    await createFund({ name: legacyName, targetAmount: '50' });

    // ---- #125: the form starts with the type; the creditor only for a debt; the cross closes it ----
    await page.setViewportSize({ width: 1440, height: 900 });
    await page.goto('/funds');
    await page.getByRole('button', { name: 'Создать фонд' }).click();
    const form = page.getByRole('dialog', { name: 'Новый фонд' });
    await expect(form).toBeVisible();
    const kinds = form.getByRole('radiogroup', { name: 'Тип фонда' });
    await expect(kinds.getByRole('radio')).toHaveCount(2);
    await expect(form.locator('input[formcontrolname="creditorName"]')).toHaveCount(0);
    await expect(form).not.toContainText(/Дата начала|Связь с кредитом/);
    await kinds.getByRole('radio', { name: 'Долг' }).check();
    await expect(form.locator('input[formcontrolname="creditorName"]')).toBeVisible();
    await expect(form).toContainText('Сумма долга');
    await shot(page, '125-fund-form-debt-1440');
    await form.getByRole('button', { name: 'Закрыть окно' }).click();
    await expect(form).toBeHidden();

    const legacyCard = page.locator('.fund-card', { hasText: legacyName });
    await expect(legacyCard).toContainText('Тип не выбран');
    await chooseOption(page.getByTestId('funds-kind-filter').getByRole('combobox'), 'Долги');
    await expect(page.locator('.fund-card', { hasText: `E2E #126 долг A ${stamp}` })).toBeVisible();
    await expect(page.locator('.fund-card', { hasText: bikeName })).toHaveCount(0);
    await expect(page.locator('.fund-card', { hasText: legacyName })).toHaveCount(0);
    await shot(page, '125-funds-filter-debts-1440');
    await page.setViewportSize({ width: 390, height: 844 });
    await expectNoHorizontalOverflow(page, 'funds at 390');
    await shot(page, '125-funds-filter-debts-390');
    await page.setViewportSize({ width: 1440, height: 900 });

    // ---- #127: a yearly plan with the two items ----
    await removePlansNamed(page, PLAN_PREFIX);
    await archiveOpenPlansOverlapping(page, '2027-01-01', '2027-12-31', 'SpendableIncluded');
    await archiveOpenPlansOverlapping(page, '2027-01-01', '2027-12-31', 'IncludedInTotal');
    const planName = `${PLAN_PREFIX} год ${stamp}`;
    const plan = await apiRequest<IdDto>(page, 'POST', '/financial-plans', { name: planName, from: '2027-01-01', to: '2027-12-31', currencyId: usd });
    expect(plan.status).toBe(201);
    planId = plan.body!.id;
    await page.goto(`/planning/saved/${planId}?tab=editor&month=2027-01`);
    await expect(page.getByRole('heading', { level: 1, name: planName })).toBeVisible();

    // «Накопление на цель»: a goal, the amount, the currency (the plan's) — no fund form.
    let dialog = await openGoalsDialog(page);
    await expect(dialog.locator('[data-fund-budget-form]')).toHaveAttribute('data-kind', 'GoalSaving');
    await expect(dialog).not.toContainText(/Кредитор|Дата начала|Связь с кредитом|Стратегия|Приоритет/);
    await expect(dialog.locator('[data-create-goal]')).toHaveAttribute('href', /\/funds\?create=Goal/);
    await chooseOption(dialog, 'fundId', bikeName);
    await expect(dialog.locator('app-select[formcontrolname="currencyId"]').getByRole('combobox')).toHaveText('USD');
    await dialog.locator('[data-budget-amount]').fill('100');
    await shot(page, '127-goal-saving-dialog-1440');
    await dialog.locator('[data-budget-submit] button').click();
    await expect(dialog).toBeHidden();
    const goalRow = page.locator(`[data-editor] [data-row][data-kind="GoalSaving"][data-source="${bike}"]`);
    await expect(goalRow).toContainText(bikeName);

    // «Погашение долгов»: only the amount and the currency.
    dialog = await openGoalsDialog(page);
    await dialog.locator('[data-entry-kind]').selectOption('DebtRepayment');
    await expect(dialog.locator('[data-goal-select]')).toHaveCount(0);
    await expect(dialog).not.toContainText(/Кредитор|Дата начала|Связь с кредитом|Стратегия|Приоритет/);
    await dialog.locator('[data-budget-amount]').fill('100');
    await dialog.locator('[data-budget-submit] button').click();
    await expect(dialog).toBeHidden();
    const debtRow = page.locator('[data-editor] [data-row][data-kind="DebtRepayment"]');
    await expect(debtRow).toContainText('Погашение долгов');
    await expect(goalRow).toBeVisible();

    let saved = (await apiRequest<PlanDto>(page, 'GET', `/financial-plans/${planId}`)).body!;
    const debtKey = saved.template.find((e) => e.kind === 'DebtRepayment')!.sourceId;
    expect(saved.template.filter((e) => e.kind === 'DebtRepayment' || e.kind === 'GoalSaving').map((e) => [e.kind, Number(e.amount), e.currencyId])).toEqual([
      ['GoalSaving', 100, usd],
      ['DebtRepayment', 100, usd],
    ]);

    // March of the debt budget: 0 — only that month is skipped, the template keeps 100.
    await page.locator(`[data-editor] [data-row][data-source="${debtKey}"] [data-cell="2027-03"] button`).click();
    const item = page.locator('[data-item-dialog]');
    await expect(item).toBeVisible();
    await item.locator('[data-amount-input]').fill('0');
    await item.getByRole('button', { name: 'Сохранить' }).click();
    await expect(item).toBeHidden();
    saved = (await apiRequest<PlanDto>(page, 'GET', `/financial-plans/${planId}`)).body!;
    expect(Number(saved.template.find((e) => e.kind === 'DebtRepayment')!.amount)).toBe(100);
    const march = saved.months.find((m) => m.month.startsWith('2027-03'))!;
    expect(Number(march.entries.find((e) => e.kind === 'DebtRepayment')!.amount)).toBe(0);
    expect(Number(saved.months.find((m) => m.month.startsWith('2027-04'))!.entries.find((e) => e.kind === 'DebtRepayment')!.amount)).toBe(100);

    // #126: the queue by priority — A covered in April (March skipped), B in June, past its due date; the goal is not in it.
    const matrix = (await apiRequest<MatrixDto>(page, 'GET', `/reporting/financial-plans/${planId}/matrix`)).body!;
    const mine = matrix.debtQueue.filter((d) => d.fundId === debtA || d.fundId === debtB);
    expect(mine.map((d) => [d.fundId, d.coveredMonth])).toEqual([
      [debtA, '2027-04'],
      [debtB, '2027-06'],
    ]);
    expect(mine[1].overdueRisk).toBe(true);
    expect(matrix.debtQueue.some((d) => d.fundId === bike)).toBe(false);

    await page.reload();
    const queue = page.locator('[data-editor-debt-queue]');
    await expect(queue.locator(`[data-debt="${debtA}"]`)).toContainText('покрытие: апрель 2027');
    await expect(queue.locator(`[data-debt="${debtB}"]`)).toContainText('не успевает к 2027-02-15');
    await shot(page, '127-editor-items-queue-1440');

    // The breakdown of a month: the debt budget in queue order.
    await page.locator(`[data-editor] [data-row][data-source="${debtKey}"] [data-cell="2027-01"] button`).click();
    await expect(item.locator('[data-fund-budget]')).toBeVisible();
    await expect(item.locator(`[data-allocation="${debtA}"]`)).toBeVisible();
    await shot(page, '127-debt-breakdown-1440');
    await item.getByRole('button', { name: 'Отмена' }).click();
    await expect(item).toBeHidden();

    await page.setViewportSize({ width: 390, height: 844 });
    await page.addInitScript(() => localStorage.setItem('lw.theme.preview', '1'));
    for (const theme of catalog.themes) {
      await page.evaluate(({ key, id }) => localStorage.setItem(key, id), { key: catalog.storageKey, id: theme.id });
      await page.goto(`/planning/saved/${planId}?tab=editor&month=2027-01`);
      await expect(page.locator('html')).toHaveAttribute('data-theme-ready', theme.id);
      await expect(page.locator('[data-editor-debt-queue]')).toBeVisible();
      await expectNoHorizontalOverflow(page, `the plan editor in theme ${theme.id}`);
      if (theme.id === catalog.themes[0].id) {
        await shot(page, '127-editor-390');
      }
    }
  } finally {
    await page.evaluate((key) => localStorage.removeItem(key), catalog.storageKey).catch(() => undefined);
    await removePlansNamed(page, PLAN_PREFIX).catch(() => undefined);
    for (const id of funds) {
      await apiRequest(page, 'POST', `/funds/${id}/close`, {}).catch(() => undefined);
    }
  }
});
