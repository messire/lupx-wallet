import { readFileSync } from 'node:fs';
import path from 'node:path';
import type { Page } from '@playwright/test';
import { test, expect, login } from './fixtures';

/**
 * UI v3 themes × main routes (ADR-0015, docs/design/v3/03-theme-system.md «Проверка»): every theme of the registry
 * (src/app/themes/themes.json; unreleased ones through the preview switch `lw.theme.preview = '1'`) on the real app.
 *
 * Per theme: each main route at 1440 and 390 px shows its heading in the page area with no horizontal overflow; the
 * navigation of the theme's shell layout works (desktop links, mobile bottom bar and «Ещё»); a theme switch keeps the
 * URL with its query, and keeps an open create form modal with its draft (ADR-0015 §4); the forecast chart carries
 * `data-slot-part="forecast-chart"` (DOM contract of `analytics.forecast`); no console errors.
 *
 * One test per theme; `login()` reuses the worker's session, so the whole file makes at most one form login
 * (`POST /auth/login` is limited to 5 a minute). Read-only: nothing is created in the shared database.
 */

interface ThemeMeta {
  readonly id: string;
  readonly label: string;
}

const catalog = JSON.parse(readFileSync(path.join(__dirname, '../src/app/themes/themes.json'), 'utf8')) as {
  storageKey: string;
  themes: ThemeMeta[];
};
const THEMES = catalog.themes;

/** Path → its `<h1>` (the section tabs' pages included). */
const ROUTES: readonly { path: string; heading: string }[] = [
  { path: '/dashboard', heading: 'Главная' },
  { path: '/dashboard/liquidity', heading: 'Свободные средства' },
  { path: '/wallets', heading: 'Кошельки' },
  { path: '/operations', heading: 'Операции' },
  { path: '/operations/transfers', heading: 'Переводы' },
  { path: '/planning', heading: 'Финансовый план' },
  { path: '/planning/plan', heading: 'Матрица' },
  { path: '/planning/saved', heading: 'Сохранённые планы' },
  { path: '/planning/calendar', heading: 'Календарь' },
  { path: '/planning/plans', heading: 'Планы' },
  { path: '/planning/budgets', heading: 'Бюджеты' },
  { path: '/planning/spending', heading: 'Планы расходов' },
  { path: '/obligations/loans', heading: 'Кредиты' },
  { path: '/obligations/creditors', heading: 'Кредиторы' },
  { path: '/funds', heading: 'Фонды' },
  { path: '/funds?tab=contributions', heading: 'Фонды' }, // #139: an old link of the removed «Взносы» tab opens «Фонды»
  { path: '/analytics/balance', heading: 'История баланса' },
  { path: '/analytics/total', heading: 'Сумма на дату' },
  { path: '/settings/appearance', heading: 'Оформление' },
  { path: '/settings/time-zone', heading: 'Часовой пояс' },
  { path: '/settings/reference-data', heading: 'Справочники' },
  { path: '/settings/exchange-rates', heading: 'Курсы валют' },
  { path: '/settings/audit', heading: 'Аудит — история изменений' },
];

const DESKTOP = { width: 1440, height: 900 };
const MOBILE = { width: 390, height: 844 };

/** The applied theme's CSS and the lazy shell layout/renderers in view are in place (set by ThemeService). */
async function expectThemeReady(page: Page, themeId: string): Promise<void> {
  await expect(page.locator('html')).toHaveAttribute('data-theme', themeId);
  await expect(page.locator('html')).toHaveAttribute('data-theme-ready', themeId);
}

/** The page's `<h1>` starts with `heading` (a theme renderer may add a suffix, e.g. Noir «Прогноз · экспертиза»). */
async function expectPage(page: Page, themeId: string, heading: string): Promise<void> {
  await expectThemeReady(page, themeId);
  const name = new RegExp(`^${heading.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')}`);
  await expect(page.locator('#main-content').getByRole('heading', { level: 1, name }).first()).toBeVisible();
}

async function expectNoHorizontalOverflow(page: Page, where: string): Promise<void> {
  const { scrollWidth, clientWidth, culprits } = await page.evaluate(() => {
    const width = document.documentElement.clientWidth;
    const found: string[] = [];
    if (document.documentElement.scrollWidth > width) {
      // The innermost elements past the right edge, to name the cause in the failure message.
      for (const element of Array.from(document.querySelectorAll<HTMLElement>('body *'))) {
        const box = element.getBoundingClientRect();
        if (box.width === 0 || box.right <= width + 1) continue;
        if (Array.from(element.children).some((child) => child.getBoundingClientRect().right > width + 1)) continue;
        const classes = typeof element.className === 'string' ? element.className.trim().replace(/\s+/g, '.') : '';
        const text = (element.textContent ?? '').trim().replace(/\s+/g, ' ').slice(0, 60);
        found.push(`${element.tagName.toLowerCase()}${classes ? `.${classes}` : ''} right=${Math.round(box.right)} «${text}»`);
        if (found.length >= 6) break;
      }
    }
    return { scrollWidth: document.documentElement.scrollWidth, clientWidth: width, culprits: found };
  });
  expect(scrollWidth, `horizontal overflow on ${where}: ${culprits.join('; ')}`).toBeLessThanOrEqual(clientWidth);
}

/** Clicks the first visible link to `href` of the shell layout (not one of the page area). */
async function clickShellLink(page: Page, href: string): Promise<void> {
  const link = await page.evaluateHandle((target) => {
    return (
      Array.from(document.querySelectorAll<HTMLAnchorElement>(`a[href="${target}"]`)).find(
        (a) => !a.closest('#main-content') && a.getClientRects().length > 0 && getComputedStyle(a).visibility !== 'hidden',
      ) ?? null
    );
  }, href);
  const element = link.asElement();
  expect(element, `a visible shell link to ${href}`).not.toBeNull();
  await element!.click();
}

/** The visible trigger of a shell menu (`data-menu-trigger`, contract of `shell.layout`). */
function menuTrigger(page: Page, menu: 'theme' | 'more' | 'add') {
  return page.locator(`[data-menu-trigger="${menu}"]`).filter({ visible: true }).first();
}

for (const [index, theme] of THEMES.entries()) {
  const next = THEMES[(index + 1) % THEMES.length];

  test(`тема ${theme.id}: основные маршруты, навигация, смена темы с открытой формой`, async ({ page }) => {
    test.setTimeout(240_000);
    const consoleErrors: string[] = [];
    page.on('console', (message) => {
      // Network failures (e.g. reporting's 404 without a primary wallet) are logged by the browser itself.
      if (message.type() === 'error' && !message.text().startsWith('Failed to load resource')) {
        consoleErrors.push(message.text());
      }
    });
    page.on('pageerror', (error) => consoleErrors.push(String(error)));
    await page.addInitScript(() => localStorage.setItem('lw.theme.preview', '1'));

    await page.setViewportSize(DESKTOP);
    await login(page);
    await page.evaluate(({ key, id }) => localStorage.setItem(key, id), { key: catalog.storageKey, id: theme.id });

    for (const viewport of [DESKTOP, MOBILE]) {
      await page.setViewportSize(viewport);
      for (const route of ROUTES) {
        await page.goto(route.path);
        await expectPage(page, theme.id, route.heading);
        await expectNoHorizontalOverflow(page, `${route.path} at ${viewport.width}px`);
        if (route.path === '/planning' && (await page.locator('#forecast-chart-heading').count()) > 0) {
          // DOM contract of `analytics.forecast`: the chart (any theme drawing) carries the stable test hook.
          await expect(page.locator('#main-content [data-slot-part="forecast-chart"]')).toHaveCount(1);
        }
      }
    }

    // Desktop navigation of the theme's layout.
    await page.setViewportSize(DESKTOP);
    await page.goto('/dashboard');
    await expectPage(page, theme.id, 'Главная');
    await clickShellLink(page, '/funds');
    await expect(page).toHaveURL(/\/funds$/);
    await expectPage(page, theme.id, 'Фонды');
    await clickShellLink(page, '/wallets');
    await expect(page).toHaveURL(/\/wallets$/);
    await expectPage(page, theme.id, 'Кошельки');

    // Mobile: the bottom bar and the «Ещё» sheet.
    await page.setViewportSize(MOBILE);
    await page.goto('/dashboard');
    await expectPage(page, theme.id, 'Главная');
    await clickShellLink(page, '/operations');
    await expect(page).toHaveURL(/\/operations$/);
    await expectPage(page, theme.id, 'Операции');
    await menuTrigger(page, 'more').click();
    const more = page.locator('#more-menu');
    await expect(more).toBeVisible();
    await more.locator('a[href="/funds"]').click();
    await expect(page).toHaveURL(/\/funds$/);
    await expectPage(page, theme.id, 'Фонды');

    // A theme switch from the menu keeps the route and its query.
    await page.setViewportSize(DESKTOP);
    const auditPath = '/settings/audit?entityType=Wallet&entityId=00000000-0000-0000-0000-000000000000';
    await page.goto(auditPath);
    await expectPage(page, theme.id, 'Аудит — история изменений');
    await menuTrigger(page, 'theme').click();
    await page.locator('#theme-menu').getByRole('button', { name: next.label }).first().click();
    await expectPage(page, next.id, 'Аудит — история изменений');
    expect(new URL(page.url()).pathname + new URL(page.url()).search).toBe(auditPath);
    await expect(page.locator('#main-content').getByRole('heading', { level: 1 }).first()).toBeVisible();

    // A theme switch with an open create form (the dialog makes the shell inert, so the menu is clicked from script —
    // the same ThemeService call a user's choice makes): the form stays open and modal, the draft and the query stay.
    await page.evaluate(({ key, id }) => localStorage.setItem(key, id), { key: catalog.storageKey, id: theme.id });
    const operationsPath = '/operations?dateFrom=2026-01-01';
    await page.goto(operationsPath);
    await expectPage(page, theme.id, 'Операции');
    await page.locator('#main-content').getByRole('button', { name: 'Добавить операцию' }).first().click();
    const dialog = page.getByRole('dialog', { name: 'Новая операция' });
    await expect(dialog).toBeVisible();
    const amount = dialog.locator('input[formcontrolname="amount"]');
    await amount.fill('123.45');
    await page.evaluate(() => (document.querySelector('[data-menu-trigger="theme"]') as HTMLElement | null)?.click());
    await expect(page.locator('#theme-menu button').first()).toBeAttached();
    await page.evaluate((label) => {
      const option = Array.from(document.querySelectorAll<HTMLButtonElement>('#theme-menu button')).find((button) =>
        button.textContent?.includes(label),
      );
      option?.click();
    }, next.label);
    await expectThemeReady(page, next.id);
    await expect(dialog).toBeVisible();
    await expect.poll(() => dialog.evaluate((element) => element.matches(':modal'))).toBe(true);
    await expect(amount).toHaveValue('123.45');
    expect(new URL(page.url()).pathname + new URL(page.url()).search).toBe(operationsPath);

    expect(consoleErrors, 'console errors').toEqual([]);
  });
}
