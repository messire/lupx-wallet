import type { Locator, Page, Route } from '@playwright/test';
import { test, expect, login, apiRequest, ensureCurrency } from './fixtures';

/**
 * Навигация R6 (ADR-0020 §6, issue #82) on the real app: the sidebar shows the groups «Повседневное», «Управление»,
 * «Стратегия» and «Настройки»; exactly one item is current on every URL (also on `/planning/budgets` next to
 * «Финансовый план» on `/planning`); «Цели и обязательства» joins funds and loans as tabs, «Бюджеты и планы расходов» —
 * budgets and spending plans. Old URLs with their query and `:id` deep links open the same pages; back/forward and a
 * reload keep the page and the current item; the audit «Открыть запись» of a fund opens it. At 390 px the bottom bar
 * and «Ещё» reach the moved sections. Read-only except one fund for the audit link (closed at the end).
 */

const DESKTOP = { width: 1440, height: 900 };
const MOBILE = { width: 390, height: 844 };

function sidebar(page: Page): Locator {
  return page.getByRole('navigation', { name: 'Разделы приложения' }).filter({ visible: true }).first();
}

/** The labels of the current items of the visible main navigation (must be exactly one). */
async function expectCurrent(page: Page, label: string): Promise<void> {
  const current = sidebar(page).locator('a[aria-current="page"]');
  if (label === 'Настройки') {
    // Settings sit below the main navigation: none of the sections is current.
    await expect(current).toHaveCount(0);
    await expect(page.locator('a[title="Настройки"]').filter({ visible: true }).first()).toHaveAttribute('aria-current', 'page');
    return;
  }
  await expect(current).toHaveCount(1);
  await expect(current).toHaveAttribute('title', label);
}

function tabs(page: Page, section: string): Locator {
  return page.getByRole('navigation', { name: `Вкладки раздела «${section}»` });
}

function path(page: Page): string {
  const url = new URL(page.url());
  return url.pathname + url.search;
}

test.beforeEach(async ({ page }) => {
  await page.setViewportSize(DESKTOP);
  await login(page);
});

test('группы навигации, один активный пункт, вкладки объединённых разделов, назад/вперёд и обновление', async ({ page }) => {
  await page.goto('/dashboard');
  const nav = sidebar(page);
  for (const [group, items] of [
    ['Повседневное', ['Главная', 'Операции', 'Кошельки']],
    ['Управление', ['Цели и обязательства', 'Бюджеты и планы расходов']],
    ['Стратегия', ['Финансовый план', 'Аналитика']],
  ] as const) {
    const links = nav.getByRole('group', { name: group }).getByRole('link');
    await expect(links).toHaveCount(items.length);
    for (const [index, item] of items.entries()) {
      await expect(links.nth(index)).toHaveAttribute('title', item);
    }
  }
  await expect(page.getByRole('link', { name: 'Настройки' }).filter({ visible: true }).first()).toBeVisible();
  await expectCurrent(page, 'Главная');

  // «Бюджеты и планы расходов»: its own tabs over the old /planning URLs; «Финансовый план» is not current there.
  await nav.getByRole('link', { name: 'Бюджеты и планы расходов' }).click();
  await expect(page).toHaveURL(/\/planning\/budgets$/);
  await expectCurrent(page, 'Бюджеты и планы расходов');
  await expect(tabs(page, 'Бюджеты и планы расходов').getByRole('link', { name: 'Бюджеты' })).toHaveAttribute('aria-current', 'page');
  await tabs(page, 'Бюджеты и планы расходов').getByRole('link', { name: 'Планы расходов' }).click();
  await expect(page).toHaveURL(/\/planning\/spending$/);
  await expect(page.getByRole('heading', { level: 1, name: 'Планы расходов' })).toBeVisible();
  await expectCurrent(page, 'Бюджеты и планы расходов');

  // «Финансовый план»: Обзор, Матрица, Сохранённые планы, Календарь, Планы — no budgets tab.
  await nav.getByRole('link', { name: 'Финансовый план' }).click();
  await expect(page).toHaveURL(/\/planning$/);
  await expect(page.getByRole('heading', { level: 1, name: 'Финансовый план' })).toBeVisible();
  await expectCurrent(page, 'Финансовый план');
  await expect(tabs(page, 'Финансовый план').getByRole('link')).toHaveText(['Обзор', 'Матрица', 'Сохранённые планы', 'Календарь', 'Планы']);
  await tabs(page, 'Финансовый план').getByRole('link', { name: 'Матрица' }).click();
  await expect(page).toHaveURL(/\/planning\/plan/);
  await expectCurrent(page, 'Финансовый план');

  // Back/forward across the two sections that share /planning.
  await page.goBack();
  await expect(page).toHaveURL(/\/planning$/);
  await page.goBack();
  await expect(page).toHaveURL(/\/planning\/spending$/);
  await expectCurrent(page, 'Бюджеты и планы расходов');
  await page.goForward();
  await expect(page).toHaveURL(/\/planning$/);
  await expectCurrent(page, 'Финансовый план');

  // «Цели и обязательства»: Фонды, Кредиты as tabs of one section (#140: no «Кредиторы»).
  await nav.getByRole('link', { name: 'Цели и обязательства' }).click();
  await expect(page).toHaveURL(/\/funds$/);
  await expectCurrent(page, 'Цели и обязательства');
  const goals = tabs(page, 'Цели и обязательства');
  await expect(goals.getByRole('link')).toHaveText(['Фонды', 'Кредиты']);
  await goals.getByRole('link', { name: 'Кредиты' }).click();
  await expect(page).toHaveURL(/\/obligations\/loans$/);
  await expect(page.getByRole('heading', { level: 1, name: 'Кредиты' })).toBeVisible();
  await expectCurrent(page, 'Цели и обязательства');
  await expect(goals.getByRole('link', { name: 'Кредиты' })).toHaveAttribute('aria-current', 'page');

  // A reload keeps the page, its section tab and the current item.
  await page.reload();
  await expect(page).toHaveURL(/\/obligations\/loans$/);
  await expectCurrent(page, 'Цели и обязательства');
  await page.goBack();
  await expect(page).toHaveURL(/\/funds$/);
  await expect(goals.getByRole('link', { name: 'Фонды' })).toHaveAttribute('aria-current', 'page');
});

test('старые URL, query и deep links ведут туда же; ссылка аудита на фонд; мобильная навигация', async ({ page }) => {
  const legacy: [string, RegExp, string][] = [
    ['/budgets?month=2026-12', /^\/planning\/budgets\?month=2026-12$/, 'Бюджеты и планы расходов'],
    ['/planning/spending/00000000-0000-0000-0000-000000000000', /^\/planning\/spending\/0{8}-0{4}-0{4}-0{4}-0{12}$/, 'Бюджеты и планы расходов'],
    ['/debts?debtId=d-1', /^\/funds\?fundId=d-1&from=debt$/, 'Цели и обязательства'],
    ['/loans?creditorName=c-1', /^\/obligations\/loans\?creditorName=c-1$/, 'Цели и обязательства'],
    ['/obligations/creditors', /^\/obligations\/loans$/, 'Цели и обязательства'],
    ['/obligations', /^\/obligations\/loans$/, 'Цели и обязательства'],
    ['/forecast?months=6', /^\/planning\?period=6$/, 'Финансовый план'],
    ['/analytics/forecast?months=12&currencyId=c-1', /^\/planning\?currencyId=c-1&period=12$/, 'Финансовый план'],
    ['/planning?planId=p-1&month=2026-12', /^\/planning\/plans\?planId=p-1&month=2026-12$/, 'Финансовый план'],
    ['/planning/saved', /^\/planning\/saved$/, 'Финансовый план'],
    ['/free-funds', /^\/dashboard\/liquidity$/, 'Главная'],
    ['/transfers', /^\/operations\/transfers$/, 'Операции'],
    ['/balance-history', /^\/analytics\/balance$/, 'Аналитика'],
  ];
  for (const [from, to, current] of legacy) {
    if (from.includes('planId=')) {
      continue;
    }
    await page.goto(from);
    await expect.poll(() => path(page), from).toMatch(to);
    await expectCurrent(page, current);
  }

  // `/planning?planId=…` keeps its query through the redirect. The plans tab drops a planId that is not in the loaded list
  // («План не найден»), so the list is held until the redirect is checked, then released for that outcome.
  const releaseList: (() => void)[] = [];
  const holdList = async (route: Route): Promise<void> => {
    if (route.request().method() !== 'GET') {
      return route.continue();
    }
    await new Promise<void>((resolve) => releaseList.push(resolve));
    await route.continue().catch(() => undefined);
  };
  const planList = (url: URL): boolean => url.pathname === '/api/v1/planned-transactions';
  await page.route(planList, holdList);
  await page.goto('/planning?planId=p-1&month=2026-12');
  await expect.poll(() => path(page), 'planId').toMatch(/^\/planning\/plans\?planId=p-1&month=2026-12$/);
  await expectCurrent(page, 'Финансовый план');
  await expect.poll(() => releaseList.length).toBeGreaterThan(0);
  releaseList.splice(0).forEach((release) => release());
  await page.unroute(planList, holdList);
  await expect.poll(() => path(page), 'unknown planId dropped').toMatch(/^\/planning\/plans\?month=2026-12$/);
  await expect(page.getByText('План не найден')).toBeVisible();
  await expectCurrent(page, 'Финансовый план');

  // The audit deep link of a fund («Открыть запись») opens it in «Цели и обязательства».
  await ensureCurrency(page, 'USD');
  const { body: currencies } = await apiRequest<{ data: { id: string; code: string }[] }>(page, 'GET', '/currencies?limit=100');
  const currency = currencies!.data.find((c) => c.code === 'USD')!;
  const fund = await apiRequest<{ id: string }>(page, 'POST', '/funds', { name: `E2E R6 навигация ${Date.now()}`, targetAmount: '100', currencyId: currency.id });
  expect(fund.status).toBe(201);
  try {
    await page.goto(`/audit?entityType=Fund&entityId=${fund.body!.id}`);
    await expect(page).toHaveURL(new RegExp(`/settings/audit\\?entityType=Fund&entityId=${fund.body!.id}$`));
    await expectCurrent(page, 'Настройки');
    await page.getByRole('link', { name: 'Открыть запись' }).click();
    await expect(page).toHaveURL(new RegExp(`/funds\\?fundId=${fund.body!.id}$`));
    await expectCurrent(page, 'Цели и обязательства');
    await page.goBack();
    await expect(page).toHaveURL(/\/settings\/audit\?entityType=Fund/);
  } finally {
    await apiRequest(page, 'POST', `/funds/${fund.body!.id}/close`, {});
  }

  // 390 px: Главная, Операции, Кошельки, План + «Ещё» with the other sections; no horizontal overflow.
  await page.setViewportSize(MOBILE);
  await page.goto('/dashboard');
  const bottom = sidebar(page);
  await expect(bottom.getByRole('link')).toHaveText(['Главная', 'Операции', 'Кошельки', 'План']);
  await page.locator('[data-menu-trigger="more"]').filter({ visible: true }).first().click();
  const more = page.locator('#more-menu');
  await expect(more.getByRole('link')).toHaveText(['Цели и обязательства', 'Бюджеты и планы расходов', 'Аналитика', 'Настройки']);
  await more.getByRole('link', { name: 'Бюджеты и планы расходов' }).click();
  await expect(page).toHaveURL(/\/planning\/budgets$/);
  await expect(page.locator('[data-menu-trigger="more"]').filter({ visible: true }).first()).toHaveClass(/is-active/);
  const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
  expect(overflow).toBeLessThanOrEqual(0);
});
