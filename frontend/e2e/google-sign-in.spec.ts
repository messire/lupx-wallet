import { createHash } from 'node:crypto';
import { Page, Route } from '@playwright/test';
import { test, expect, login } from './fixtures';

/**
 * Google sign-in of the owner in the browser (issue #166, ADR-0033 §4): the login page, the return to `/auth/callback`,
 * the code exchange with the tab's PKCE verifier, errors, reload and logout, desktop and phone width.
 *
 * Runs on any stand: the Google-specific API calls are answered in the browser (`page.route`) the way the backend does —
 * `/auth/config` enables Google, `/auth/google/start` returns an authorization URL that comes straight back to the SPA
 * callback (Google and the backend callback are covered by the backend integration tests with a fake provider and by
 * `google-sign-in.fake-provider.spec.ts` against a real backend). The token of the success path is a real token of the
 * stand, so the app behind the login really opens. One password login (`login()`) per run.
 */

const TOKEN_KEY = 'lupexwallet.auth.token';
const EXPIRES_AT_KEY = 'lupexwallet.auth.expiresAt';

interface StartBody {
  returnUri: string;
  codeChallenge: string;
}

async function mockConfig(page: Page, config: { passwordEnabled: boolean; googleEnabled: boolean }): Promise<void> {
  await page.route('**/api/v1/auth/config', (route) => route.fulfill({ json: config }));
}

/** `/auth/google/start` → the SPA callback with the given fragment (what Google + the backend callback produce). */
async function mockStart(page: Page, fragment: string, seen?: (body: StartBody) => void): Promise<void> {
  await page.route('**/api/v1/auth/google/start', async (route: Route) => {
    const body = route.request().postDataJSON() as StartBody;
    seen?.(body);
    await route.fulfill({ json: { authorizationUrl: `${body.returnUri}#${fragment}` } });
  });
}

async function realSession(page: Page): Promise<{ token: string; expiresAt: string }> {
  await login(page);
  const session = await page.evaluate(
    ({ tokenKey, expiresAtKey }) => ({ token: localStorage.getItem(tokenKey)!, expiresAt: localStorage.getItem(expiresAtKey)! }),
    { tokenKey: TOKEN_KEY, expiresAtKey: EXPIRES_AT_KEY },
  );
  await page.evaluate(() => localStorage.clear());
  return session;
}

test.describe.configure({ mode: 'serial' });

for (const viewport of [
  { name: 'desktop', width: 1440, height: 900 },
  { name: 'phone', width: 390, height: 844 },
]) {
  test(`«Войти через Google» is the primary action, the password form only where enabled (${viewport.name})`, async ({ page }) => {
    await page.setViewportSize(viewport);
    await mockConfig(page, { passwordEnabled: true, googleEnabled: true });
    await page.goto('/login');

    const google = page.getByRole('button', { name: 'Войти через Google' });
    await expect(google).toBeVisible();
    await expect(page.getByLabel('Пароль')).toBeVisible();
    const googleBox = (await google.boundingBox())!;
    const passwordBox = (await page.getByLabel('Пароль').boundingBox())!;
    expect(googleBox.y).toBeLessThan(passwordBox.y);
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true);

    await page.unroute('**/api/v1/auth/config');
    await mockConfig(page, { passwordEnabled: false, googleEnabled: true });
    await page.reload();
    await expect(google).toBeVisible();
    await expect(page.getByLabel('Пароль')).toHaveCount(0);
  });
}

test('cancelling at Google returns to the login page with a message', async ({ page }) => {
  await mockConfig(page, { passwordEnabled: false, googleEnabled: true });
  await mockStart(page, 'error=cancelled');
  await page.goto('/login');

  await page.getByRole('button', { name: 'Войти через Google' }).click();

  await expect(page).toHaveURL(/\/login\?error=cancelled$/);
  await expect(page.getByRole('alert')).toHaveText('Вход через Google отменён.');
});

test('a network failure at the start keeps the login page with a message', async ({ page }) => {
  await mockConfig(page, { passwordEnabled: false, googleEnabled: true });
  await page.route('**/api/v1/auth/google/start', (route) => route.abort('internetdisconnected'));
  await page.goto('/login');

  await page.getByRole('button', { name: 'Войти через Google' }).click();

  await expect(page.getByRole('alert')).toContainText('Сервер недоступен');
  await expect(page).toHaveURL(/\/login$/);
});

test('a code the server refuses (used, expired, foreign) asks to sign in again', async ({ page }) => {
  await mockConfig(page, { passwordEnabled: false, googleEnabled: true });
  await mockStart(page, 'code=used-code');
  await page.route('**/api/v1/auth/google/exchange', (route) =>
    route.fulfill({ status: 400, json: { title: 'Invalid or expired sign-in code' } }),
  );
  await page.goto('/login');

  await page.getByRole('button', { name: 'Войти через Google' }).click();

  await expect(page).toHaveURL(/\/login\?error=expired$/);
  await expect(page.getByRole('alert')).toHaveText('Вход устарел. Попробуйте ещё раз.');
});

test('Google sign-in opens the app, survives a reload, ends with logout and after expiry', async ({ page }) => {
  const session = await realSession(page);
  let start: StartBody | null = null;
  let exchange: { code: string; codeVerifier: string } | null = null;
  await mockConfig(page, { passwordEnabled: false, googleEnabled: true });
  await mockStart(page, 'code=one-time-code', (body) => (start = body));
  await page.route('**/api/v1/auth/google/exchange', async (route) => {
    exchange = route.request().postDataJSON();
    await route.fulfill({ json: session });
  });
  await page.goto('/login');

  await page.getByRole('button', { name: 'Войти через Google' }).click();

  await expect(page).toHaveURL(/\/dashboard$/);
  expect(start!.returnUri).toBe(new URL('/auth/callback', page.url()).toString());
  expect(exchange!.code).toBe('one-time-code');
  expect(createHash('sha256').update(exchange!.codeVerifier).digest('base64url')).toBe(start!.codeChallenge);
  expect(await page.evaluate(() => window.location.hash)).toBe('');
  expect(await page.evaluate(() => sessionStorage.getItem('lupexwallet.auth.google.verifier'))).toBeNull();

  // The session stays until expiresAt (PWA restart = a reload).
  await page.reload();
  await expect(page).toHaveURL(/\/dashboard$/);

  // Logout returns to the login page.
  await page.goto('/settings/appearance');
  await page.getByRole('button', { name: 'Выйти из приложения' }).click();
  await expect(page).toHaveURL(/\/login$/);
  await expect(page.getByRole('button', { name: 'Войти через Google' })).toBeVisible();

  // An expired session opens the login page again (Google sign-in, no password).
  await page.evaluate(
    ({ token, tokenKey, expiresAtKey }) => {
      localStorage.setItem(tokenKey, token);
      localStorage.setItem(expiresAtKey, new Date(Date.now() - 1000).toISOString());
    },
    { token: session.token, tokenKey: TOKEN_KEY, expiresAtKey: EXPIRES_AT_KEY },
  );
  await page.goto('/dashboard');
  await expect(page).toHaveURL(/\/login$/);
});
