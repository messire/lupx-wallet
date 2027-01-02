import { readFileSync } from 'node:fs';
import path from 'node:path';
import type { CDPSession, Locator, Page, Request } from '@playwright/test';
import { test, expect, login, apiRequest, ensureAvailableCurrency } from './fixtures';

/**
 * UC-16, issue #128: a wallet card dragged onto another active wallet opens the shared «Новый перевод» form with
 * both wallets chosen — with real pointer input, in every theme of the registry (each wallet list renderer).
 *
 * Mouse: `page.mouse` down → moves in steps → up (the browser itself produces pointerdown/move/up, hit-testing and
 * the click that follows). Touch: CDP `Input.dispatchTouchEvent` in a `hasTouch` mobile context — a long press, then
 * a move (drag), a plain swipe (scrolls, no drag) and a tap (opens the wallet). No direct call of page methods,
 * no HTML5 `dragTo`.
 *
 * Data: three active wallets in EUR, USD and RUB and one archived wallet, created through the API once per test
 * and removed afterwards. Login: `login()` reuses the worker's session (one form login per file).
 */

interface ThemeMeta {
  readonly id: string;
  readonly label: string;
}

const catalog = JSON.parse(
  readFileSync(path.join(__dirname, '../src/app/themes/themes.json'), 'utf8'),
) as {
  storageKey: string;
  themes: ThemeMeta[];
};
const THEMES = catalog.themes;

const DESKTOP = { width: 1440, height: 900 };
const MOBILE = { width: 390, height: 844 };

interface SeedWallet {
  id: string;
  name: string;
  accountId: string;
}

interface Seed {
  eur: SeedWallet;
  usd: SeedWallet;
  rub: SeedWallet;
  archived: SeedWallet;
}

async function walletTypeId(page: Page): Promise<string> {
  const list = await apiRequest<{ data: { id: string }[] }>(page, 'GET', '/wallet-types?limit=100');
  const existing = list.body?.data[0]?.id;
  if (existing) {
    return existing;
  }
  const created = await apiRequest<{ id: string }>(page, 'POST', '/wallet-types', {
    name: 'E2E тип кошелька',
  });
  return created.body!.id;
}

const createdIds: string[] = [];
/** Lower in every later run (seconds since the epoch), so the newest seed leads the grid (displayOrder is ascending). */
const SEED_DISPLAY_ORDER = -Math.floor(Date.now() / 1000);

async function createApiWallet(
  page: Page,
  typeId: string,
  name: string,
  currencyCode: string,
  balance: string,
  displayOrder = SEED_DISPLAY_ORDER,
): Promise<SeedWallet> {
  const result = await apiRequest<{ id: string; accounts: { id: string }[] }>(
    page,
    'POST',
    '/wallets',
    {
      name,
      walletTypeId: typeId,
      currencyCode,
      initialBalanceAmount: balance,
      accountingStartDate: '2026-01-01',
      // Before the wallets of other scenarios and earlier runs in the same database: the seeded cards come first.
      displayOrder,
    },
  );
  expect(result.status, `POST /wallets ${name}`).toBe(201);
  createdIds.push(result.body!.id);
  namesById.set(result.body!.id, name);
  return { id: result.body!.id, name, accountId: result.body!.accounts[0].id };
}

async function seed(page: Page): Promise<Seed> {
  for (const code of ['EUR', 'USD', 'RUB']) {
    await ensureAvailableCurrency(page, code);
  }
  const typeId = await walletTypeId(page);
  const stamp = Date.now().toString(36);
  const names = {
    eur: `DnD EUR ${stamp}`,
    usd: `DnD USD ${stamp}`,
    rub: `DnD RUB ${stamp}`,
    archived: `DnD архив ${stamp}`,
  };
  const eur = await createApiWallet(page, typeId, names.eur, 'EUR', '1000');
  const usd = await createApiWallet(page, typeId, names.usd, 'USD', '500');
  const rub = await createApiWallet(page, typeId, names.rub, 'RUB', '0');
  const archived = await createApiWallet(page, typeId, names.archived, 'EUR', '0');
  expect((await apiRequest(page, 'POST', `/wallets/${archived.id}/archive`)).status).toBe(200);
  return { eur, usd, rub, archived };
}

/**
 * Rows after the seeded ones until the page scrolls by at least `minScroll` px below them. A fresh CI database (one shard,
 * its own backend) holds only a few wallets: the compact rows of #163 then fit the 390 × 844 viewport and a swipe has
 * nothing to scroll. The rows are removed by {@link cleanup}.
 */
async function ensurePageScrollsBelowSeed(page: Page, seedTopId: string, minScroll = 400): Promise<void> {
  const typeId = await walletTypeId(page);
  const stamp = Date.now().toString(36);
  for (let batch = 0; ; batch++) {
    await expect(card(page, seedTopId)).toBeVisible();
    const room = await card(page, seedTopId).evaluate(
      (element) => document.documentElement.scrollHeight - (element.getBoundingClientRect().top + window.scrollY - 70) - window.innerHeight,
    );
    if (room >= minScroll) {
      return;
    }
    expect(batch, 'filler rows make the wallets page scroll').toBeLessThan(6);
    for (let index = 0; index < 4; index++) {
      // After the seeded cards (their displayOrder is negative): the seed stays first, the fillers below it.
      await createApiWallet(page, typeId, `DnD ряд ${stamp} ${batch * 4 + index + 1}`, 'EUR', '0', 1_000_000);
    }
    await page.reload();
  }
}

async function cleanup(page: Page): Promise<void> {
  while (createdIds.length) {
    const id = createdIds.pop()!;
    const deleted = await apiRequest(page, 'DELETE', `/wallets/${id}`).catch(() => null);
    if (deleted?.status === 409) {
      await apiRequest(page, 'POST', `/wallets/${id}/archive`).catch(() => null);
    }
  }
}

async function useTheme(page: Page, themeId: string): Promise<void> {
  await page.evaluate(({ key, id }) => localStorage.setItem(key, id), {
    key: catalog.storageKey,
    id: themeId,
  });
  await page.goto('/wallets');
  await expect(page.locator('html')).toHaveAttribute('data-theme-ready', themeId);
}

function card(page: Page, walletId: string): Locator {
  return page.locator(`#main-content [data-wallet-id="${walletId}"]`).first();
}

/**
 * Where a user grabs a card: its name (the card's own link, which opens the wallet on a click). The «···» menu and the
 * card's buttons are controls of their own and do not start a drag.
 */
async function cardPoint(page: Page, walletId: string): Promise<{ x: number; y: number }> {
  const name = card(page, walletId)
    .getByRole('link', { name: walletName(page, walletId) })
    .first();
  await name.scrollIntoViewIfNeeded();
  const box = (await name.boundingBox())!;
  return {
    x: Math.round(box.x + Math.min(box.width / 2, 40)),
    y: Math.round(box.y + box.height / 2),
  };
}

const namesById = new Map<string, string>();

function walletName(_page: Page, walletId: string): string {
  return namesById.get(walletId)!;
}

/** Real mouse drag: press on A, move in steps onto B, release. Returns while still pressed if `release` is false. */
async function mouseDrag(
  page: Page,
  from: { x: number; y: number },
  to: { x: number; y: number },
  release = true,
): Promise<void> {
  await page.mouse.move(from.x, from.y);
  await page.mouse.down();
  await page.mouse.move(from.x + 4, from.y + 4, { steps: 2 });
  await page.mouse.move(to.x, to.y, { steps: 12 });
  if (release) {
    await page.mouse.up();
  }
}

function transferDialog(page: Page): Locator {
  return page.getByRole('dialog', { name: 'Новый перевод' });
}

async function expectPrefilled(page: Page, source: string, target: string): Promise<void> {
  const dialog = transferDialog(page);
  await expect(dialog).toBeVisible();
  await expect(
    dialog.locator('app-select[formcontrolname="sourceWalletId"]').getByRole('combobox'),
  ).toHaveText(source);
  await expect(
    dialog.locator('app-select[formcontrolname="targetWalletId"]').getByRole('combobox'),
  ).toHaveText(target);
}

function transferPosts(page: Page): Request[] {
  const posts: Request[] = [];
  page.on('request', (request) => {
    if (request.method() === 'POST' && new URL(request.url()).pathname === '/api/v1/transfers') {
      posts.push(request);
    }
  });
  return posts;
}

/** Touch input through CDP (`Input.dispatchTouchEvent`): the browser makes the pointer/touch events and the click. */
class Finger {
  private constructor(private readonly cdp: CDPSession) {}

  static async on(page: Page): Promise<Finger> {
    return new Finger(await page.context().newCDPSession(page));
  }

  private point(x: number, y: number) {
    return [{ x, y, id: 1, radiusX: 1, radiusY: 1, force: 1 }];
  }

  async down(x: number, y: number): Promise<void> {
    await this.cdp.send('Input.dispatchTouchEvent', {
      type: 'touchStart',
      touchPoints: this.point(x, y),
    });
  }

  async move(
    from: { x: number; y: number },
    to: { x: number; y: number },
    steps = 12,
  ): Promise<void> {
    for (let i = 1; i <= steps; i++) {
      await this.cdp.send('Input.dispatchTouchEvent', {
        type: 'touchMove',
        touchPoints: this.point(
          from.x + ((to.x - from.x) * i) / steps,
          from.y + ((to.y - from.y) * i) / steps,
        ),
      });
    }
  }

  async up(): Promise<void> {
    await this.cdp.send('Input.dispatchTouchEvent', { type: 'touchEnd', touchPoints: [] });
  }
}

/** Mobile: puts card A near the top of the viewport so that B, the next card, is on screen too. */
async function showCardsFrom(page: Page, walletId: string): Promise<void> {
  await card(page, walletId).evaluate((element) =>
    window.scrollBy(0, element.getBoundingClientRect().top - 70),
  );
  await page.waitForTimeout(100);
}

/** The card's name, as {@link cardPoint}, without scrolling (the caller placed the cards with {@link showCardsFrom}). */
async function cardTopPoint(page: Page, walletId: string): Promise<{ x: number; y: number }> {
  const box = (await card(page, walletId)
    .getByRole('link', { name: walletName(page, walletId) })
    .first()
    .boundingBox())!;
  return {
    x: Math.round(box.x + Math.min(box.width / 2, 40)),
    y: Math.round(box.y + box.height / 2),
  };
}

/** A press longer than the long press of the context menu (500 ms, shared/ui/context-menu/long-press.ts). */
const LONG_PRESS_WAIT_MS = 700;

async function expectNoDragLeft(page: Page): Promise<void> {
  await expect(page.locator('.wallet-drag-ghost')).toHaveCount(0);
  await expect(transferDialog(page)).toHaveCount(0);
  await expect(page.locator('#main-content .is-dragging')).toHaveCount(0);
}

test.afterEach(async ({ page }) => {
  await page.mouse.up().catch(() => undefined);
  await cleanup(page);
});

test.describe('mouse, every theme (1440 px)', () => {
  for (const theme of THEMES) {
    test(`${theme.id}: drag A onto B opens one prefilled transfer form; cancel sends nothing`, async ({
      page,
    }) => {
      await page.setViewportSize(DESKTOP);
      await login(page);
      const data = await seed(page);
      try {
        await useTheme(page, theme.id);
        const posts = transferPosts(page);
        await expect(card(page, data.eur.id)).toBeVisible();
        await expect(card(page, data.usd.id)).toBeVisible();

        const from = await cardPoint(page, data.eur.id);
        const to = await cardPoint(page, data.usd.id);
        await mouseDrag(page, from, to, false);
        // Visible feedback while the button is held: the ghost names both wallets.
        await expect(page.locator('.wallet-drag-ghost')).toContainText(`${data.eur.name}`);
        await expect(page.locator('.wallet-drag-ghost')).toContainText(`→ ${data.usd.name}`);
        await page.mouse.up();

        await expectPrefilled(page, data.eur.name, data.usd.name);
        await expect(transferDialog(page)).toHaveCount(1);
        await expect(page.locator('.wallet-drag-ghost')).toHaveCount(0);
        // The wallet detail did not open from the click that ends the drag.
        await expect(page).not.toHaveURL(/[?&]wallet=/);
        // Fee of #120 is part of the same form.
        await expect(transferDialog(page).getByText('Комиссия', { exact: true })).toBeVisible();

        await transferDialog(page).getByRole('button', { name: 'Отмена' }).click();
        await expect(transferDialog(page)).toBeHidden();
        await page.waitForTimeout(300);
        expect(posts).toHaveLength(0);
      } finally {
        await cleanup(page);
      }
    });
  }
});

test.describe('mouse: save, misses, click and menu (1440 px)', () => {
  test('different currencies: saving the prefilled form sends exactly one POST /transfers with A and B', async ({
    page,
  }) => {
    await page.setViewportSize(DESKTOP);
    await login(page);
    const data = await seed(page);
    try {
      await useTheme(page, 'noir');
      const posts = transferPosts(page);
      await mouseDrag(page, await cardPoint(page, data.usd.id), await cardPoint(page, data.rub.id));
      await expectPrefilled(page, data.usd.name, data.rub.name);

      const dialog = transferDialog(page);
      await dialog.locator('input[formcontrolname="amount"]').fill('10');
      // USD → RUB: the credited amount is filled from the current rate (any value is fine here).
      await expect(dialog.locator('input[formcontrolname="targetAmount"]')).not.toHaveValue('');
      const [response] = await Promise.all([
        page.waitForResponse(
          (res) =>
            res.request().method() === 'POST' &&
            new URL(res.url()).pathname === '/api/v1/transfers',
        ),
        dialog.getByRole('button', { name: 'Создать', exact: true }).click(),
      ]);
      expect(response.status()).toBe(201);
      await expect(dialog).toBeHidden();
      await expect(
        page.getByText(`Перевод «${data.usd.name}» → «${data.rub.name}» создан`),
      ).toBeVisible();
      await page.waitForTimeout(500);
      expect(posts).toHaveLength(1);
      const body = posts[0].postDataJSON() as {
        sourceAccountId: string;
        targetWalletId?: string;
        targetAccountId?: string;
        amount: string;
      };
      expect(body.sourceAccountId).toBe(data.usd.accountId);
      expect(
        body.targetWalletId === data.rub.id || body.targetAccountId === data.rub.accountId,
      ).toBe(true);
      expect(body.amount).toBe('10');
    } finally {
      await cleanup(page);
    }
  });

  test('drop on itself or outside the cards opens nothing; a click opens the wallet; right click opens its menu', async ({
    page,
  }) => {
    await page.setViewportSize(DESKTOP);
    await login(page);
    const data = await seed(page);
    try {
      await useTheme(page, 'cyberpunk');
      const from = await cardPoint(page, data.eur.id);

      // Onto itself.
      await mouseDrag(page, from, { x: from.x + 30, y: from.y + 8 });
      await expectNoDragLeft(page);
      await expect(page).not.toHaveURL(/[?&]wallet=/);

      // Outside every card (the page heading).
      const heading = (await page.locator('#main-content h1').first().boundingBox())!;
      await mouseDrag(page, from, { x: heading.x + 5, y: heading.y + heading.height / 2 });
      await expectNoDragLeft(page);
      await expect(page).not.toHaveURL(/[?&]wallet=/);

      // Escape while dragging cancels it.
      await mouseDrag(page, from, await cardPoint(page, data.usd.id), false);
      await expect(page.locator('.wallet-drag-ghost')).toBeVisible();
      await page.keyboard.press('Escape');
      await expect(page.locator('.wallet-drag-ghost')).toHaveCount(0);
      await page.mouse.up();
      await expectNoDragLeft(page);

      // A plain click still selects the wallet: its detail is in the panel beside the list (#163), no dialog.
      await page.mouse.click(from.x, from.y);
      await expect(page).toHaveURL(new RegExp(`[?&]wallet=${data.eur.id}`));
      await expect(card(page, data.eur.id)).toHaveClass(/--selected/);
      await expect(page.locator('[data-wallet-panel] .detail__name')).toHaveText(data.eur.name);
      await expect(page.getByRole('dialog')).toHaveCount(0);

      // Right click: the wallet context menu (#65), no drag.
      await page.mouse.click(from.x, from.y, { button: 'right' });
      await expect(page.getByRole('menu')).toBeVisible();
      await page.keyboard.press('Escape');
      await expect(page.getByRole('menu')).toHaveCount(0);
      await expectNoDragLeft(page);
    } finally {
      await cleanup(page);
    }
  });

  test('archived tab: an archived card does not drag; theme switch during a drag leaves no ghost', async ({
    page,
  }) => {
    await page.setViewportSize(DESKTOP);
    await login(page);
    const data = await seed(page);
    try {
      await useTheme(page, 'ronin');
      await page.getByRole('button', { name: 'Архивные', exact: true }).click();
      await expect(card(page, data.archived.id)).toBeVisible();
      const from = await cardPoint(page, data.archived.id);
      await page.mouse.move(from.x, from.y);
      await page.mouse.down();
      await page.mouse.move(from.x + 80, from.y + 60, { steps: 8 });
      await expect(page.locator('.wallet-drag-ghost')).toHaveCount(0);
      await page.mouse.up();
      await expectNoDragLeft(page);
      // Not a drag: press and release on the same card is the card's click (it opens the archived wallet).
      if (/[?&]wallet=/.test(page.url())) {
        await page.keyboard.press('Escape');
        await expect(page).not.toHaveURL(/[?&]wallet=/);
      }

      await page.getByRole('button', { name: 'Активные', exact: true }).click();
      await mouseDrag(
        page,
        await cardPoint(page, data.eur.id),
        await cardPoint(page, data.usd.id),
        false,
      );
      await expect(page.locator('.wallet-drag-ghost')).toBeVisible();
      // Another theme applied while the button is held: the shell's theme picker (dev-mode `ng` debug API of the
      // e2e dev server; a click on the picker would itself be a pointer event of the held mouse).
      await page.evaluate(() => {
        const ng = (
          window as unknown as {
            ng: { getComponent(element: Element): { selectTheme(id: string): void } };
          }
        ).ng;
        ng.getComponent(document.querySelector('app-shell')!).selectTheme('solarpunk');
      });
      await expect(page.locator('html')).toHaveAttribute('data-theme-ready', 'solarpunk');
      await expect(page.locator('.wallet-drag-ghost')).toHaveCount(0);
      await page.mouse.up();
      await expectNoDragLeft(page);
    } finally {
      await cleanup(page);
    }
  });
});

test.describe('touch, every theme (390 px)', () => {
  test.use({ hasTouch: true, isMobile: true, viewport: MOBILE });

  for (const theme of THEMES) {
    test(`${theme.id}: long press A, move onto B opens the prefilled form`, async ({ page }) => {
      await login(page);
      const data = await seed(page);
      try {
        await useTheme(page, theme.id);
        const posts = transferPosts(page);
        await showCardsFrom(page, data.eur.id);
        const from = await cardTopPoint(page, data.eur.id);
        const to = await cardTopPoint(page, data.usd.id);
        const finger = await Finger.on(page);
        await finger.down(from.x, from.y);
        await page.waitForTimeout(LONG_PRESS_WAIT_MS);
        // The long press opened the context menu; moving on drags the card instead.
        await finger.move(from, to);
        await expect(page.locator('.wallet-drag-ghost')).toContainText(`→ ${data.usd.name}`);
        await finger.up();
        await expectPrefilled(page, data.eur.name, data.usd.name);
        await expect(page.getByRole('menu')).toHaveCount(0);
        await transferDialog(page).getByRole('button', { name: 'Отмена' }).click();
        await expect(transferDialog(page)).toBeHidden();
        expect(posts).toHaveLength(0);
      } finally {
        await cleanup(page);
      }
    });
  }

  test('swipe scrolls without a drag; tap opens the wallet; long press without a move opens the menu; drop outside opens nothing', async ({
    page,
  }) => {
    await login(page);
    const data = await seed(page);
    try {
      await useTheme(page, 'corsair');
      await ensurePageScrollsBelowSeed(page, data.usd.id);
      await showCardsFrom(page, data.usd.id);
      const finger = await Finger.on(page);

      // Swipe down over card B (the page scrolls up — it is scrolled down to the cards): no ghost, no menu, no form.
      const start = await cardTopPoint(page, data.usd.id);
      const scrollBefore = await page.evaluate(() => window.scrollY);
      expect(scrollBefore).toBeGreaterThan(0);
      await finger.down(start.x, start.y);
      await finger.move(start, { x: start.x, y: start.y + 200 }, 10);
      await finger.up();
      await expect.poll(() => page.evaluate(() => window.scrollY)).toBeLessThan(scrollBefore);
      // Let the fling end: a tap during a fling only stops it (no click), as on a phone.
      await expect
        .poll(async () => {
          const first = await page.evaluate(() => window.scrollY);
          await page.waitForTimeout(250);
          return (await page.evaluate(() => window.scrollY)) === first;
        })
        .toBe(true);
      await expect(page.getByRole('menu')).toHaveCount(0);
      await expectNoDragLeft(page);

      // Tap opens the wallet detail.
      await showCardsFrom(page, data.eur.id);
      const tap = await cardTopPoint(page, data.eur.id);
      await page.touchscreen.tap(tap.x, tap.y);
      await expect(page).toHaveURL(new RegExp(`[?&]wallet=${data.eur.id}`));
      await page.goBack();
      await expect(page).not.toHaveURL(/[?&]wallet=/);

      // Long press without a move: the context menu, no drag, and its release does not open the wallet.
      await showCardsFrom(page, data.eur.id);
      const press = await cardTopPoint(page, data.eur.id);
      await finger.down(press.x, press.y);
      await page.waitForTimeout(LONG_PRESS_WAIT_MS);
      await finger.up();
      await expect(page.getByRole('menu')).toBeVisible();
      await expect(page).not.toHaveURL(/[?&]wallet=/);
      await page.keyboard.press('Escape');
      await expect(page.getByRole('menu')).toHaveCount(0);

      // Long press, move onto the page heading (no card): nothing opens, nothing is left behind.
      await showCardsFrom(page, data.eur.id);
      const from = await cardTopPoint(page, data.eur.id);
      await finger.down(from.x, from.y);
      await page.waitForTimeout(LONG_PRESS_WAIT_MS);
      await finger.move(from, { x: from.x, y: 30 });
      await finger.up();
      await expectNoDragLeft(page);
      await expect(page).not.toHaveURL(/[?&]wallet=/);
    } finally {
      await cleanup(page);
    }
  });
});
