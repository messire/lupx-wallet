import { readFileSync } from 'node:fs';
import { Locator, Page } from '@playwright/test';
import { test, expect, login, apiRequest, chooseOption } from './fixtures';

/**
 * Issue #161 — «проверить существующий адресный резерв после миграции» in the browser. The data are not created by this
 * spec: `e2e/support/legacy-addressed-reserve.sh` writes two addressed positions of one fund in the OLD schema (before the
 * ReservePositions migration) on its own database and starts the backend, which migrates them at startup:
 *   - 250 USD on the USD account (reserve 300, release 50; no position id in the old row),
 *   - 40 EUR on the EUR account (a legacy surrogate id), the fund in USD.
 * The fund card shows both positions with their nominal, the equivalent of the EUR one in the fund currency and the addressed
 * account; a release by the EUR position through «Снять резерв» sends its `allocationId` and changes only it.
 *
 * Runs only with `E2E_LEGACY_RESERVE_FILE` (the ids written by the script, which also runs this spec): CI runs it in shard 1
 * as a separate step after the shard's own specs; everywhere else it is skipped (e2e/README.md). The stand's backend has its
 * own port (`apiBaseUrl` of the file, 5087), the dev server's app calls the suite's API (`E2E_APP_API_BASE_URL`, default
 * http://localhost:5086/api/v1 of environment.development.ts): every request of the page to that address is sent to the
 * stand's backend instead, so the suite's backend and database are never touched.
 */

interface MoneyDto {
  amount: string;
  currencyId: string;
}

interface AllocationDto {
  id: string;
  walletId: string;
  accountId: string | null;
  amount: MoneyDto;
  convertedAmount: MoneyDto | null;
  deficit: MoneyDto;
}

interface FundDto {
  id: string;
  currencyId: string;
  reserved: MoneyDto;
  hasAllocationHistory: boolean;
  allocations: AllocationDto[];
}

interface LegacyStand {
  walletId: string;
  walletName: string;
  usdAccountId: string;
  eurAccountId: string;
  usdCurrencyId: string;
  eurCurrencyId: string;
  fundId: string;
  fundName: string;
  legacyPositionId: string;
  apiBaseUrl: string;
}

const STAND_FILE = process.env['E2E_LEGACY_RESERVE_FILE'];

test.skip(!STAND_FILE, 'needs the legacy stand: bash e2e/support/legacy-addressed-reserve.sh, then E2E_LEGACY_RESERVE_FILE (e2e/README.md)');

test.describe.configure({ mode: 'serial' });

const stand = (): LegacyStand => JSON.parse(readFileSync(STAND_FILE!, 'utf8')) as LegacyStand;

const APP_API_BASE_URL = (process.env['E2E_APP_API_BASE_URL'] ?? 'http://localhost:5086/api/v1').replace(/\/$/, '');

test.use({ serviceWorkers: 'block' });

const amountOf = (money: MoneyDto | null | undefined): number => Number(money?.amount ?? NaN);

/** `43.2` → a regexp for the displayed amount (exact decimal strings of the API, ADR-0005: «43.2», «43.20»). */
function moneyText(value: number, code: string): RegExp {
  const [whole, fraction = ''] = String(value).split('.');
  const decimals = fraction ? `[.,]${fraction}0*` : '(?:[.,]0+)?';
  return new RegExp(`^\\s*${whole}${decimals}\\s*${code}\\s*$`);
}

async function getFund(page: Page, fundId: string): Promise<FundDto> {
  const { status, body } = await apiRequest<FundDto>(page, 'GET', `/funds/${fundId}`);
  expect(status).toBe(200);
  return body!;
}

function fundCard(page: Page, fundName: string): Locator {
  return page.locator('.fund-card', { hasText: fundName });
}

async function cardPosition(page: Page, fundName: string, allocationId: string): Promise<Locator> {
  await page.goto('/funds');
  const position = fundCard(page, fundName).locator(`li[data-allocation-id="${allocationId}"]`);
  await expect(position).toHaveCount(1);
  return position;
}

function positionValue(position: Locator, label: string): Locator {
  return position.locator(`[data-label="${label}"] dd`);
}

/** The position of the account, after the migration (it has an id now). */
function positionOf(fund: FundDto, accountId: string): AllocationDto {
  const position = fund.allocations.find((allocation) => allocation.accountId === accountId);
  expect(position, `a position on the account ${accountId}`).toBeTruthy();
  return position!;
}

test.beforeEach(async ({ page }) => {
  const standApi = stand().apiBaseUrl.replace(/\/$/, '');
  expect(process.env['E2E_API_BASE_URL'], 'apiRequest must call the stand\'s backend, not the suite\'s').toBe(standApi);
  if (standApi !== APP_API_BASE_URL) {
    await page.route(
      (url) => url.href.startsWith(`${APP_API_BASE_URL}/`),
      (route) => route.continue({ url: standApi + route.request().url().slice(APP_API_BASE_URL.length) }),
    );
  }
  await login(page);
});

test('the migrated addressed positions are on the fund card: nominal, equivalent, account', async ({ page }) => {
  const { fundId, fundName, walletName, usdAccountId, eurAccountId, usdCurrencyId, eurCurrencyId, legacyPositionId } = stand();
  // The EUR equivalent needs the EUR → USD rate (rates stub, 1.08), loaded by the backend's refresh after its start.
  await expect
    .poll(async () => (await getFund(page, fundId)).allocations.find((a) => a.accountId === eurAccountId)?.convertedAmount?.amount ?? null, {
      message: 'the EUR position has an equivalent in USD',
      timeout: 60_000,
    })
    .not.toBeNull();
  const fund = await getFund(page, fundId);
  expect(fund.hasAllocationHistory).toBe(true);
  expect(fund.allocations).toHaveLength(2);
  const usd = positionOf(fund, usdAccountId);
  const eur = positionOf(fund, eurAccountId);
  expect(usd.id, 'a position without an id in the old schema gets one').toBeTruthy();
  expect(eur.id, 'a legacy id is kept').toBe(legacyPositionId);
  expect([usd.amount.currencyId, amountOf(usd.amount)]).toEqual([usdCurrencyId, 250]);
  expect([eur.amount.currencyId, amountOf(eur.amount)]).toEqual([eurCurrencyId, 40]);
  expect(amountOf(eur.convertedAmount)).toBeCloseTo(43.2, 6);
  expect(amountOf(fund.reserved)).toBeCloseTo(293.2, 6);

  const usdRow = await cardPosition(page, fundName, usd.id);
  await expect(usdRow.locator('.reserve-position__label')).toHaveText(`${walletName} · USD`);
  await expect(positionValue(usdRow, 'Номинал')).toHaveText(moneyText(250, 'USD'));
  await expect(usdRow.locator('[data-label="Эквивалент"]'), 'the fund currency: no equivalent').toHaveCount(0);
  await expect(usdRow.locator('[data-label="Не хватает"]')).toHaveCount(0);

  const eurRow = await cardPosition(page, fundName, eur.id);
  await expect(eurRow.locator('.reserve-position__label')).toHaveText(`${walletName} · EUR`);
  await expect(positionValue(eurRow, 'Номинал')).toHaveText(moneyText(40, 'EUR'));
  await expect(positionValue(eurRow, 'Эквивалент')).toHaveText(moneyText(amountOf(eur.convertedAmount), 'USD'));
  await expect(eurRow.locator('[data-label="Нет курса"]')).toHaveCount(0);
});

test('a release by the migrated EUR position changes only that position', async ({ page }) => {
  const { fundId, fundName, walletName, usdAccountId, eurAccountId } = stand();
  const before = await getFund(page, fundId);
  const usd = positionOf(before, usdAccountId);
  const eur = positionOf(before, eurAccountId);
  expect(amountOf(eur.amount), 'the stand is fresh (the script runs once per database)').toBe(40);

  await page.goto('/funds');
  await page.getByRole('tab', { name: 'Фонды' }).click();
  await fundCard(page, fundName).getByRole('button', { name: `Действия с фондом: ${fundName}` }).click();
  await page.getByRole('dialog', { name: 'Действия с фондом' }).getByRole('button', { name: 'Снять резерв', exact: true }).click();
  const dialog = page.getByRole('dialog', { name: 'Снять резерв' });
  await expect(dialog).toBeVisible();
  await chooseOption(dialog, 'positionId', `${walletName} · EUR · EUR`);
  await dialog.locator('input[formcontrolname="amount"]').fill('15');
  const [request, response] = await Promise.all([
    page.waitForRequest((req) => req.method() === 'POST' && new URL(req.url()).pathname === `/api/v1/funds/${fundId}/release`),
    page.waitForResponse((res) => res.request().method() === 'POST' && new URL(res.url()).pathname === `/api/v1/funds/${fundId}/release`),
    dialog.getByRole('button', { name: 'Снять резерв', exact: true }).click(),
  ]);
  expect(response.status()).toBe(200);
  expect(request.postDataJSON()).toMatchObject({ allocationId: eur.id, amount: '15' });
  await expect(dialog).toBeHidden();

  const after = await getFund(page, fundId);
  expect(after.allocations).toHaveLength(2);
  const eurAfter = positionOf(after, eurAccountId);
  const usdAfter = positionOf(after, usdAccountId);
  expect([eurAfter.id, amountOf(eurAfter.amount), eurAfter.amount.currencyId]).toEqual([eur.id, 25, eur.amount.currencyId]);
  expect([usdAfter.id, amountOf(usdAfter.amount), usdAfter.amount.currencyId], 'the other position is untouched').toEqual([
    usd.id,
    250,
    usd.amount.currencyId,
  ]);

  await expect(positionValue(await cardPosition(page, fundName, eur.id), 'Номинал')).toHaveText(moneyText(25, 'EUR'));
  await expect(positionValue(await cardPosition(page, fundName, usd.id), 'Номинал')).toHaveText(moneyText(250, 'USD'));
});
