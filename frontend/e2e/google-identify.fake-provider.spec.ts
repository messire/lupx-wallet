import { test, expect, DEV_PASSWORD } from './fixtures';

/**
 * How the owner learns the Google subject for the operator configuration (issue #166, ADR-0033 §4) against the real
 * backend and `e2e/support/fake-oidc-server.mjs`: before the subject is configured Google sign-in is refused; the owner
 * signed in with the password opens /auth/google-account, makes a Google round trip and sees the verified issuer and
 * subject. Nothing is bound: Google sign-in is still refused afterwards. Needs a backend in the Transition mode WITHOUT
 * `Auth__Google__OwnerSubject` (e2e/README.md, «Вход через Google»); skipped unless `E2E_FAKE_OIDC_IDENTIFY` is set.
 */
test.describe.configure({ mode: 'serial' });
test.skip(!process.env['E2E_FAKE_OIDC_IDENTIFY'], 'E2E_FAKE_OIDC_IDENTIFY is not set: no backend in the Transition mode without an owner subject');

test('the password owner identifies the Google account; nothing is bound', async ({ page }) => {
  await page.goto('/login');
  await page.evaluate(() => localStorage.clear());
  await page.reload();
  await page.getByRole('button', { name: 'Войти через Google' }).click();
  await expect(page).toHaveURL(/\/login\?error=not_bound$/);
  await expect(page.getByRole('alert')).toHaveText('Вход через Google ещё не настроен.');

  await page.getByLabel('Пароль').fill(DEV_PASSWORD);
  await page.getByRole('button', { name: 'Войти', exact: true }).click();
  await expect(page).toHaveURL(/\/dashboard$/);

  await page.goto('/auth/google-account');
  await page.getByRole('button', { name: 'Проверить Google-аккаунт' }).click();
  await expect(page).toHaveURL(/\/auth\/google-account$/);
  await expect(page.locator('[data-google-subject]')).toHaveText(process.env['FAKE_OIDC_SUBJECT'] ?? 'e2e-owner-subject');
  await expect(page.locator('[data-google-issuer]')).toHaveText(/^http:\/\/localhost:\d+$/);

  await page.evaluate(() => localStorage.clear());
  await page.goto('/login');
  await page.getByRole('button', { name: 'Войти через Google' }).click();
  await expect(page).toHaveURL(/\/login\?error=not_bound$/);
});
