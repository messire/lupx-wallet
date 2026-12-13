import type { Page } from '@playwright/test';
import { test, expect, login, apiRequest, ruDate } from './fixtures';

/**
 * Business date (ADR-0020 §1, R0 #84): «Настройки → Часовой пояс» on the real API. The browser runs in Europe/Belgrade
 * (Playwright `timezoneId`), so the stored zone and the suggested browser zone can differ: the page shows the stored
 * zone (UTC «установлен по умолчанию» right after the migration), never changes it by itself, saves a zone picked in
 * the list and the browser zone by an explicit click, and the choice survives a reload.
 *
 * One `login()`. The test changes the shared singleton setting and restores the original zone at the end (the server
 * then keeps `timeZoneIsDefault = false` — the default flag cannot be restored through the API, so the UTC-default
 * label is checked only when the database still has it).
 */

interface UserSettingsDto {
  timeZoneId: string;
  timeZoneIsDefault: boolean;
  businessDate: string;
  updatedAt: string;
}

const BROWSER_ZONE = 'Europe/Belgrade';
const PICKED_ZONE = 'Asia/Tokyo';

test.use({ timezoneId: BROWSER_ZONE });

/** Today in `timeZone`, `yyyy-MM-dd` (the same formula as the app). */
function todayIn(timeZone: string): string {
  return new Intl.DateTimeFormat('en-CA', { timeZone, year: 'numeric', month: '2-digit', day: '2-digit' }).format(new Date());
}

async function readSettings(page: Page): Promise<UserSettingsDto> {
  const result = await apiRequest<UserSettingsDto>(page, 'GET', '/settings');
  expect(result.status).toBe(200);
  return result.body!;
}

test('Часовой пояс: UTC по умолчанию, выбор зоны, предложение зоны браузера, сохранение после перезагрузки', async ({ page }) => {
  await login(page);
  const original = await readSettings(page);
  const combobox = page.locator('[data-time-zone-select]').getByRole('combobox');
  const businessDate = page.locator('[data-business-date]');

  try {
    await page.goto('/settings/time-zone');
    await expect(page.getByRole('heading', { level: 1, name: 'Часовой пояс' })).toBeVisible();
    await expect(combobox).toHaveValue(new RegExp(`^${original.timeZoneId.replace('/', '\\/')} —`));
    await expect(businessDate).toHaveText(`Сегодня: ${ruDate(todayIn(original.timeZoneId))}`);
    if (original.timeZoneIsDefault) {
      await expect(page.locator('[data-time-zone-default]')).toHaveText('UTC — установлен по умолчанию');
    }
    // Nothing is saved on opening the page, even though the browser zone differs.
    expect((await readSettings(page)).timeZoneId).toBe(original.timeZoneId);

    // A zone picked in the list is saved with «Сохранить».
    await combobox.click();
    await combobox.fill(PICKED_ZONE);
    await page.getByRole('option', { name: new RegExp(`^${PICKED_ZONE} —`) }).click();
    await page.locator('[data-time-zone-save]').getByRole('button').click();
    await expect(page.locator('[data-time-zone-default]')).toHaveCount(0);
    await expect(businessDate).toHaveText(`Сегодня: ${ruDate(todayIn(PICKED_ZONE))}`);
    expect((await readSettings(page)).timeZoneId).toBe(PICKED_ZONE);

    await page.reload();
    await expect(combobox).toHaveValue(new RegExp(`^${PICKED_ZONE} —`));
    await expect(businessDate).toHaveText(`Сегодня: ${ruDate(todayIn(PICKED_ZONE))}`);

    // The browser zone is only offered; one click saves it.
    const useBrowserZone = page.locator('[data-time-zone-browser]').getByRole('button');
    await expect(useBrowserZone).toHaveText(`Использовать ${BROWSER_ZONE}`);
    await useBrowserZone.click();
    await expect(page.locator('[data-time-zone-browser]')).toHaveCount(0);
    await expect(combobox).toHaveValue(new RegExp(`^${BROWSER_ZONE.replace('/', '\\/')} —`));

    await page.reload();
    await expect(combobox).toHaveValue(new RegExp(`^${BROWSER_ZONE.replace('/', '\\/')} —`));
    const stored = await readSettings(page);
    expect(stored.timeZoneId).toBe(BROWSER_ZONE);
    expect(stored.timeZoneIsDefault).toBe(false);
    expect(stored.businessDate).toBe(todayIn(BROWSER_ZONE));
  } finally {
    await apiRequest(page, 'PATCH', '/settings', { timeZoneId: original.timeZoneId });
  }
});
