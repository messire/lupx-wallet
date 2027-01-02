import { test, expect, devices } from '@playwright/test';

// EMULATION ONLY (Chromium device emulation: viewport, DPR, touch, mobile UA) — not a physical device, not real Google.
const phones = {
  'Pixel 7': devices['Pixel 7'],
  'iPhone 13 (chromium)': { ...devices['iPhone 13'], defaultBrowserType: 'chromium' as const },
};

for (const [name, device] of Object.entries(phones)) {
  test.describe(`EMULATION ${name}`, () => {
    const { defaultBrowserType: _b, ...rest } = device as typeof device & { defaultBrowserType?: string };
    test.use({ ...rest });

    test('Google sign-in via fake provider: tap, dashboard, reload, no overflow, logout', async ({ page }) => {
      await page.goto('/login');
      await page.evaluate(() => localStorage.clear());
      await page.reload();
      const button = page.getByRole('button', { name: 'Войти через Google' });
      await expect(button).toBeVisible();
      const box = await button.boundingBox();
      expect(box!.height).toBeGreaterThanOrEqual(40);
      expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true);
      await button.tap();
      await expect(page).toHaveURL(/\/dashboard$/);
      expect(page.url()).not.toContain('code=');
      expect(await page.evaluate(() => window.location.hash)).toBe('');
      const token = await page.evaluate(() => localStorage.getItem('lupexwallet.auth.token'));
      const payload = JSON.parse(Buffer.from(token!.split('.')[1], 'base64url').toString('utf8'));
      expect(payload).toMatchObject({ sub: 'lupex-wallet-user', amr: 'google' });
      await page.reload();
      await expect(page).toHaveURL(/\/dashboard$/);
      expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true);
      await page.goto('/settings/appearance');
      await page.getByRole('button', { name: 'Выйти из приложения' }).tap();
      await expect(page).toHaveURL(/\/login$/);
      await page.screenshot({ path: `/tmp/v166/mobile-${name.replace(/\W+/g, '_')}.png` });
    });
  });
}
