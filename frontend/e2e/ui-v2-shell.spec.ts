import { readFileSync } from 'node:fs';
import path from 'node:path';
import { test, expect, login, DEV_PASSWORD } from './fixtures';

/** Themes offered in the menu: the released entries of the registry (`themes.json`). */
const RELEASED_THEMES = (
  JSON.parse(readFileSync(path.join(__dirname, '../src/app/themes/themes.json'), 'utf8')) as { themes: { id: string; released: boolean }[] }
).themes.filter((theme) => theme.released);

/**
 * UI v2 shell (docs/design/v2/07, acceptance A01–A03): the Dashboard is the home page after login, old v0.4 paths
 * redirect with their query params, a stored removed theme migrates and the theme survives a reload and a logout.
 *
 * `POST /auth/login` is rate limited to 5 requests a minute: the first test makes one form login of its own (A01 is
 * about the form), the second reuses the worker's session through `login()`.
 */

test('a form login opens the Dashboard; the root path and old paths with query params redirect (A01, A02)', async ({ page }) => {
  await page.goto('/login');
  await page.evaluate(() => localStorage.clear());
  await page.reload();
  await page.getByLabel('Пароль').fill(DEV_PASSWORD);
  await page.getByRole('button', { name: 'Войти', exact: true }).click();

  await expect(page).toHaveURL(/\/dashboard$/);
  await expect(page.getByRole('heading', { level: 1, name: 'Главная' })).toBeVisible();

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

test('a stored Premium Fintech migrates to Indigo Glass; the theme menu lists the registry and the choice survives a reload and a logout (A03, ADR-0015)', async ({ page }) => {
  await login(page);
  await page.goto('/dashboard');
  const html = page.locator('html');

  // The removed theme in storage: the pre-paint script migrates it and rewrites the stored value.
  await page.evaluate(() => localStorage.setItem('lw.theme.v2', 'premium-fintech'));
  await page.reload();
  await expect(html).toHaveAttribute('data-theme', 'indigo-glass');
  expect(await page.evaluate(() => localStorage.getItem('lw.theme.v2'))).toBe('indigo-glass');
  // The theme stylesheet is a separate lazy bundle with a predictable name.
  await expect(page.locator('link#lw-theme-css')).toHaveAttribute('href', /theme-indigo-glass\.css$/);

  await page.getByRole('button', { name: /сменить тему/ }).click();
  const menu = page.getByRole('group', { name: 'Тема оформления' });
  await expect(menu.getByRole('button')).toHaveCount(RELEASED_THEMES.length);
  await expect(menu.getByRole('button', { name: /Indigo Glass 2\.0/ })).toHaveAttribute('aria-pressed', 'true');
  await expect(menu.getByRole('button', { name: /Premium Fintech/ })).toHaveCount(0);
  await menu.getByRole('button', { name: /Indigo Glass 2\.0/ }).click();
  await expect(html).toHaveAttribute('data-theme', 'indigo-glass');
  await expect(page).toHaveURL(/\/dashboard$/);

  await page.reload();
  await expect(html).toHaveAttribute('data-theme', 'indigo-glass');
  await expect(page.getByRole('button', { name: /Indigo Glass 2\.0 — сменить тему/ })).toBeVisible();

  // Logout removes only the session: the login page keeps the chosen theme.
  await page.goto('/settings/appearance');
  await page.getByRole('button', { name: 'Выйти из приложения' }).click();
  await expect(page).toHaveURL(/\/login$/);
  await expect(html).toHaveAttribute('data-theme', 'indigo-glass');
  expect(await page.evaluate(() => localStorage.getItem('lw.theme.v2'))).toBe('indigo-glass');
});
