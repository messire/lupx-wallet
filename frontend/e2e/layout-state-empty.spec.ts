import type { Page } from '@playwright/test';
import { test, expect, login } from './fixtures';
import { expectStateManifest, runStateCombination, stateCombinations, THEMES } from './support/layout-measure';

/**
 * Issue #165 — the empty state (no wallet at all) on «Главная», «Кошельки» and «Финансовый план» in every released theme of
 * the registry at 1440×900, 768×900 and 390×900 (3 × 8 × 3 = 72 combinations), in every CI run.
 *
 * The shard's database is shared with the other spec files of the shard, so the empty list is produced in the browser from
 * the server's own answers for an empty database: `GET /wallets` is the real answer with an empty page, and every
 * `GET /reporting/**` answers 404 «Основной кошелёк не найден.» (with no wallet there is no primary one). Measurements and
 * first screens as in `layout-state-no-primary.spec.ts`, in `states/empty`.
 */

// Not serial: a failing theme does not hide the others; the last test fails on any missing combination.

const STATE = 'empty';
const COMBOS = stateCombinations(STATE, [
  { id: 'dashboard', path: '/dashboard' },
  { id: 'wallets', path: '/wallets' },
  { id: 'planning', path: '/planning' },
]);
const NO_PRIMARY = { title: 'Primary wallet not found', status: 404, detail: 'Основной кошелёк не найден.' };

async function withoutWallets(page: Page): Promise<void> {
  await page.route(/\/api\/v1\/reporting\//, (route) =>
    route.request().method() === 'GET'
      ? route.fulfill({ status: 404, contentType: 'application/problem+json', body: JSON.stringify(NO_PRIMARY) })
      : route.continue(),
  );
  await page.route(/\/api\/v1\/wallets(\?.*)?$/, async (route) => {
    if (route.request().method() !== 'GET') return route.continue();
    const response = await route.fetch();
    const body = (await response.json()) as Record<string, unknown>;
    const empty: Record<string, unknown> = { ...body, data: [] };
    for (const key of ['total', 'totalCount', 'count']) if (typeof body[key] === 'number') empty[key] = 0;
    return route.fulfill({ response, json: empty });
  });
}

async function expectEmptyState(page: Page, route: string): Promise<void> {
  const main = page.locator('#main-content');
  if (route === 'dashboard') {
    await expect(main.getByText('Создайте первый кошелёк').first()).toBeVisible();
    await expect(main.locator('.dash-cell--quick')).toHaveCount(0);
    await expect(main.locator('[data-metric="daily-limit"]')).toHaveCount(0);
  } else if (route === 'wallets') {
    await expect(main.getByText('Кошельков пока нет').first()).toBeVisible();
    await expect(main.locator('[data-wallet-card]')).toHaveCount(0);
    await expect(main.locator('[data-wallet-panel]')).toHaveCount(0);
    await expect(main.getByText('Сводка появится после назначения основного кошелька').first()).toBeVisible();
  } else {
    // (a theme may render its own error block: the alert with the server's reason is what counts).
    await expect(main.getByRole('alert').filter({ hasText: 'Основной кошелёк не найден' }).filter({ visible: true })).toHaveCount(1);
    await expect(main.locator('[data-summary]')).toHaveCount(0);
  }
}

test.beforeEach(async ({ page }) => {
  await login(page);
  await withoutWallets(page);
});

for (const theme of THEMES) {
  test(`пустой список кошельков, тема ${theme.id}: 3 маршрута × 1440/768/390`, async ({ page }) => {
    test.setTimeout(180_000);
    for (const combo of COMBOS.filter((c) => c.theme === theme.id)) {
      await test.step(combo.id, () => runStateCombination(page, combo, (p) => expectEmptyState(p, combo.route)));
    }
  });
}

test('пустой список кошельков: ровно 72 сочетания, без отклонений раскладки', async () => {
  expect(COMBOS).toHaveLength(72);
  expectStateManifest(STATE, COMBOS);
});
