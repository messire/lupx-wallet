import { readFileSync } from 'node:fs';
import path from 'node:path';
import { Locator, Page } from '@playwright/test';
import { test, expect, login, apiRequest, ensureAvailableCurrency, isoDateDaysAgo } from './fixtures';

/**
 * Issue #163 — «Кошельки»: compact rows on the left, one detail panel of the selected wallet on the right (the «Стало»
 * layout), on the real API.
 *
 * 1. Numbers of the panel (ADR-0032 §5, rates entered by hand): 1000 USD with a whole-wallet reserve of 300 EUR — «Свободно»
 *    670 USD at 1.10 and 655 USD at 1.15 (the reserve is revalued, not subtracted twice); 340 USD with the same reserve —
 *    «Дефицит обеспечения» 5 USD at 1.15. The position keeps «Весь кошелёк» and its nominal 300 EUR. Every figure is
 *    reconciled with `GET /reporting/free-funds` (#160).
 * 2. Selection: the first visible row on entry, a click and ArrowDown move it (no dialog), a reload keeps it by id.
 * 3. Layout: at 1440, 768 and 390 px (deviceScaleFactor 1) and in the themes of `E2E_THEMES` (default: indigo-glass,
 *    cyberpunk, ronin) — no horizontal scroll of the page, no clipped amount, nothing under the bottom navigation; a narrow
 *    content area opens the detail over the list and returns focus to the same row. Screenshots go to
 *    `E2E_SCREENSHOT_DIR` when set.
 *
 * The rate is global: the file runs serially. One `login()`.
 */

test.describe.configure({ mode: 'serial' });

interface MoneyDto {
  amount: string;
  currencyId: string;
}

const catalog = JSON.parse(readFileSync(path.join(__dirname, '../src/app/themes/themes.json'), 'utf8')) as {
  storageKey: string;
  themes: Array<{ id: string }>;
};
const THEMES = (process.env['E2E_THEMES'] ?? 'indigo-glass,cyberpunk,ronin').split(',').map((id) => id.trim()).filter(Boolean);
const WIDTHS = [1440, 768, 390];
const SCREENSHOT_DIR = process.env['E2E_SCREENSHOT_DIR'];

const stamp = Date.now();
const richName = `E2E 163 Основной ${stamp}`;
const shortName = `E2E 163 Дефицит ${stamp}`;
const fundName = `E2E 163 фонд ${stamp}`;
let richId = '';
let shortId = '';
let fundId = '';

/** `670` → a regexp for the displayed amount (the API's exact decimals, «670», «670.00»; thousands may be grouped). */
function moneyText(value: number, code: string): RegExp {
  const [whole, fraction = ''] = String(Math.abs(value)).split('.');
  const grouped = whole.replace(/\B(?=(\d{3})+(?!\d))/g, '\\s?');
  const decimals = fraction ? `[.,]${fraction}0*` : '(?:[.,]0+)?';
  const sign = value < 0 ? '[-−]\\s?' : '';
  return new RegExp(`(?<![\\d.,-])${sign}${grouped}${decimals}\\s*${code}`);
}

async function currencyIds(page: Page): Promise<Record<string, string>> {
  const { body } = await apiRequest<{ data: Array<{ id: string; code: string }> }>(page, 'GET', '/currencies?limit=100');
  return Object.fromEntries((body?.data ?? []).map((currency) => [currency.code, currency.id]));
}

async function setEurUsdRate(page: Page, rate: string): Promise<void> {
  const ids = await currencyIds(page);
  for (const date of [isoDateDaysAgo(0), null]) {
    const answer = await apiRequest(page, 'PUT', '/exchange-rates/manual', { fromCurrencyId: ids['EUR'], toCurrencyId: ids['USD'], rate, date });
    expect(answer.status, `PUT /exchange-rates/manual ${rate}: ${JSON.stringify(answer.body)}`).toBe(200);
  }
}

async function reportWallet(page: Page, walletId: string): Promise<{ free: number; reserved: number; deficit: number }> {
  const { body } = await apiRequest<{ wallets: Array<{ walletId: string; free: MoneyDto; reserved: MoneyDto; deficit: MoneyDto }> }>(
    page,
    'GET',
    '/reporting/free-funds',
  );
  const wallet = body?.wallets.find((candidate) => candidate.walletId === walletId);
  expect(wallet, 'the wallet is in /reporting/free-funds').toBeTruthy();
  return { free: Number(wallet!.free.amount), reserved: Number(wallet!.reserved.amount), deficit: Number(wallet!.deficit.amount) };
}

function row(page: Page, walletId: string): Locator {
  return page.locator(`[data-wallet-card][data-wallet-id="${walletId}"]`);
}

function panel(page: Page): Locator {
  return page.locator('[data-wallet-panel]');
}

/** A line «label … value» of the detail. */
function line(scope: Locator, label: string): Locator {
  return scope.locator('.line', { has: scope.page().locator('dt', { hasText: label }) }).locator('dd');
}

async function openWallet(page: Page, walletId: string): Promise<void> {
  await page.goto(`/wallets?wallet=${walletId}`);
  await expect(row(page, walletId)).toHaveClass(/selected|is-selected|--selected|active/);
  await expect(panel(page).locator('.detail__name')).toBeVisible();
}

test.beforeEach(async ({ page }) => {
  await login(page);
});

/**
 * Wallets are created through the API (not `createWallet`, whose teardown deletes them after each test: the serial tests
 * below share them); the last test archives them and closes the fund.
 */
const createdWalletIds: string[] = [];

async function createWalletViaApi(page: Page, name: string, currencyCode: string, initialBalanceAmount: string): Promise<string> {
  await ensureAvailableCurrency(page, currencyCode);
  const types = await apiRequest<{ data: Array<{ id: string }> }>(page, 'GET', '/wallet-types?limit=100');
  let walletTypeId = types.body?.data[0]?.id;
  if (!walletTypeId) {
    walletTypeId = (await apiRequest<{ id: string }>(page, 'POST', '/wallet-types', { name: 'E2E тип кошелька' })).body!.id;
  }
  const created = await apiRequest<{ id: string }>(page, 'POST', '/wallets', {
    name,
    walletTypeId,
    currencyCode,
    initialBalanceAmount,
    accountingStartDate: isoDateDaysAgo(0),
  });
  expect(created.status, JSON.stringify(created.body)).toBe(201);
  createdWalletIds.push(created.body!.id);
  return created.body!.id;
}

test('данные: кошельки USD/EUR, фонд EUR, резерв 300 EUR на весь кошелёк двух из них', async ({ page }) => {
  richId = await createWalletViaApi(page, richName, 'USD', '1000');
  shortId = await createWalletViaApi(page, shortName, 'USD', '340');
  await createWalletViaApi(page, `E2E 163 Наличные ${stamp}`, 'USD', '250');
  await createWalletViaApi(page, `E2E 163 Карта для путешествий с длинным названием ${stamp}`, 'EUR', '123456789.12');
  await createWalletViaApi(page, `E2E 163 Резервный ${stamp}`, 'USD', '720');
  await setEurUsdRate(page, '1.10');
  const ids = await currencyIds(page);
  const created = await apiRequest<{ id: string }>(page, 'POST', '/funds', { name: fundName, kind: 'Goal', currencyId: ids['EUR'], targetAmount: '2000' });
  expect(created.status, JSON.stringify(created.body)).toBe(201);
  fundId = created.body!.id;
  for (const walletId of [richId, shortId]) {
    const reserved = await apiRequest(page, 'POST', `/funds/${fundId}/reserve`, { walletId, accountId: null, currencyId: ids['EUR'], amount: '300' });
    expect(reserved.status, JSON.stringify(reserved.body)).toBe(200);
  }
});

test('панель: 1000 USD и резерв 300 EUR — свободно 670 → 655 при курсе 1,10 → 1,15; 340 USD — дефицит 5 USD', async ({ page }) => {
  await page.setViewportSize({ width: 1440, height: 900 });
  await setEurUsdRate(page, '1.10');
  await openWallet(page, richId);
  const detail = panel(page);
  await expect(line(detail, 'Свободно')).toHaveText(moneyText(670, 'USD'));
  await expect(line(detail, 'Резерв')).toHaveText(moneyText(330, 'USD'));
  const position = detail.locator('.reserve', { hasText: fundName });
  await expect(position).toContainText('Весь кошелёк');
  await expect(position.locator('.reserve__nominal')).toHaveText(moneyText(300, 'EUR'));
  await expect(position.locator('.reserve__equivalent')).toHaveText(moneyText(330, 'USD'));
  expect((await reportWallet(page, richId)).free).toBeCloseTo(670, 2);

  await setEurUsdRate(page, '1.15');
  await openWallet(page, richId);
  await expect(line(detail, 'Свободно')).toHaveText(moneyText(655, 'USD'));
  await expect(line(detail, 'Резерв')).toHaveText(moneyText(345, 'USD'));
  await expect(position.locator('.reserve__nominal')).toHaveText(moneyText(300, 'EUR'));
  await expect(position).toContainText('Весь кошелёк');
  expect((await reportWallet(page, richId)).free).toBeCloseTo(655, 2);

  await openWallet(page, shortId);
  await expect(line(detail, 'Дефицит обеспечения')).toHaveText(moneyText(5, 'USD'));
  await expect(line(detail, 'Свободно')).toHaveText(moneyText(-5, 'USD'));
  const report = await reportWallet(page, shortId);
  expect(report.deficit).toBeCloseTo(5, 2);
  expect(report.free).toBeCloseTo(-5, 2);
  // The uncovered part of the position, in its own currency; the coverage is in the account's.
  const shortPosition = detail.locator('.reserve', { hasText: fundName });
  await expect(shortPosition.locator('.reserve__deficit')).toBeVisible();
  await expect(shortPosition.locator('.reserve__equivalent')).toHaveText(moneyText(340, 'USD'));
});

test('выбор: первая строка при входе, клик и ArrowDown без модалки, перезагрузка сохраняет выбор', async ({ page }) => {
  await page.setViewportSize({ width: 1440, height: 900 });
  await page.goto('/wallets');
  const rows = page.locator('[data-wallet-card]');
  await expect(rows.first()).toHaveClass(/--selected/);
  const firstName = (await rows.first().locator('a').first().textContent())?.trim() ?? '';
  await expect(panel(page).locator('.detail__name')).toHaveText(firstName);

  await row(page, shortId).locator('a').first().click();
  await expect(page).toHaveURL(new RegExp(`wallet=${shortId}`));
  await expect(panel(page).locator('.detail__name')).toHaveText(shortName);
  await expect(page.getByRole('dialog')).toHaveCount(0);

  await row(page, shortId).locator('a').first().press('ArrowDown');
  const next = rows.nth((await rows.evaluateAll((all, id) => all.findIndex((el) => el.getAttribute('data-wallet-id') === id), shortId)) + 1);
  const nextId = (await next.getAttribute('data-wallet-id'))!;
  await expect(page).toHaveURL(new RegExp(`wallet=${nextId}`));
  await expect(next).toHaveClass(/--selected/);
  await expect(next.locator('a').first()).toBeFocused();

  await page.reload();
  await expect(row(page, nextId)).toHaveClass(/--selected/);

  // A theme switch re-renders the list with another renderer: the selection (by id) stays.
  await page.locator('[data-menu-trigger="theme"]').filter({ visible: true }).first().click();
  await page.locator('#theme-menu').getByRole('button', { name: /^Cyberpunk HUD/ }).first().click();
  await expect(page.locator('html')).toHaveAttribute('data-theme-ready', 'cyberpunk');
  await expect(row(page, nextId)).toHaveClass(/--selected/);
  await expect(page).toHaveURL(new RegExp(`wallet=${nextId}`));
  await page.locator('[data-menu-trigger="theme"]').filter({ visible: true }).first().click();
  await page.locator('#theme-menu').getByRole('button', { name: /^Indigo Glass/ }).first().click();
  await expect(page.locator('html')).toHaveAttribute('data-theme-ready', 'indigo-glass');
});

for (const themeId of THEMES) {
  test(`компоновка ${themeId}: 1440/768/390 без горизонтальной прокрутки, обрезки сумм и перекрытия нижней навигацией`, async ({ page }) => {
    expect(catalog.themes.some((theme) => theme.id === themeId), `unknown theme ${themeId}`).toBe(true);
    await page.addInitScript(() => localStorage.setItem('lw.theme.preview', '1'));
    await page.evaluate(({ key, id }) => localStorage.setItem(key, id), { key: catalog.storageKey, id: themeId });
    for (const width of WIDTHS) {
      await page.setViewportSize({ width, height: 900 });
      await page.goto(`/wallets?wallet=${richId}`);
      await expect(page.locator('html')).toHaveAttribute('data-theme-ready', themeId);
      await expect(row(page, richId)).toBeVisible();
      const split = (await panel(page).count()) > 0;
      if (width === 1440) {
        expect(split, '1440: the list and the panel side by side').toBe(true);
      }
      if (!split) {
        // `?wallet=` on entry opens the detail over the list on a narrow content area.
        const drawer = page.getByRole('dialog', { name: richName });
        await expect(drawer).toBeVisible();
        await expect(drawer.locator('.line', { hasText: 'Свободно' })).toBeVisible();
        await shot(page, `${themeId}-${width}-detail`);
        await drawer.getByRole('button', { name: 'Закрыть' }).click();
        await expect(drawer).toBeHidden();
        await expect(row(page, richId).locator('a').first()).toBeFocused();
      } else {
        await expect(panel(page).locator('.line', { hasText: 'Свободно' })).toBeVisible();
      }
      await expectLayoutSound(page, width);
      await shot(page, `${themeId}-${width}`);
      if (!split) {
        // A tap on a row opens the detail of that row; closing returns to the same row and scroll position.
        await page.evaluate(() => window.scrollTo(0, document.documentElement.scrollHeight));
        const before = await page.evaluate(() => window.scrollY);
        await row(page, shortId).locator('a').first().click();
        const drawer = page.getByRole('dialog', { name: shortName });
        await expect(drawer).toBeVisible();
        await drawer.getByRole('button', { name: 'Закрыть' }).click();
        await expect(row(page, shortId).locator('a').first()).toBeFocused();
        expect(Math.abs((await page.evaluate(() => window.scrollY)) - before)).toBeLessThanOrEqual(2);
      }
    }
  });
}

test('уборка: закрыть фонд, архивировать кошельки', async ({ page }) => {
  if (fundId) {
    await apiRequest(page, 'POST', `/funds/${fundId}/close`);
  }
  for (const walletId of createdWalletIds) {
    // A primary wallet (the first one of an empty database) cannot be archived: it simply stays.
    await apiRequest(page, 'POST', `/wallets/${walletId}/archive`);
  }
});

/** The viewport at the top and scrolled to the end (fixed bars stay where the user sees them). */
async function shot(page: Page, name: string): Promise<void> {
  if (SCREENSHOT_DIR) {
    await page.evaluate(() => window.scrollTo(0, 0));
    await page.screenshot({ path: path.join(SCREENSHOT_DIR, `wallets-${name}.png`) });
    if (!name.endsWith('-detail')) {
      await page.evaluate(() => window.scrollTo(0, document.documentElement.scrollHeight));
      await page.screenshot({ path: path.join(SCREENSHOT_DIR, `wallets-${name}-end.png`) });
      await page.evaluate(() => window.scrollTo(0, 0));
    }
  }
}

/** No page-level horizontal scroll, no clipped amount, nothing of the page content under the bottom navigation. */
async function expectLayoutSound(page: Page, width: number): Promise<void> {
  const problems = await page.evaluate(() => {
    const found: string[] = [];
    const doc = document.documentElement;
    if (doc.scrollWidth > window.innerWidth + 1) {
      found.push(`page scrolls horizontally: ${doc.scrollWidth} > ${window.innerWidth}`);
    }
    const amounts = document.querySelectorAll<HTMLElement>(
      '.summary__value, [data-wallet-card] .wallet-card__balance, [data-wallet-card] [class*="amount"], [data-wallet-card] [class*="bal"], .metric__value, .line__value, .reserve__amounts dd',
    );
    for (const amount of Array.from(amounts)) {
      const rect = amount.getBoundingClientRect();
      if (rect.width === 0) {
        continue;
      }
      if (amount.scrollWidth > amount.clientWidth + 1 && getComputedStyle(amount).overflow !== 'visible') {
        found.push(`clipped: «${amount.textContent?.trim()}»`);
      }
      if (rect.left < -1 || rect.right > window.innerWidth + 1) {
        found.push(`outside the viewport: «${amount.textContent?.trim()}» ${Math.round(rect.left)}…${Math.round(rect.right)}`);
      }
    }
    // The bottom navigation: fixed elements pinned to the bottom of the viewport.
    const bottomBars = Array.from(document.querySelectorAll<HTMLElement>('body *')).filter((element) => {
      const style = getComputedStyle(element);
      if (style.position !== 'fixed' || style.display === 'none' || style.visibility === 'hidden') {
        return false;
      }
      const rect = element.getBoundingClientRect();
      return rect.height > 0 && rect.height < 160 && rect.bottom >= window.innerHeight - 2 && rect.width > window.innerWidth / 2;
    });
    if (bottomBars.length > 0) {
      window.scrollTo(0, doc.scrollHeight);
      const navTop = Math.min(...bottomBars.map((bar) => bar.getBoundingClientRect().top));
      const rows = Array.from(document.querySelectorAll<HTMLElement>('[data-wallet-card], [data-wallet-panel]'));
      const lastBottom = Math.max(...rows.map((element) => element.getBoundingClientRect().bottom));
      if (lastBottom > navTop + 1) {
        found.push(`under the bottom navigation: content ends at ${Math.round(lastBottom)}, the bar starts at ${Math.round(navTop)}`);
      }
      window.scrollTo(0, 0);
    }
    return found;
  });
  expect(problems, `layout at ${width}px`).toEqual([]);
}
