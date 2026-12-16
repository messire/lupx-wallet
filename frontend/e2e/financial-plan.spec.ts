import { readFileSync } from 'node:fs';
import path from 'node:path';
import type { Page } from '@playwright/test';
import { test, expect, login, apiRequest, archiveOpenPlansOverlapping, chooseOption, ensureOperationType, removePlansNamed } from './fixtures';

/**
 * Сохранённый финансовый план (ADR-0020 §5, ADR-0024, R4, issues #80/#114) on the real API: create a plan on «Планирование →
 * Сохранённые планы» — it is open at once (no activation); a second plan over the same month is refused with the overlap
 * message; add an everyday assignment in the «Редактор» tab (R5), see its B on the main page's daily limit, read the
 * automatic history; the plan page in every theme at 1440 and 390 px without horizontal overflow. The plan is archived and
 * deleted at the end, so the shared database keeps no open plan of this test.
 */

interface ThemeMeta {
  readonly id: string;
  readonly label: string;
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
}

interface DailyFinanceDto {
  asOf: string;
  currencyId: string;
  assignedBudget: { status: string; planId: string | null; amount: { amount: string } | null };
}

const PLAN_PREFIX = 'E2E Сохранённый план';

async function plans(page: Page): Promise<SavedPlanDto[]> {
  const result = await apiRequest<SavedPlanDto[]>(page, 'GET', '/financial-plans');
  expect(result.status).toBe(200);
  return result.body!;
}

/** Archives and deletes the plans of this test left by an earlier run. */
async function removeTestPlans(page: Page): Promise<void> {
  await removePlansNamed(page, PLAN_PREFIX);
}

async function expectNoHorizontalOverflow(page: Page, where: string): Promise<void> {
  const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
  expect(overflow, `horizontal overflow on ${where}`).toBeLessThanOrEqual(0);
}

test.beforeEach(async ({ page }) => {
  await login(page);
});

test('Сохранённый план: создание открытым, 409 пересечения, назначение, B на главной, история, все темы и 390 px', async ({ page }) => {
  test.setTimeout(240_000);
  await removeTestPlans(page);
  const typeName = 'E2E План повседневное';
  await ensureOperationType(page, typeName, 'Расход');

  const daily = await apiRequest<DailyFinanceDto>(page, 'GET', '/reporting/daily-finance');
  expect(daily.status, 'the e2e user needs a primary wallet').toBe(200);
  const { asOf, currencyId } = daily.body!;
  const currencies = await apiRequest<{ data: { id: string; code: string }[] }>(page, 'GET', '/currencies?limit=100');
  const code = currencies.body!.data.find((c) => c.id === currencyId)!.code;
  const month = asOf.slice(0, 7);
  const name = `${PLAN_PREFIX} ${Date.now()}`;

  // #114: one open plan per month and scope — the month of the test is freed in the shared database first.
  await archiveOpenPlansOverlapping(page, `${month}-01`, `${month}-01`);

  let planId: string | null = null;
  try {
    // ---- Create ----
    await page.goto('/planning/saved');
    await expect(page.getByRole('heading', { level: 1, name: 'Сохранённые планы' })).toBeVisible();
    await page.getByRole('button', { name: 'Новый план' }).click();
    const dialog = page.getByRole('dialog', { name: 'Новый финансовый план' });
    await dialog.locator('input[formcontrolname="name"]').fill(name);
    await dialog.locator('input[formcontrolname="fromMonth"]').fill(month);
    await dialog.locator('input[formcontrolname="toMonth"]').fill(month);
    await chooseOption(dialog, 'currencyId', code);
    const [created] = await Promise.all([
      page.waitForResponse((res) => res.request().method() === 'POST' && new URL(res.url()).pathname === '/api/v1/financial-plans'),
      dialog.getByRole('button', { name: 'Создать' }).click(),
    ]);
    expect(created.status()).toBe(201);
    planId = ((await created.json()) as SavedPlanDto).id;
    await expect(page).toHaveURL(new RegExp(`/planning/saved/${planId}$`));
    await expect(page.getByRole('heading', { level: 1, name })).toBeVisible();
    await expect(page.locator('[data-plan-status]')).toHaveText('Открыт');
    await expect(page.getByRole('button', { name: 'Активировать' })).toHaveCount(0);
    await expect(page.getByRole('button', { name: 'Утвердить' })).toHaveCount(0);

    // ---- A second plan over the same month: 409 with the name of the plan it overlaps ----
    await page.goto('/planning/saved');
    await page.getByRole('button', { name: 'Новый план' }).click();
    const second = page.getByRole('dialog', { name: 'Новый финансовый план' });
    await second.locator('input[formcontrolname="name"]').fill(`${PLAN_PREFIX} второй`);
    await second.locator('input[formcontrolname="fromMonth"]').fill(month);
    await second.locator('input[formcontrolname="toMonth"]').fill(month);
    await chooseOption(second, 'currencyId', code);
    const [refused] = await Promise.all([
      page.waitForResponse((res) => res.request().method() === 'POST' && new URL(res.url()).pathname === '/api/v1/financial-plans'),
      second.getByRole('button', { name: 'Создать' }).click(),
    ]);
    expect(refused.status()).toBe(409);
    await expect(second).toContainText(`Пересекается с планом «${name}»`);
    await second.getByRole('button', { name: 'Отмена' }).click();
    await page.goto(`/planning/saved/${planId}`);
    await expect(page.getByRole('heading', { level: 1, name })).toBeVisible();

    // ---- Everyday assignment ----
    await page.getByRole('tab', { name: 'Редактор' }).click();
    await page.locator('[data-editor-template]').getByRole('button', { name: 'Назначение' }).click();
    const assignment = page.getByRole('dialog', { name: 'Повседневное назначение' });
    await assignment.locator('input[formcontrolname="name"]').fill('Еда');
    await assignment.locator('input[formcontrolname="amount"]').fill('300');
    await assignment.getByLabel(typeName).check();
    await assignment.getByRole('button', { name: 'Сохранить' }).click();
    await expect(assignment).toBeHidden();
    const entry = page.locator('[data-template-entry][data-kind="Everyday"]');
    await expect(entry).toHaveCount(1);
    await expect(entry).toContainText(typeName);
    await page.getByRole('tab', { name: 'Матрица' }).click();
    await expect(page.locator(`tr[data-month="${month}"]`).first()).toBeVisible();

    // ---- The plan applies at once: the only open plan of the month ----
    const after = await plans(page);
    expect(after.filter((p) => p.status === 'Open').map((p) => p.id)).toContain(planId);

    // ---- B on the main page: the server status and amount as is ----
    const withPlan = (await apiRequest<DailyFinanceDto>(page, 'GET', '/reporting/daily-finance')).body!;
    expect(withPlan.assignedBudget.planId).toBe(planId);
    await page.goto('/dashboard');
    const line = page.locator('[data-metric="assigned-budget"]');
    await expect(line).toContainText(`План «${name}»`);
    if (withPlan.assignedBudget.status === 'Applied') {
      await expect(line).toContainText('Остаток назначенного');
    }
    await line.click();
    await expect(page).toHaveURL(new RegExp(`/planning/saved/${planId}$`));

    // ---- The automatic history: created, then the template ----
    await page.getByRole('tab', { name: 'История изменений' }).click();
    await expect(page.getByRole('button', { name: '1 · Создан' })).toBeVisible();
    await page.getByRole('button', { name: '2 · Шаблон' }).click();
    await expect(page.locator('[data-revision]')).toContainText('2 · Шаблон');

    // ---- Every theme at 1440 and 390 px: the plan page and the list without horizontal overflow ----
    await page.addInitScript(() => localStorage.setItem('lw.theme.preview', '1'));
    for (const theme of catalog.themes) {
      await page.evaluate(({ key, id }) => localStorage.setItem(key, id), { key: catalog.storageKey, id: theme.id });
      for (const viewport of [{ width: 1440, height: 900 }, { width: 390, height: 844 }]) {
        await page.setViewportSize(viewport);
        for (const route of [`/planning/saved/${planId}`, '/planning/saved']) {
          await page.goto(route);
          await expect(page.locator('html')).toHaveAttribute('data-theme-ready', theme.id);
          await expect(page.locator('#main-content').getByRole('heading', { level: 1 }).first()).toBeVisible();
          if (route !== '/planning/saved') {
            await expect(page.locator(`tr[data-month="${month}"]`).first()).toBeVisible();
          }
          await expectNoHorizontalOverflow(page, `${route} · ${theme.id} · ${viewport.width}px`);
        }
      }
    }
  } finally {
    await page.evaluate(({ key }) => localStorage.removeItem(key), { key: catalog.storageKey });
    await removeTestPlans(page);
  }
});
