import { test, expect, login, createWallet, dateField, ruDate } from './fixtures';

/** Issue #65 §2–§4: wallet and calendar day context menus, the «Анимации» switch. */

test.beforeEach(async ({ page }) => {
  await login(page);
});

test('wallet: right click opens six actions in order; «Добавить доход» opens the form with this wallet', async ({ page }) => {
  const name = `E2E контекст ${Date.now()}`;
  await createWallet(page, { name });

  const card = page.locator('.wallet-card', { hasText: name });
  // The card's stretched link covers it, so the right click lands on the link inside the card, as a user's does.
  await card.click({ button: 'right' });

  const menu = page.getByRole('menu', { name: `Действия с кошельком «${name}»` });
  await expect(menu).toBeVisible();
  await expect(menu.getByRole('menuitem')).toHaveText(['Добавить трату', 'Добавить доход', 'Изменить остаток', 'Добавить счёт', 'История', 'Архивировать']);
  await expect(menu.getByRole('separator')).toHaveCount(1);
  await expect(menu.getByRole('menuitem').first()).toBeFocused();

  await page.keyboard.press('Escape');
  await expect(menu).toBeHidden();

  await card.click({ button: 'right' });
  await menu.getByRole('menuitem', { name: 'Добавить доход' }).click();
  await expect(page).toHaveURL(/\/operations\?.*walletId=/);
  const dialog = page.getByRole('dialog');
  await expect(dialog.locator('.kind-segments__item.is-active')).toHaveText('Доход');
  await expect(dialog.locator('app-select[formcontrolname="walletId"]')).toContainText(name);
});

test('wallet: «История» opens the operations filtered by the wallet; the menu stays inside a phone screen', async ({ page }) => {
  const name = `E2E история ${Date.now()}`;
  await createWallet(page, { name });
  await page.setViewportSize({ width: 390, height: 844 });

  const card = page.locator('.wallet-card', { hasText: name });
  await card.scrollIntoViewIfNeeded();
  const box = (await card.boundingBox())!;
  await page.mouse.click(box.x + box.width - 4, box.y + 20, { button: 'right' });
  const menu = page.getByRole('menu');
  await expect(menu).toBeVisible();
  const menuBox = (await menu.boundingBox())!;
  expect(menuBox.x).toBeGreaterThanOrEqual(0);
  expect(menuBox.x + menuBox.width).toBeLessThanOrEqual(390);
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true);

  await menu.getByRole('menuitem', { name: 'История' }).click();
  await expect(page).toHaveURL(/\/operations\?walletId=/);
});

test('wallet: the same menu on the wallet detail header and on a row of the Dashboard block «Кошельки»', async ({ page }) => {
  const name = `E2E деталь ${Date.now()}`;
  const walletId = await createWallet(page, { name });

  await page.goto(`/wallets?wallet=${walletId}`);
  const header = page.locator('[data-wallet-header]');
  await header.click({ button: 'right' });
  const menu = page.getByRole('menu', { name: `Действия с кошельком «${name}»` });
  await expect(menu.getByRole('menuitem')).toHaveText(['Добавить трату', 'Добавить доход', 'Изменить остаток', 'Добавить счёт', 'История', 'Архивировать']);
  await expect(menu.getByRole('menuitem').first()).toBeFocused();
  await menu.getByRole('menuitem', { name: 'Добавить счёт' }).click();
  await expect(page.getByRole('dialog', { name: `Новый счёт в «${name}»` })).toBeVisible();
  await page.keyboard.press('Escape');

  await page.goto('/dashboard');
  const row = page.locator('[data-wallet-id]').filter({ visible: true }).first();
  await expect(row).toBeVisible();
  await row.click({ button: 'right' });
  const dashboardMenu = page.getByRole('menu');
  // The primary wallet's «Архивировать» also shows why it is disabled: compare the labels.
  await expect(dashboardMenu.locator('.app-context-menu__label')).toHaveText(['Добавить трату', 'Добавить доход', 'Изменить остаток', 'Добавить счёт', 'История', 'Архивировать']);
  await dashboardMenu.getByRole('menuitem', { name: 'История' }).click();
  await expect(page).toHaveURL(/\/operations\?walletId=/);
});

test('calendar: right click on a past day opens the expense form on that date; a future day is not allowed', async ({ page }) => {
  await page.goto('/planning/calendar');
  await page.getByRole('button', { name: 'Месяц', exact: true }).click();

  const today = new Date();
  const iso = (date: Date) => `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, '0')}-${String(date.getDate()).padStart(2, '0')}`;
  const grid = page.locator('.month__grid');
  const days = await grid.locator('[data-date]').evaluateAll((cells) => cells.map((cell) => cell.getAttribute('data-date')!));
  const past = days.find((date) => date < iso(today))!;
  const future = days.find((date) => date > iso(today));

  if (future) {
    await grid.locator(`[data-date="${future}"]`).click({ button: 'right' });
    const menu = page.getByRole('menu');
    await expect(menu.getByRole('menuitem', { name: /Добавить трату/ })).toHaveAttribute('aria-disabled', 'true');
    await expect(menu).toContainText('Нельзя добавить операцию на будущую дату');
    await page.keyboard.press('Escape');
  }

  test.skip(!past, 'the grid has no past day (first week of the first month)');
  await grid.locator(`[data-date="${past}"]`).click({ button: 'right' });
  const menu = page.getByRole('menu');
  await expect(menu.getByRole('menuitem')).toHaveText(['Добавить трату', 'Добавить доход']);
  await menu.getByRole('menuitem', { name: 'Добавить трату' }).click();
  await expect(page).toHaveURL(/\/operations/);
  const dialog = page.getByRole('dialog');
  await expect(dialog.locator('.kind-segments__item.is-active')).toHaveText('Расход');
  await expect(dateField(dialog, 'operationDate')).toHaveValue(ruDate(past));
});

test('«Анимации»: one switch, Вкл. by default, Выкл. survives a reload and a theme change', async ({ page }) => {
  await page.evaluate(() => localStorage.removeItem('lw.motion.v1'));
  await page.goto('/settings/appearance');
  const toggle = page.getByRole('switch', { name: 'Анимации' });
  await expect(toggle).toHaveAttribute('aria-checked', 'true');
  await expect(page.getByRole('radio', { name: 'Минимальное' })).toHaveCount(0);

  await toggle.click();
  await expect(toggle).toHaveAttribute('aria-checked', 'false');
  await expect(page.locator('html')).toHaveAttribute('data-motion', 'off');

  await page.reload();
  await expect(page.getByRole('switch', { name: 'Анимации' })).toHaveAttribute('aria-checked', 'false');
  await expect(page.locator('html')).toHaveAttribute('data-motion', 'off');

  await page.locator('[data-preview="noir"]').click();
  await expect(page.locator('html')).toHaveAttribute('data-motion', 'off');
  await expect(page.locator('lw-ambient *')).toHaveCount(0);

  await page.getByRole('switch', { name: 'Анимации' }).click();
  await expect(page.locator('html')).toHaveAttribute('data-motion', 'full');
  await page.locator('[data-preview="indigo-glass"]').click();
});
