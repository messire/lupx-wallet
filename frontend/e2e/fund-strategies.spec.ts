import { readFileSync } from 'node:fs';
import path from 'node:path';
import { test, expect, login, createWallet, chooseOption, apiRequest } from './fixtures';

/**
 * R3 (issue #79, ADR-0020 §4): a fund with the «Фиксированный взнос» strategy on an explicit account and day; the fund
 * detail shows reserved, spent and covered separately with the strategy and the nearest contribution; the «Взносы» tab
 * lists the open contribution, executes it partially (100 of 150), and the history row cancels and restores the
 * remainder explicitly; the reserve follows exactly. Every theme shows the tab at 390 px without horizontal overflow.
 * No exchange rates are needed (one currency).
 */

interface MoneyDto {
  amount: string;
}

interface FundDto {
  id: string;
  reserved: MoneyDto;
  covered: MoneyDto;
  strategy: string;
  nextContribution: { date: string; amount: MoneyDto | null } | null;
}

const catalog = JSON.parse(readFileSync(path.join(__dirname, '../src/app/themes/themes.json'), 'utf8')) as {
  storageKey: string;
  themes: { id: string }[];
};

const amountOf = (money: MoneyDto | null | undefined): number => Number(money?.amount ?? NaN);

test.beforeEach(async ({ page }) => {
  await login(page);
});

test('Фиксированный взнос: деталь фонда, частичное исполнение, отмена и возврат остатка, все темы на 390 px', async ({ page }) => {
  const stamp = Date.now();
  const walletName = `E2E взносы ${stamp}`;
  const fundName = `E2E цель ${stamp}`;
  const { body: settings } = await apiRequest<{ businessDate: string }>(page, 'GET', '/settings');
  const today = settings!.businessDate;
  const day = String(Number(today.slice(8, 10)));

  await page.goto('/wallets');
  await createWallet(page, { name: walletName, initialBalance: '5000' });

  await page.goto('/funds');
  await page.getByRole('button', { name: 'Создать фонд' }).click();
  const form = page.getByRole('dialog', { name: 'Новый фонд' });
  await form.locator('input[formcontrolname="name"]').fill(fundName);
  await form.locator('app-select[formcontrolname="currencyId"]').getByRole('combobox').click();
  await page.getByRole('option', { name: /^EUR — / }).click();
  await form.locator('input[formcontrolname="targetAmount"]').fill('400');
  await chooseOption(form, 'strategy', 'Фиксированный взнос');
  await chooseOption(form, 'account', `${walletName} · EUR`);
  await form.locator('input[formcontrolname="day"]').fill(day);
  await form.locator('input[formcontrolname="amount"]').fill('150');
  const [created] = await Promise.all([
    page.waitForResponse((res) => res.request().method() === 'POST' && new URL(res.url()).pathname === '/api/v1/funds'),
    form.getByRole('button', { name: 'Создать', exact: true }).click(),
  ]);
  expect(created.ok(), `POST /funds answered ${created.status()}`).toBe(true);
  const fund = (await created.json()) as FundDto;
  expect(fund.strategy).toBe('Fixed');
  expect(fund.nextContribution?.date).toBe(today);
  expect(amountOf(fund.nextContribution?.amount)).toBe(150);
  await expect(form).toBeHidden();

  try {
    const card = page.locator('.fund-card', { hasText: fundName });
    await card.getByRole('button', { name: fundName, exact: true }).click();
    const detail = page.getByRole('dialog', { name: fundName });
    await expect(detail).toContainText('Фиксированный взнос');
    await expect(detail).toContainText('Ближайший взнос');
    await expect(detail.getByTestId('fund-covered')).toContainText('0');
    await detail.getByRole('button', { name: 'Закрыть', exact: true }).click();

    await page.getByRole('tab', { name: 'Взносы' }).click();
    await expect(page).toHaveURL(/tab=contributions/);
    const rows = page.getByTestId('contribution-row').filter({ hasText: fundName });
    // Fixed 150 with 400 left: 150 / 150 / 100, then nothing more.
    await expect(rows).toHaveCount(3);
    await expect(rows.nth(0)).toContainText('150');
    await expect(rows.nth(2)).toContainText('100');
    const row = rows.first();
    await expect(row).toContainText('покрыт');

    await row.getByRole('button', { name: 'Исполнить' }).click();
    const execute = page.getByRole('dialog', { name: 'Исполнить взнос' });
    await expect(execute.locator('input[formcontrolname="total"]')).toHaveValue('150');
    await execute.locator('input[formcontrolname="total"]').fill('100');
    await execute.getByRole('button', { name: 'Исполнить', exact: true }).click();
    await expect(execute).toBeHidden();
    await expect(page.getByText('Взнос сохранён')).toBeVisible();

    const history = page.getByTestId('contribution-execution-row').filter({ hasText: fundName });
    await expect(history).toContainText('исполнен частично');
    await expect(row).toContainText('исполнено 100');
    expect(amountOf((await apiRequest<FundDto>(page, 'GET', `/funds/${fund.id}`)).body?.reserved)).toBe(100);

    await history.getByRole('button', { name: 'Отменить остаток' }).click();
    await expect(history).toContainText('остаток отменён');
    await expect(rows).toHaveCount(2);
    await expect(rows.first()).not.toContainText('исполнено');
    await history.getByRole('button', { name: 'Вернуть остаток' }).click();
    await expect(history).toContainText('исполнен частично');
    expect(amountOf((await apiRequest<FundDto>(page, 'GET', `/funds/${fund.id}`)).body?.reserved)).toBe(100);

    await page.setViewportSize({ width: 390, height: 844 });
    await page.addInitScript(() => localStorage.setItem('lw.theme.preview', '1'));
    for (const theme of catalog.themes) {
      await page.evaluate(({ key, id }) => localStorage.setItem(key, id), { key: catalog.storageKey, id: theme.id });
      await page.goto('/funds?tab=contributions');
      await expect(page.locator('html')).toHaveAttribute('data-theme-ready', theme.id);
      await expect(page.getByTestId('contribution-execution-row').filter({ hasText: fundName })).toBeVisible();
      const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
      expect(overflow, `horizontal overflow of «Взносы» in theme ${theme.id}`).toBeLessThanOrEqual(0);
    }
  } finally {
    await page.evaluate((key) => localStorage.removeItem(key), catalog.storageKey).catch(() => undefined);
    await apiRequest(page, 'POST', `/funds/${fund.id}/close`, {}).catch(() => undefined);
  }
});
