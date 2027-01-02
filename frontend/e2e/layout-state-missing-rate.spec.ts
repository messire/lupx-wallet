import type { Page } from '@playwright/test';
import { test, expect, login, apiRequest, ensureAvailableCurrency, isoDateDaysAgo } from './fixtures';
import { RATES_STUB_URL } from './support/rates-stub-client';
import { expectStateManifest, runStateCombination, stateCombinations, THEMES } from './support/layout-measure';

/**
 * Issue #165 — a missing rate on «Главная», «Кошельки» and «Финансовый план» in every released theme of the registry at
 * 1440×900, 768×900 and 390×900 (3 × 8 × 3 = 72 combinations), in every CI run, on real data: a wallet of 50 000 JPY — the
 * rates stub (`e2e/support/rates-stub.mjs`) lists JPY without any rate — next to the primary wallet. Nothing is intercepted.
 * Expected: «Главная» marks the totals incomplete («Счета без курса не учтены»), «Кошельки» names the wallet left out of the
 * summary and shows its own balance in JPY, «Финансовый план» names the pair «Нет курса JPY → …». No zero replaces the
 * missing value. Measurements and first screens as in `layout-state-no-primary.spec.ts`, in `states/missing-rate`.
 *
 * Needs the stub (`E2E_RATES_STUB_URL`, e2e/README.md): skipped locally without it, fails in CI. The JPY wallet (and a primary
 * USD wallet, when the database has none) is deleted at the end.
 */

// Not serial: a failing theme does not hide the others; the last test fails on any missing combination.

const STATE = 'missing-rate';
const stamp = Date.now();
const jpyName = `E2E 165 без курса ${stamp}`;
let jpyWalletId = '';
let createdPrimaryId: string | null = null;
const COMBOS = stateCombinations(STATE, [
  { id: 'dashboard', path: '/dashboard' },
  { id: 'wallets', path: '/wallets' },
  { id: 'planning', path: '/planning' },
]);

test.skip(!RATES_STUB_URL && !process.env['CI'], 'needs the rates stub: E2E_RATES_STUB_URL (e2e/README.md)');

async function expectMissingRateState(page: Page, route: string): Promise<void> {
  const main = page.locator('#main-content');
  await expect(main.locator('app-error-state').filter({ visible: true })).toHaveCount(0);
  if (route === 'dashboard') {
    await expect(main.getByText(/без курса не учтены/).first()).toBeVisible();
  } else if (route === 'wallets') {
    const note = main.locator('.summary__note', { hasText: 'без курса не учтены' });
    await expect(note).toBeVisible();
    await expect(note).toContainText(jpyName);
    const row = main.locator(`[data-wallet-card][data-wallet-id="${jpyWalletId}"]`);
    await expect(row).toBeVisible();
    await expect(row).toContainText(/50[\s\u00a0\u202f]?000\s*JPY/);
  } else {
    await expect(main.getByText(/Нет курса JPY → [A-Z]{3}/).first()).toBeVisible();
    await expect(main.locator('[data-summary]')).toHaveCount(4);
  }
}

test.beforeAll(async ({ browser }, testInfo) => {
  expect(RATES_STUB_URL, 'CI runs this file against the rates stub: set E2E_RATES_STUB_URL').toBeTruthy();
  const page = await browser.newPage({ baseURL: testInfo.project.use.baseURL });
  await login(page);
  // JPY is offered by the stub (listed without a rate); fails otherwise.
  for (const code of ['USD', 'JPY']) await ensureAvailableCurrency(page, code);
  const types = await apiRequest<{ data: Array<{ id: string }> }>(page, 'GET', '/wallet-types?limit=100');
  const walletTypeId = types.body?.data[0]?.id ?? (await apiRequest<{ id: string }>(page, 'POST', '/wallet-types', { name: 'E2E тип кошелька' })).body!.id;
  const create = async (name: string, currencyCode: string, initialBalanceAmount: string) => {
    const created = await apiRequest<{ id: string }>(page, 'POST', '/wallets', { name, walletTypeId, currencyCode, initialBalanceAmount, accountingStartDate: isoDateDaysAgo(0) });
    expect(created.status, JSON.stringify(created.body)).toBe(201);
    return created.body!.id;
  };
  const wallets = await apiRequest<{ data: Array<{ id: string; isPrimary: boolean }> }>(page, 'GET', '/wallets?limit=100');
  if (!wallets.body?.data.some((wallet) => wallet.isPrimary)) {
    createdPrimaryId = await create(`E2E 165 основной ${stamp}`, 'USD', '1000');
    const primary = await apiRequest(page, 'POST', `/wallets/${createdPrimaryId}/set-primary`);
    expect(primary.status, JSON.stringify(primary.body)).toBeLessThan(300);
  }
  jpyWalletId = await create(jpyName, 'JPY', '50000');
  await page.close();
});

test.beforeEach(async ({ page }) => {
  await login(page);
});

for (const theme of THEMES) {
  test(`нет курса JPY, тема ${theme.id}: 3 маршрута × 1440/768/390`, async ({ page }) => {
    test.setTimeout(180_000);
    for (const combo of COMBOS.filter((c) => c.theme === theme.id)) {
      await test.step(combo.id, () => runStateCombination(page, combo, (p) => expectMissingRateState(p, combo.route)));
    }
  });
}

test('нет курса: ровно 72 сочетания, без отклонений раскладки', async () => {
  expect(COMBOS).toHaveLength(72);
  expectStateManifest(STATE, COMBOS);
});

test.afterAll(async ({ browser }, testInfo) => {
  if (!jpyWalletId && !createdPrimaryId) return;
  const page = await browser.newPage({ baseURL: testInfo.project.use.baseURL });
  await login(page);
  // Other spec files of the shard see complete totals again (no history: the wallets are deleted, not archived).
  if (jpyWalletId) await apiRequest(page, 'DELETE', `/wallets/${jpyWalletId}`).catch(() => undefined);
  if (createdPrimaryId) await apiRequest(page, 'DELETE', `/wallets/${createdPrimaryId}`).catch(() => undefined);
  await page.close();
});
