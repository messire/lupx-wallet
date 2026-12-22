import { readFileSync } from 'node:fs';
import path from 'node:path';
import type { Locator, Page, Route } from '@playwright/test';
import { test, expect, login, apiRequest, archiveOpenPlansOverlapping, removePlansNamed } from './fixtures';

/**
 * Release blocker #100 on the real API: the cabinet of a saved plan follows the route, not the order of the answers. Plan A's
 * GET is held back 2.5 s; back to A and forward to B — B answers first, A late: only B is shown and the editor's command goes
 * to B. The tab lives in the URL (`?tab=revisions` — «История изменений» survives a reload). #114: A is the plan of the business
 * date's month, B of the next one (one open plan per month and scope). More than 100 expense categories (105 created
 * here) are all offered in «Связать существующую» (#116), the linked 105th keeps its name after a reload; a failed load of the sources is an
 * error with «Повторить», not «Источник недоступен». Every theme at 1440 and 390 px shows the editor without horizontal
 * overflow. The plans and the categories are removed at the end.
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
}

const PLAN_PREFIX = 'E2E #100';
const CATEGORY_PREFIX = 'E2E #100 категория';
const CATEGORY_COUNT = 105;

async function removeTestPlans(page: Page): Promise<void> {
  await removePlansNamed(page, PLAN_PREFIX);
}

async function removeTestCategories(page: Page): Promise<void> {
  let cursor: string | null = null;
  const ids: string[] = [];
  do {
    const result: { body: { data: { id: string; name: string }[]; pagination: { nextCursor: string | null } } | null } = await apiRequest(
      page,
      'GET',
      `/expense-categories?limit=100${cursor ? `&cursor=${encodeURIComponent(cursor)}` : ''}`,
    );
    ids.push(...(result.body?.data ?? []).filter((c) => c.name.startsWith(CATEGORY_PREFIX)).map((c) => c.id));
    cursor = result.body?.pagination.nextCursor ?? null;
  } while (cursor);
  for (const id of ids) {
    await apiRequest(page, 'DELETE', `/expense-categories/${id}`).catch(() => undefined);
  }
}

/** An in-app navigation (the router follows `popstate`), so the cabinet component is reused as on back/forward. */
async function routerNavigate(page: Page, url: string): Promise<void> {
  await page.evaluate((target) => {
    history.pushState(null, '', target);
    window.dispatchEvent(new PopStateEvent('popstate', { state: null }));
  }, url);
}

async function expectNoHorizontalOverflow(page: Page, where: string): Promise<void> {
  const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
  expect(overflow, `horizontal overflow on ${where}`).toBeLessThanOrEqual(0);
}

function lastDay(month: string): string {
  const [year, number] = month.split('-').map(Number);
  return `${month}-${String(new Date(Date.UTC(year, number, 0)).getUTCDate()).padStart(2, '0')}`;
}

/** «+ Лимит» → «Бюджетная категория» → «Связать существующую» of the editor (#116); returns the drawer. */
async function openCategoryLink(page: Page): Promise<Locator> {
  await page.locator('[data-editor] [data-add="Everyday"]').first().click();
  const dialog = page.locator('[data-entry-dialog]');
  await expect(dialog).toBeVisible();
  await dialog.locator('[data-entry-kind]').selectOption('BudgetCategory');
  await dialog.locator('[data-mode="link"]').click();
  return dialog;
}

test.beforeEach(async ({ page }) => {
  await login(page);
});

test('Кабинет плана #100: переключение A→B с задержкой ответа, вкладка в URL, >100 источников, ошибка загрузки, темы и 390 px', async ({ page }) => {
  test.setTimeout(300_000);
  await removeTestPlans(page);
  await removeTestCategories(page);

  const daily = await apiRequest<{ asOf: string; currencyId: string }>(page, 'GET', '/reporting/daily-finance');
  expect(daily.status, 'the e2e user needs a primary wallet').toBe(200);
  const { asOf, currencyId } = daily.body!;
  const month = asOf.slice(0, 7);
  const [year, number] = month.split('-').map(Number);
  const next = number === 12 ? `${year + 1}-01` : `${year}-${String(number + 1).padStart(2, '0')}`;
  const stamp = Date.now();
  await archiveOpenPlansOverlapping(page, `${month}-01`, lastDay(next));

  try {
    const create = async (suffix: string, planMonth: string): Promise<SavedPlanDto> => {
      const created = await apiRequest<SavedPlanDto>(page, 'POST', '/financial-plans', {
        name: `${PLAN_PREFIX} ${suffix} ${stamp}`,
        from: `${planMonth}-01`,
        to: lastDay(planMonth),
        currencyId,
      });
      expect(created.status, JSON.stringify(created.body)).toBe(201);
      return created.body!;
    };
    const planA = await create('A', month);
    const planB = await create('B', next);

    // ---- 105 sources: more than one page of 100 ----
    const categoryIds: string[] = [];
    for (let index = 1; index <= CATEGORY_COUNT; index++) {
      const category = await apiRequest<{ id: string }>(page, 'POST', '/expense-categories', {
        name: `${CATEGORY_PREFIX} ${String(index).padStart(3, '0')} ${stamp}`,
        operationTypeIds: [],
      });
      expect(category.status, JSON.stringify(category.body)).toBe(201);
      categoryIds.push(category.body!.id);
    }
    const lastName = `${CATEGORY_PREFIX} ${String(CATEGORY_COUNT).padStart(3, '0')} ${stamp}`;

    // ---- A→B with A answering late: only B, commands go to B ----
    await page.goto(`/planning/saved/${planA.id}`);
    await expect(page.getByRole('heading', { level: 1, name: planA.name })).toBeVisible();
    await routerNavigate(page, `/planning/saved/${planB.id}`);
    await expect(page.getByRole('heading', { level: 1, name: planB.name })).toBeVisible();

    let lateAnswers = 0;
    const holdA = async (route: Route): Promise<void> => {
      if (route.request().method() !== 'GET') {
        await route.continue();
        return;
      }
      await new Promise((resolve) => setTimeout(resolve, 2500));
      lateAnswers++;
      await route.continue().catch(() => undefined);
    };
    await page.route(`**/api/v1/financial-plans/${planA.id}`, holdA);
    await page.goBack();
    await expect(page).toHaveURL(new RegExp(`/planning/saved/${planA.id}`));
    await page.goForward();
    await expect(page).toHaveURL(new RegExp(`/planning/saved/${planB.id}`));
    await expect(page.getByRole('heading', { level: 1, name: planB.name })).toBeVisible();
    await expect.poll(() => lateAnswers, { timeout: 10_000 }).toBe(1);
    await page.waitForTimeout(300);
    await expect(page.getByRole('heading', { level: 1 })).toHaveText(planB.name);
    await page.unroute(`**/api/v1/financial-plans/${planA.id}`, holdA);

    // ---- The tab is the URL's: a legacy ?tab=revisions opens the history (#116), a reload keeps it ----
    await page.goto(`/planning/saved/${planB.id}?tab=revisions`);
    await expect(page).toHaveURL(/tab=history/);
    await page.reload();
    await expect(page.locator('[data-tab="history"]')).toHaveAttribute('aria-pressed', 'true');
    await expect(page.locator('[data-history-entry="1"]')).toContainText('1 · Создан');

    // ---- Every one of the 105 sources is offered; the 105th, linked, keeps its name ----
    await page.goto(`/planning/saved/${planB.id}?tab=editor`);
    const dialog = await openCategoryLink(page);
    await expect(dialog.locator('[data-option]', { hasText: CATEGORY_PREFIX })).toHaveCount(CATEGORY_COUNT);
    await dialog.locator(`[data-option="${categoryIds[CATEGORY_COUNT - 1]}"]`).click();
    await dialog.locator('[data-limit-amount]').fill('100');
    const save = page.waitForRequest((request) => request.method() === 'PUT' && request.url().includes('/template'));
    await dialog.locator('[data-link-submit] button').click();
    expect((await save).url()).toContain(`/financial-plans/${planB.id}/template`);
    await expect(dialog).toBeHidden();
    const linked = page.locator(`[data-editor] [data-row][data-source="${categoryIds[CATEGORY_COUNT - 1]}"]`);
    await expect(linked).toContainText(lastName);
    await page.reload();
    await expect(linked).toContainText(lastName);

    // ---- A failed load of the sources is an error with retry, not «Источник недоступен» ----
    const failCategories = (route: Route): Promise<void> => route.fulfill({ status: 503, contentType: 'application/problem+json', body: '{"title":"Unavailable"}' });
    await page.route('**/api/v1/expense-categories**', failCategories);
    await page.reload();
    await expect(page.locator('[data-sources-error]').first()).toBeVisible();
    await expect(linked).not.toContainText('Источник недоступен');
    await page.unroute('**/api/v1/expense-categories**', failCategories);
    await page.locator('[data-sources-error]').first().getByRole('button', { name: 'Повторить' }).click();
    await expect(page.locator('[data-sources-error]')).toHaveCount(0);
    await expect(linked).toContainText(lastName);

    // ---- Every theme at 1440 and 390 px ----
    await page.addInitScript(() => localStorage.setItem('lw.theme.preview', '1'));
    for (const theme of catalog.themes) {
      await page.evaluate(({ key, id }) => localStorage.setItem(key, id), { key: catalog.storageKey, id: theme.id });
      for (const viewport of [{ width: 1440, height: 900 }, { width: 390, height: 844 }]) {
        await page.setViewportSize(viewport);
        await page.goto(`/planning/saved/${planB.id}?tab=editor`);
        await expect(page.locator('html')).toHaveAttribute('data-theme-ready', theme.id);
        await expect(linked).toContainText(lastName);
        await expectNoHorizontalOverflow(page, `editor · ${theme.id} · ${viewport.width}px`);
        const themed = await openCategoryLink(page);
        await expect(themed.locator('[data-option]', { hasText: CATEGORY_PREFIX })).toHaveCount(CATEGORY_COUNT);
        await expectNoHorizontalOverflow(page, `source dialog · ${theme.id} · ${viewport.width}px`);
      }
    }
  } finally {
    await page.unrouteAll({ behavior: 'ignoreErrors' });
    await page.evaluate(({ key }) => localStorage.removeItem(key), { key: catalog.storageKey }).catch(() => undefined);
    await removeTestPlans(page);
    await removeTestCategories(page);
  }
});
