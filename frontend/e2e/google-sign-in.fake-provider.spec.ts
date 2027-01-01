import { test, expect } from './fixtures';

/**
 * The whole Google sign-in chain against the real backend (issue #166, ADR-0033 §7): SPA → `/auth/google/start` → the
 * provider's authorization page → the backend callback (code exchange, id_token validation, owner check) → the SPA
 * callback → `/auth/google/exchange` → the app. The provider is `e2e/support/fake-oidc-server.mjs`, not Google.
 *
 * Needs a backend started in the Transition mode against the fake provider (e2e/README.md, «Вход через Google»); skipped
 * unless `E2E_FAKE_OIDC_URL` is set.
 */
const fakeProvider = process.env['E2E_FAKE_OIDC_URL'];

test.describe.configure({ mode: 'serial' });
test.skip(!fakeProvider, 'E2E_FAKE_OIDC_URL is not set: no backend in the Google transition mode on this stand');

test('the bound owner signs in through the provider and the backend, and the app opens', async ({ page }) => {
  await page.goto('/login');
  await page.evaluate(() => localStorage.clear());
  await page.reload();

  await page.getByRole('button', { name: 'Войти через Google' }).click();

  await expect(page).toHaveURL(/\/dashboard$/);
  await expect(page.getByRole('heading', { level: 1, name: 'Главная' })).toBeVisible();
  const token = await page.evaluate(() => localStorage.getItem('lupexwallet.auth.token'));
  const payload = JSON.parse(Buffer.from(token!.split('.')[1], 'base64url').toString('utf8')) as { sub: string; amr: string };
  expect(payload).toMatchObject({ sub: 'lupex-wallet-user', amr: 'google' });
  expect(page.url()).not.toContain('code=');
});

test('cancelling at the provider comes back to the login page', async ({ page }) => {
  await page.goto('/login');
  await page.evaluate(() => localStorage.clear());
  await page.reload();
  await page.request.post(`${fakeProvider}/__deny-next`);

  await page.getByRole('button', { name: 'Войти через Google' }).click();

  await expect(page).toHaveURL(/\/login\?error=cancelled$/);
  await expect(page.getByRole('alert')).toHaveText('Вход через Google отменён.');
});

test('a replayed callback URL does not sign anyone in', async ({ page }) => {
  const callbacks: string[] = [];
  page.on('request', (request) => {
    if (request.url().includes('/auth/google/callback?')) {
      callbacks.push(request.url());
    }
  });
  await page.goto('/login');
  await page.evaluate(() => localStorage.clear());
  await page.reload();
  await page.getByRole('button', { name: 'Войти через Google' }).click();
  await expect(page).toHaveURL(/\/dashboard$/);
  await page.evaluate(() => localStorage.clear());

  await page.goto(callbacks[0]);

  await expect(page).toHaveURL(/\/login\?error=invalid_state$/);
});
