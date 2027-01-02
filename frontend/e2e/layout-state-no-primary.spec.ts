import type { Page } from '@playwright/test';
import { test, expect, login, apiRequest, ensureAvailableCurrency, isoDateDaysAgo } from './fixtures';
import { expectStateManifest, runStateCombination, stateCombinations, THEMES } from './support/layout-measure';

/**
 * Issue #165 — the state «нет основного кошелька» on «Главная», «Кошельки» and «Финансовый план» in every released theme of
 * the registry at 1440×900, 768×900 and 390×900 (3 × 8 × 3 = 72 combinations). Runs in every CI run (unlike the filled
 * matrix `layout-matrix.spec.ts`, opt-in).
 *
 * A shard's database always has a primary wallet once any spec created one, and a primary wallet with history cannot be
 * deleted, so the state is produced in the browser from the server's own answers: the real wallets with `isPrimary: false`,
 * and every `GET /reporting/**` answered as the server answers without a primary wallet (404, «Основной кошелёк не найден.»,
 * ReportingEndpointsExtensions). At least one real wallet exists (created here if the database has none).
 *
 * Per combination: the size first, the theme, the route opened directly; theme, fonts and the state awaited (a loading
 * placeholder fails); the first screen and the measurements (horizontal page scroll, clipped amounts, amounts outside the
 * viewport, overlaps of the key blocks, actions under the fixed bottom bar) go to `E2E_LAYOUT_DIR` (default
 * `e2e/screenshots/issue165`)/`states/no-primary`; the last test asserts 72 unique combinations and no deviation.
 */

// Not serial: a failing theme does not hide the others; the last test fails on any missing combination.

const STATE = 'no-primary';
const COMBOS = stateCombinations(STATE, [
  { id: 'dashboard', path: '/dashboard' },
  { id: 'wallets', path: '/wallets' },
  { id: 'planning', path: '/planning' },
]);
const NO_PRIMARY = { title: 'Primary wallet not found', status: 404, detail: 'Основной кошелёк не найден.' };
let createdWalletId: string | null = null;

async function withoutPrimary(page: Page): Promise<void> {
  await page.route(/\/api\/v1\/reporting\//, (route) =>
    route.request().method() === 'GET'
      ? route.fulfill({ status: 404, contentType: 'application/problem+json', body: JSON.stringify(NO_PRIMARY) })
      : route.continue(),
  );
  await page.route(/\/api\/v1\/wallets(\/[^/?]+)?(\?.*)?$/, async (route) => {
    if (route.request().method() !== 'GET') return route.continue();
    const response = await route.fetch();
    const body = (await response.json()) as { data?: Array<{ isPrimary: boolean }>; isPrimary?: boolean };
    if (Array.isArray(body.data)) body.data = body.data.map((wallet) => ({ ...wallet, isPrimary: false }));
    if (typeof body.isPrimary === 'boolean') body.isPrimary = false;
    return route.fulfill({ response, json: body });
  });
}

async function expectNoPrimaryState(page: Page, route: string): Promise<void> {
  const main = page.locator('#main-content');
  if (route === 'dashboard') {
    await expect(main.getByText('Назначьте основной кошелёк').first()).toBeVisible();
    await expect(main.locator('[data-metric="daily-limit"]')).toHaveCount(0);
    await expect(main.locator('.dash-cell--quick')).toBeVisible();
  } else if (route === 'wallets') {
    await expect(main.getByText('Сводка появится после назначения основного кошелька').first()).toBeVisible();
    await expect(main.locator('[data-wallet-card]').first()).toBeVisible();
    await expect(main.locator('app-error-state')).toHaveCount(0);
  } else {
    // «Финансовый план» has no onboarding of its own: the server's reason with a retry, never zeros in the summary.
    // (a theme may render its own error block: the alert with the server's reason is what counts).
    await expect(main.getByRole('alert').filter({ hasText: 'Основной кошелёк не найден' }).filter({ visible: true })).toHaveCount(1);
    await expect(main.locator('[data-summary]')).toHaveCount(0);
  }
}

test.beforeAll(async ({ browser }, testInfo) => {
  const page = await browser.newPage({ baseURL: testInfo.project.use.baseURL });
  await login(page);
  const wallets = await apiRequest<{ data: Array<{ id: string }> }>(page, 'GET', '/wallets?limit=1');
  if ((wallets.body?.data.length ?? 0) === 0) {
    await ensureAvailableCurrency(page, 'USD');
    const types = await apiRequest<{ data: Array<{ id: string }> }>(page, 'GET', '/wallet-types?limit=100');
    const walletTypeId = types.body?.data[0]?.id ?? (await apiRequest<{ id: string }>(page, 'POST', '/wallet-types', { name: 'E2E тип кошелька' })).body!.id;
    const created = await apiRequest<{ id: string }>(page, 'POST', '/wallets', {
      name: `E2E 165 без основного ${Date.now()}`,
      walletTypeId,
      currencyCode: 'USD',
      initialBalanceAmount: '100',
      accountingStartDate: isoDateDaysAgo(0),
    });
    expect(created.status, JSON.stringify(created.body)).toBe(201);
    createdWalletId = created.body!.id;
  }
  await page.close();
});

test.beforeEach(async ({ page }) => {
  await login(page);
  await withoutPrimary(page);
});

for (const theme of THEMES) {
  test(`нет основного кошелька, тема ${theme.id}: 3 маршрута × 1440/768/390`, async ({ page }) => {
    test.setTimeout(180_000);
    for (const combo of COMBOS.filter((c) => c.theme === theme.id)) {
      await test.step(combo.id, () => runStateCombination(page, combo, (p) => expectNoPrimaryState(p, combo.route)));
    }
  });
}

test('нет основного кошелька: ровно 72 сочетания, без отклонений раскладки', async () => {
  expect(COMBOS).toHaveLength(72);
  expectStateManifest(STATE, COMBOS);
});

test.afterAll(async ({ browser }, testInfo) => {
  if (!createdWalletId) return;
  const page = await browser.newPage({ baseURL: testInfo.project.use.baseURL });
  await login(page);
  await apiRequest(page, 'DELETE', `/wallets/${createdWalletId}`).catch(() => undefined);
  await page.close();
});
