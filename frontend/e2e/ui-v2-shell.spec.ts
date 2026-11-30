import { test, expect, login, DEV_PASSWORD } from './fixtures';

/**
 * UI v2 shell (docs/design/v2/07, acceptance A01–A03): the Dashboard is the home page after login, old v0.4 paths
 * redirect with their query params, the theme chosen in the header survives a reload and a logout.
 *
 * `POST /auth/login` is rate limited to 5 requests a minute: the first test makes one form login of its own (A01 is
 * about the form), the second reuses the worker's session through `login()`.
 */

test('a form login opens the Dashboard; the root path and old paths with query params redirect (A01, A02)', async ({ page }) => {
  await page.goto('/login');
  await page.evaluate(() => localStorage.clear());
  await page.reload();
  await page.getByLabel('Пароль').fill(DEV_PASSWORD);
  await page.getByRole('button', { name: 'Войти' }).click();

  await expect(page).toHaveURL(/\/dashboard$/);
  await expect(page.getByRole('heading', { level: 1, name: 'Обзор' })).toBeVisible();

  // Direct route reload keeps the page; the root path goes to the Dashboard.
  await page.reload();
  await expect(page).toHaveURL(/\/dashboard$/);
  await page.goto('/');
  await expect(page).toHaveURL(/\/dashboard$/);

  // An audit link of v0.4 keeps its query params on the new path.
  const entityId = '00000000-0000-0000-0000-000000000000';
  await page.goto(`/audit?entityType=Wallet&entityId=${entityId}`);
  await expect(page).toHaveURL(new RegExp(`/settings/audit\\?entityType=Wallet&entityId=${entityId}$`));
  await expect(page.getByRole('navigation', { name: 'Вкладки раздела «Настройки»' }).getByRole('link', { name: 'Аудит' })).toHaveAttribute(
    'aria-current',
    'page',
  );
});

test('Premium Fintech chosen in the theme menu is applied to <html> and survives a reload and a logout (A03)', async ({ page }) => {
  await login(page);
  await page.goto('/dashboard');
  const html = page.locator('html');
  await expect(html).toHaveAttribute('data-theme', 'indigo-glass');

  await page.getByRole('button', { name: /сменить тему/ }).click();
  await page.getByRole('group', { name: 'Тема оформления' }).getByRole('button', { name: /Premium Fintech/ }).click();
  await expect(html).toHaveAttribute('data-theme', 'premium-fintech');
  await expect(page).toHaveURL(/\/dashboard$/);

  await page.reload();
  await expect(html).toHaveAttribute('data-theme', 'premium-fintech');
  await expect(page.getByRole('button', { name: /Premium Fintech — сменить тему/ })).toBeVisible();

  // Logout removes only the session: the login page keeps the chosen theme.
  await page.goto('/settings/appearance');
  await page.getByRole('button', { name: 'Выйти из приложения' }).click();
  await expect(page).toHaveURL(/\/login$/);
  await expect(html).toHaveAttribute('data-theme', 'premium-fintech');
});
