import { Locator, Page } from '@playwright/test';
import {
  test,
  expect,
  login,
  createWallet,
  chooseOption,
  apiRequest,
  ensureOperationType,
  chooseOperationType,
  isoDateDaysAgo,
  ensureCurrency,
} from './fixtures';

/**
 * Issue #161 — the control examples of ADR-0032 §5 through the UI (rate in USD for 1 EUR):
 * 1. 1000 USD and a whole-wallet reserve of 300 EUR: available 670 USD at 1.10 and 655 USD at 1.15; the nominal and the
 *    history are unchanged. «Весь кошелёк» is the default of the reserve form even with one account.
 * 2. 1000 USD and 500 EUR, a whole-wallet reserve of 700 EUR at 1.10: covered by 500 EUR and 220 USD; an addressed reserve of
 *    100 EUR on the EUR account moves the general coverage to 400 EUR and 330 USD, available 670 USD; released by position,
 *    the addressed one goes and the general coverage is back at 500 EUR + 220 USD.
 * 3. 340 USD and 300 EUR: a linked payment (a fund expense of 110 USD) releases 100 EUR; after the rate grows from 1.10 to 1.15
 *    the deletion of the payment restores exactly the released 100 EUR once — the nominal is 300 EUR again and the deficit
 *    is 5 USD.
 * 4. A fund in JPY: the rates source lists JPY and has no rate for it — the position shows the missing pair «Нет курса EUR → JPY»
 *    and no equivalent, never a zero, while its coverage in USD is shown and follows the rate.
 * 5. A fund in GBP: the source has the rate (USD 1.25 for 1 GBP) — the position's equivalent is 300 EUR at EUR → GBP (264 GBP at
 *    1.10, 276 GBP at 1.15), nothing is missing.
 * In 4 and 5 the wallet panel of «Кошельки» (#163) shows the position with exactly the figures of the fund card (one source: the
 * same allocation, the same `app-reserve-positions`) — «Нет курса» for the JPY fund, «Эквивалент» for the GBP fund.
 * The wallet figures of «Резервы по кошелькам и счетам» are reconciled with `GET /reporting/free-funds`. Each reserve position
 * of the fund card (every theme shows the same `app-reserve-positions` view) is checked against the server: nominal, covered
 * part, shortfall, missing pair — after a rate change too (GPT_FIX 0201 of #161).
 *
 * Rates: the backend must use the local rates stub `e2e/support/rates-stub.mjs` (`ExchangeRates__FrankfurterBaseUrl`), its
 * control address is `E2E_RATES_STUB_URL` (CI sets both; without it the file is skipped locally and fails in CI). A rate
 * change is made at the source and by hand at once (`setEurUsdRate`): the stub answers the new EUR → USD, a barrier refresh
 * proves that every refresh pass started before the change is over, then the same rate is entered by hand
 * (`PUT /exchange-rates/manual`, latest and of today — a linked payment releases at the rate of its date, ADR-0032 §4).
 * Every later refresh writes the same value, so no background refresh (ADR-0004 §3, §5; ADR-0031) can change the figures.
 */

test.describe.configure({ mode: 'serial' });

interface MoneyDto {
  amount: string;
  currencyId: string;
}

interface CoverageDto {
  accountId: string;
  amount: MoneyDto;
  positionAmount: MoneyDto;
}

interface AllocationDto {
  id: string;
  walletId: string;
  accountId: string | null;
  amount: MoneyDto;
  deficit: MoneyDto;
  coverage: CoverageDto[];
  missingRates: unknown[];
}

interface FundDto {
  id: string;
  reserved: MoneyDto;
  allocations: AllocationDto[];
  spendings: Array<{ operationId: string; amount: MoneyDto }>;
}

interface AccountReservationDto {
  accountId: string;
  currencyId: string;
  balance: MoneyDto;
  reserved: MoneyDto;
  free: MoneyDto;
  deficit: MoneyDto;
}

interface WalletReservationDto {
  walletId: string;
  currencyId: string;
  balance: MoneyDto;
  reserved: MoneyDto;
  free: MoneyDto;
  deficit: MoneyDto;
  generalDeficit: MoneyDto;
  accounts: AccountReservationDto[];
}

interface FreeFundsDto {
  wallets: Array<{ walletId: string; balance: MoneyDto; reserved: MoneyDto; free: MoneyDto; deficit: MoneyDto }>;
}

interface WalletDto {
  id: string;
  accounts: Array<{ id: string; currencyId: string }>;
}

const amountOf = (money: MoneyDto | null | undefined): number => Number(money?.amount ?? NaN);

/**
 * `670` → a regexp for the displayed amount: amounts are shown as exact decimal strings of the API (ADR-0005), so the scale
 * varies («670», «330.0», «655.00»); thousands may be grouped with a space.
 */
function moneyText(value: number, code: string): RegExp {
  const [whole, fraction = ''] = String(Math.abs(value)).split('.');
  const grouped = whole.replace(/\B(?=(\d{3})+(?!\d))/g, '\\s?');
  const decimals = fraction ? `[.,]${fraction}0*` : '(?:[.,]0+)?';
  const sign = value < 0 ? '[-−]\\s?' : '';
  return new RegExp(`(?<![\\d.,-])${sign}${grouped}${decimals}\\s*${code}`);
}

async function currencyIds(page: Page): Promise<Record<string, string>> {
  const { body } = await apiRequest<{ data: Array<{ id: string; code: string }> }>(page, 'GET', '/currencies?limit=100');
  return Object.fromEntries((body?.data ?? []).map((currency) => [currency.code, currency.id]));
}

const RATES_STUB_URL = process.env['E2E_RATES_STUB_URL']?.replace(/\/$/, '');

async function ratesStub<T>(method: 'GET' | 'PUT' | 'POST', path: string, body?: unknown): Promise<T> {
  const response = await fetch(`${RATES_STUB_URL}${path}`, {
    method,
    headers: body === undefined ? undefined : { 'content-type': 'application/json' },
    body: body === undefined ? undefined : JSON.stringify(body),
  });
  expect(response.ok, `rates stub ${method} ${path}: ${response.status}`).toBe(true);
  return (await response.json()) as T;
}

async function eurUsdRate(page: Page, ids: Record<string, string>): Promise<number | null> {
  const { status, body } = await apiRequest<{ rate: string }>(page, 'GET', `/exchange-rates/rate?from=${ids['EUR']}&to=${ids['USD']}`);
  return status === 200 ? Number(body?.rate) : null;
}

/**
 * A barrier for the background refreshes (ADR-0004 §3, §5): the background service runs its passes one after another, and
 * every pass starts with `GET /v2/currencies`. A wallet created here signals a new pass; once the stub has served
 * `currencies` in `generation`, every pass that started before the stub changed is finished (its writes included) and every
 * later one reads the changed rates. The wallet is deleted at once (no history). Nothing else calls the refresh meanwhile.
 */
async function awaitRefreshAfter(page: Page, generation: number): Promise<void> {
  const types = await apiRequest<{ data: Array<{ id: string }> }>(page, 'GET', '/wallet-types?limit=100');
  const walletTypeId = types.body?.data[0]?.id;
  expect(walletTypeId, 'a wallet type exists (the scenario created a wallet)').toBeTruthy();
  const barrier = await apiRequest<{ id: string }>(page, 'POST', '/wallets', {
    name: `E2E барьер курсов ${Date.now()}`,
    walletTypeId,
    currencyCode: 'USD',
    initialBalanceAmount: '0',
    accountingStartDate: isoDateDaysAgo(0),
  });
  expect(barrier.status, `POST /wallets (barrier): ${JSON.stringify(barrier.body)}`).toBe(201);
  try {
    await expect
      .poll(
        async () => (await ratesStub<{ currenciesRequests: Record<string, number> }>('GET', '/__stub/state')).currenciesRequests[generation] ?? 0,
        { message: 'a background refresh pass started after the rates stub changed', timeout: 60_000, intervals: [100, 250, 500] },
      )
      .toBeGreaterThan(0);
  } finally {
    expect((await apiRequest(page, 'DELETE', `/wallets/${barrier.body!.id}`)).status).toBe(204);
  }
}

/**
 * The EUR → USD rate (USD for 1 EUR), the same at the source and by hand: the stub answers `rate` from now on, the barrier
 * waits out the refreshes that read the previous one, then the rate is entered by hand (ADR-0031), latest and of today.
 */
async function setEurUsdRate(page: Page, rate: string): Promise<void> {
  const ids = await currencyIds(page);
  expect(ids['EUR'] && ids['USD'], 'USD and EUR must be active').toBeTruthy();
  const { generation } = await ratesStub<{ generation: number }>('PUT', '/__stub/rates', { usdPer: { EUR: rate } });
  await awaitRefreshAfter(page, generation);
  for (const date of [isoDateDaysAgo(0), null]) {
    const answer = await apiRequest(page, 'PUT', '/exchange-rates/manual', { fromCurrencyId: ids['EUR'], toCurrencyId: ids['USD'], rate, date });
    expect(answer.status, `PUT /exchange-rates/manual ${rate} (${date ?? 'latest'}): ${JSON.stringify(answer.body)}`).toBe(200);
  }
  expect(await eurUsdRate(page, ids)).toBeCloseTo(Number(rate), 12);
}

async function createEurFund(page: Page, name: string, code = 'EUR'): Promise<string> {
  await page.goto('/funds');
  await page.getByRole('button', { name: 'Создать фонд' }).click();
  const form = page.getByRole('dialog', { name: 'Новый фонд' });
  await form.getByRole('radiogroup', { name: 'Тип фонда' }).getByRole('radio', { name: 'Накопление' }).check();
  await form.locator('input[formcontrolname="name"]').fill(name);
  await form.locator('app-select[formcontrolname="currencyId"]').getByRole('combobox').click();
  await page.getByRole('option', { name: new RegExp(`^${code} — `) }).click();
  await form.locator('input[formcontrolname="targetAmount"]').fill('2000');
  const [created] = await Promise.all([
    page.waitForResponse((res) => res.request().method() === 'POST' && new URL(res.url()).pathname === '/api/v1/funds'),
    form.getByRole('button', { name: 'Создать', exact: true }).click(),
  ]);
  expect(created.ok(), `POST /funds answered ${created.status()}`).toBe(true);
  await expect(form).toBeHidden();
  return ((await created.json()) as FundDto).id;
}

function fundCard(page: Page, fundName: string): Locator {
  return page.locator('.fund-card', { hasText: fundName });
}

/** A reserve position of the fund card (`app-reserve-positions`), by its id; reloaded, so current rates are shown. */
async function cardPosition(page: Page, fundName: string, allocationId: string): Promise<Locator> {
  await page.goto('/funds');
  const position = fundCard(page, fundName).locator(`li[data-allocation-id="${allocationId}"]`);
  await expect(position).toHaveCount(1);
  return position;
}

/** The amount of one figure of a position («Номинал», «Эквивалент», «Покрыто», «Не хватает», «Нет курса»). */
function positionValue(position: Locator, label: string): Locator {
  return position.locator(`[data-label="${label}"] dd`);
}

/**
 * Reserves through «Зарезервировать в фонде». Without `account` the «Счёт» field is left at its default, which must be
 * «Весь кошелёк»; `currency` is picked only when given. Returns the body of `POST /funds/{id}/reserve`.
 */
async function reserveViaUi(
  page: Page,
  fundName: string,
  options: { walletName: string; account?: string; currency?: string; amount: string },
): Promise<Record<string, unknown>> {
  await page.getByRole('tab', { name: 'Фонды' }).click();
  await fundCard(page, fundName).getByRole('button', { name: `Зарезервировать в фонде: ${fundName}` }).click();
  const dialog = page.getByRole('dialog', { name: 'Зарезервировать в фонде' });
  await expect(dialog).toBeVisible();
  await chooseOption(dialog, 'walletId', options.walletName);
  const account = dialog.locator('app-select[formcontrolname="accountId"]').getByRole('combobox');
  await expect(account, '«Весь кошелёк» is the default (ADR-0032 §2)').toHaveText('Весь кошелёк');
  if (options.account) {
    await chooseOption(dialog, 'accountId', options.account);
  }
  if (options.currency) {
    await chooseOption(dialog, 'currencyId', options.currency);
  }
  await dialog.locator('input[formcontrolname="amount"]').fill(options.amount);
  const [request] = await Promise.all([
    page.waitForRequest((req) => req.method() === 'POST' && /\/api\/v1\/funds\/[^/]+\/reserve$/.test(new URL(req.url()).pathname)),
    dialog.getByRole('button', { name: 'Зарезервировать', exact: true }).click(),
  ]);
  await expect(dialog).toBeHidden();
  await expect(page.getByText('Деньги зарезервированы')).toBeVisible();
  return request.postDataJSON() as Record<string, unknown>;
}

/** Releases a position chosen by its label through «···» → «Снять резерв». Returns the request body. */
async function releaseViaUi(page: Page, fundName: string, positionLabel: string, amount: string): Promise<Record<string, unknown>> {
  await page.getByRole('tab', { name: 'Фонды' }).click();
  await fundCard(page, fundName).getByRole('button', { name: `Действия с фондом: ${fundName}` }).click();
  const actions = page.getByRole('dialog', { name: 'Действия с фондом' });
  await actions.getByRole('button', { name: 'Снять резерв', exact: true }).click();
  const dialog = page.getByRole('dialog', { name: 'Снять резерв' });
  await expect(dialog).toBeVisible();
  await chooseOption(dialog, 'positionId', positionLabel);
  await dialog.locator('input[formcontrolname="amount"]').fill(amount);
  const [request] = await Promise.all([
    page.waitForRequest((req) => req.method() === 'POST' && /\/api\/v1\/funds\/[^/]+\/release$/.test(new URL(req.url()).pathname)),
    dialog.getByRole('button', { name: 'Снять резерв', exact: true }).click(),
  ]);
  await expect(dialog).toBeHidden();
  return request.postDataJSON() as Record<string, unknown>;
}

async function getFund(page: Page, fundId: string): Promise<FundDto> {
  const { status, body } = await apiRequest<FundDto>(page, 'GET', `/funds/${fundId}`);
  expect(status).toBe(200);
  return body!;
}

async function walletReservation(page: Page, walletId: string): Promise<WalletReservationDto> {
  const { body } = await apiRequest<WalletReservationDto[]>(page, 'GET', '/funds/wallet-reservations');
  const item = body?.find((candidate) => candidate.walletId === walletId);
  expect(item, 'the wallet is in /funds/wallet-reservations').toBeTruthy();
  return item!;
}

/** The free funds report agrees with the reservations of the wallet (balance, reserved, free, deficit). */
async function expectReportMatches(page: Page, walletId: string, free: number): Promise<void> {
  const { body } = await apiRequest<FreeFundsDto>(page, 'GET', '/reporting/free-funds');
  const report = body?.wallets.find((wallet) => wallet.walletId === walletId);
  expect(report, 'the wallet is in /reporting/free-funds').toBeTruthy();
  const reservation = await walletReservation(page, walletId);
  expect(amountOf(report!.free)).toBeCloseTo(free, 2);
  expect(amountOf(report!.free)).toBeCloseTo(amountOf(reservation.free), 2);
  expect(amountOf(report!.reserved)).toBeCloseTo(amountOf(reservation.reserved), 2);
  expect(amountOf(report!.deficit)).toBeCloseTo(amountOf(reservation.deficit), 2);
}

/** The wallet row of «Резервы по кошелькам и счетам» (reloaded, so current rates and balances are shown). */
async function openWalletReservations(page: Page, walletName: string): Promise<Locator> {
  await page.goto('/funds');
  await page.getByRole('tab', { name: 'Резервы по кошелькам и счетам' }).click();
  const row = page.getByRole('region', { name: 'Резервы по кошелькам и счетам' }).locator('tbody tr', { hasText: walletName });
  await expect(row).toHaveCount(1);
  return row;
}

/** The first account row after the wallet row with the given currency (the wallet's own account rows follow it). */
function accountRow(walletRow: Locator, code: string): Locator {
  return walletRow.locator(`xpath=following-sibling::tr[contains(@class,"account-row")][contains(normalize-space(.), "счёт ${code}")][1]`);
}

function cell(row: Locator, label: string): Locator {
  return row.locator(`td[data-label="${label}"]`);
}

async function auditCount(page: Page, fundId: string): Promise<number> {
  const { status, body } = await apiRequest<{ data?: unknown[]; total?: number } | unknown[]>(
    page,
    'GET',
    `/audit-entries?entityType=Fund&entityId=${fundId}&limit=100`,
  );
  expect(status).toBe(200);
  return Array.isArray(body) ? body.length : (body?.data?.length ?? NaN);
}

test.skip(
  !RATES_STUB_URL && !process.env['CI'],
  'needs the rates stub: E2E_RATES_STUB_URL and the backend on ExchangeRates__FrankfurterBaseUrl (e2e/README.md)',
);

test.beforeAll(() => {
  expect(RATES_STUB_URL, 'CI runs this file against the rates stub: set E2E_RATES_STUB_URL').toBeTruthy();
});

test.afterAll(async () => {
  // Other spec files of the same run see the stub's fixed data again.
  if (RATES_STUB_URL) {
    await ratesStub('POST', '/__stub/reset');
  }
});

test.beforeEach(async ({ page }) => {
  await login(page);
  // A fresh database has no active currency yet: the examples need USD and EUR (ADR-0004 §7).
  await ensureCurrency(page, 'USD');
  await ensureCurrency(page, 'EUR');
});

test('§5 пример 1: резерв 300 EUR на весь кошелёк 1000 USD — доступно 670 при 1,10 и 655 при 1,15, номинал не меняется', async ({ page }) => {
  const stamp = Date.now();
  const walletName = `E2E ADR32 пример1 ${stamp}`;
  const fundName = `E2E ADR32 фонд1 ${stamp}`;

  const walletId = await createWallet(page, { name: walletName, initialBalance: '1000', currencyCode: 'USD' });
  await setEurUsdRate(page, '1.10');
  const ids = await currencyIds(page);
  const fundId = await createEurFund(page, fundName);

  try {
    // «Весь кошелёк» by default with the only (USD) account, the reserve in EUR without an EUR account.
    const body = await reserveViaUi(page, fundName, { walletName, currency: 'EUR', amount: '300' });
    expect(body['walletId']).toBe(walletId);
    expect(body['accountId'] ?? null).toBeNull();
    expect(body['currencyId']).toBe(ids['EUR']);

    let fund = await getFund(page, fundId);
    expect(fund.allocations).toHaveLength(1);
    const [position] = fund.allocations;
    expect(position.accountId).toBeNull();
    expect(position.amount.currencyId).toBe(ids['EUR']);
    expect(amountOf(position.amount)).toBe(300);
    expect(position.coverage).toHaveLength(1);
    expect(amountOf(position.coverage[0].amount)).toBe(330);
    expect(amountOf(position.coverage[0].positionAmount)).toBe(300);
    expect(amountOf(position.deficit)).toBe(0);

    // The fund card: nominal 300 EUR, covered by 330 USD (= 300 EUR), no shortfall, no equivalent (the fund is in EUR).
    let card = await cardPosition(page, fundName, position.id);
    await expect(card).toContainText(`${walletName} · весь кошелёк`);
    await expect(positionValue(card, 'Номинал')).toHaveText(moneyText(300, 'EUR'));
    await expect(positionValue(card, 'Покрыто')).toHaveText(new RegExp(`${moneyText(330, 'USD').source}\\s*\\(${moneyText(300, 'EUR').source}\\)`));
    await expect(positionValue(card, 'Не хватает')).toHaveCount(0);
    await expect(positionValue(card, 'Эквивалент')).toHaveCount(0);
    await expect(positionValue(card, 'Нет курса')).toHaveCount(0);

    let row = await openWalletReservations(page, walletName);
    await expect(cell(row, 'Зарезервировано')).toHaveText(moneyText(330, 'USD'));
    await expect(cell(row, 'Свободно')).toHaveText(moneyText(670, 'USD'));
    await expect(cell(row, 'Дефицит обеспечения')).toHaveText('нет');
    await expectReportMatches(page, walletId, 670);
    const auditBefore = await auditCount(page, fundId);

    // The rate grows: the current valuation follows, the reserve is not rewritten.
    await setEurUsdRate(page, '1.15');
    row = await openWalletReservations(page, walletName);
    await expect(cell(row, 'Зарезервировано')).toHaveText(moneyText(345, 'USD'));
    await expect(cell(row, 'Свободно')).toHaveText(moneyText(655, 'USD'));
    await expectReportMatches(page, walletId, 655);

    fund = await getFund(page, fundId);
    expect(fund.allocations.map((allocation) => [allocation.id, amountOf(allocation.amount)])).toEqual([[position.id, 300]]);
    expect(await auditCount(page, fundId), 'a rate change writes nothing to the fund history').toBe(auditBefore);

    // The card after the rate change: the same nominal, the coverage follows the rate (345 USD), nothing recomputed on the client.
    card = await cardPosition(page, fundName, position.id);
    await expect(positionValue(card, 'Номинал')).toHaveText(moneyText(300, 'EUR'));
    await expect(positionValue(card, 'Покрыто')).toHaveText(new RegExp(`${moneyText(345, 'USD').source}\\s*\\(${moneyText(300, 'EUR').source}\\)`));
    await expect(positionValue(card, 'Не хватает')).toHaveCount(0);

    // The fund detail shows the same position view.
    await fundCard(page, fundName).getByRole('button', { name: fundName, exact: true }).click();
    const detail = page.getByRole('dialog', { name: fundName });
    const detailPosition = detail.getByRole('region', { name: 'Резервы фонда по кошелькам' }).locator('li[data-allocation-id]');
    await expect(detailPosition).toHaveCount(1);
    await expect(detailPosition).toHaveAttribute('data-allocation-id', position.id);
    await expect(detailPosition).toContainText(`${walletName} · весь кошелёк`);
    await expect(positionValue(detailPosition, 'Номинал')).toHaveText(moneyText(300, 'EUR'));
    await expect(positionValue(detailPosition, 'Покрыто')).toHaveText(new RegExp(moneyText(345, 'USD').source));
    await expect(positionValue(detailPosition, 'Не хватает')).toHaveCount(0);
  } finally {
    await apiRequest(page, 'POST', `/funds/${fundId}/close`, {}).catch(() => undefined);
  }
});

test('§5 пример 2: смешанное покрытие 500 EUR + 220 USD, адресный резерв 100 EUR → 400 EUR + 330 USD, снятие по позиции', async ({ page }) => {
  const stamp = Date.now();
  const walletName = `E2E ADR32 пример2 ${stamp}`;
  const fundName = `E2E ADR32 фонд2 ${stamp}`;

  const walletId = await createWallet(page, { name: walletName, initialBalance: '1000', currencyCode: 'USD' });
  const added = await apiRequest(page, 'POST', `/wallets/${walletId}/accounts`, { currencyCode: 'EUR', initialBalanceAmount: '500' });
  expect(added.status, `POST /wallets/{id}/accounts: ${JSON.stringify(added.body)}`).toBe(201);
  await setEurUsdRate(page, '1.10');
  const ids = await currencyIds(page);
  const wallet = (await apiRequest<WalletDto>(page, 'GET', `/wallets/${walletId}`)).body!;
  const usdAccount = wallet.accounts.find((account) => account.currencyId === ids['USD'])!.id;
  const eurAccount = wallet.accounts.find((account) => account.currencyId === ids['EUR'])!.id;
  const fundId = await createEurFund(page, fundName);

  const coverageOf = (allocation: AllocationDto) =>
    Object.fromEntries(allocation.coverage.map((part) => [part.accountId, [amountOf(part.amount), amountOf(part.positionAmount)]]));

  try {
    // Two accounts: «Весь кошелёк» is still the default.
    const general = await reserveViaUi(page, fundName, { walletName, currency: 'EUR', amount: '700' });
    expect(general['accountId'] ?? null).toBeNull();

    let fund = await getFund(page, fundId);
    const generalPosition = fund.allocations.find((allocation) => allocation.accountId === null)!;
    expect(amountOf(generalPosition.amount)).toBe(700);
    expect(coverageOf(generalPosition)).toEqual({ [eurAccount]: [500, 500], [usdAccount]: [220, 200] });
    let row = await openWalletReservations(page, walletName);
    await expect(cell(row, 'Свободно')).toHaveText(moneyText(780, 'USD'));
    await expectReportMatches(page, walletId, 780);

    // An addressed reserve on the EUR account: its currency follows the account.
    const addressed = await reserveViaUi(page, fundName, { walletName, account: 'EUR', amount: '100' });
    expect(addressed['accountId']).toBe(eurAccount);
    expect(addressed['currencyId']).toBe(ids['EUR']);

    fund = await getFund(page, fundId);
    expect(fund.allocations).toHaveLength(2);
    const addressedPosition = fund.allocations.find((allocation) => allocation.accountId === eurAccount)!;
    expect(amountOf(addressedPosition.amount)).toBe(100);
    expect(coverageOf(fund.allocations.find((allocation) => allocation.accountId === null)!)).toEqual({
      [eurAccount]: [400, 400],
      [usdAccount]: [330, 300],
    });

    row = await openWalletReservations(page, walletName);
    await expect(cell(row, 'Свободно')).toHaveText(moneyText(670, 'USD'));
    await expect(cell(accountRow(row, 'EUR'), 'Зарезервировано')).toHaveText(moneyText(500, 'EUR'));
    await expect(cell(accountRow(row, 'EUR'), 'Свободно')).toHaveText(moneyText(0, 'EUR'));
    await expect(cell(accountRow(row, 'USD'), 'Зарезервировано')).toHaveText(moneyText(330, 'USD'));
    await expect(cell(accountRow(row, 'USD'), 'Свободно')).toHaveText(moneyText(670, 'USD'));
    await expectReportMatches(page, walletId, 670);

    // Release by position: the addressed one, in its currency.
    const released = await releaseViaUi(page, fundName, `${walletName} · EUR · EUR`, '100');
    expect(released['allocationId']).toBe(addressedPosition.id);

    fund = await getFund(page, fundId);
    expect(fund.allocations.find((allocation) => allocation.id === addressedPosition.id)).toBeUndefined();
    const after = fund.allocations.find((allocation) => allocation.id === generalPosition.id)!;
    expect(amountOf(after.amount)).toBe(700);
    expect(coverageOf(after)).toEqual({ [eurAccount]: [500, 500], [usdAccount]: [220, 200] });
    row = await openWalletReservations(page, walletName);
    await expect(cell(row, 'Свободно')).toHaveText(moneyText(780, 'USD'));
    await expectReportMatches(page, walletId, 780);
  } finally {
    await apiRequest(page, 'POST', `/funds/${fundId}/close`, {}).catch(() => undefined);
  }
});

test('§5 пример 3: платёж освобождает резерв, удаление после роста курса возвращает номинал один раз — дефицит 5 USD', async ({ page }) => {
  const stamp = Date.now();
  const walletName = `E2E ADR32 пример3 ${stamp}`;
  const fundName = `E2E ADR32 фонд3 ${stamp}`;
  const typeName = 'E2E трата фонда';

  const walletId = await createWallet(page, { name: walletName, initialBalance: '340', currencyCode: 'USD' });
  await ensureOperationType(page, typeName, 'Расход');
  await setEurUsdRate(page, '1.10');
  const fundId = await createEurFund(page, fundName);

  try {
    await reserveViaUi(page, fundName, { walletName, currency: 'EUR', amount: '300' });
    let row = await openWalletReservations(page, walletName);
    await expect(cell(row, 'Свободно')).toHaveText(moneyText(10, 'USD'));
    await expect(cell(row, 'Дефицит обеспечения')).toHaveText('нет');

    // The linked payment: a fund expense of 110 USD releases 100 EUR at the rate of its date.
    await page.getByRole('tab', { name: 'Фонды' }).click();
    const card = fundCard(page, fundName);
    await card.getByRole('button', { name: `Расход в счёт фонда: ${fundName}` }).click();
    const spending = page.getByRole('dialog', { name: 'Расход в счёт фонда' });
    await expect(spending).toBeVisible();
    // The wallet holding the fund's reserve is preselected.
    await expect(spending.locator('app-select[formcontrolname="walletId"]').getByRole('combobox')).toContainText(walletName);
    await chooseOperationType(spending, typeName);
    await chooseOption(spending, 'currencyId', 'USD');
    await spending.locator('input[formcontrolname="amount"]').fill('110');
    const [recorded] = await Promise.all([
      page.waitForResponse((res) => res.request().method() === 'POST' && new URL(res.url()).pathname === `/api/v1/funds/${fundId}/spendings`),
      spending.getByRole('button', { name: 'Учесть расход', exact: true }).click(),
    ]);
    expect(recorded.ok(), `POST /funds/${fundId}/spendings answered ${recorded.status()}: ${await recorded.text()}`).toBe(true);
    await expect(spending).toBeHidden();

    let fund = await getFund(page, fundId);
    expect(fund.spendings).toHaveLength(1);
    const operationId = fund.spendings[0].operationId;
    expect(amountOf(fund.allocations[0].amount), 'released 110 USD / 1.10 = 100 EUR').toBe(200);
    row = await openWalletReservations(page, walletName);
    await expect(cell(row, 'Факт')).toHaveText(moneyText(230, 'USD'));
    await expect(cell(row, 'Свободно')).toHaveText(moneyText(10, 'USD'));
    await expectReportMatches(page, walletId, 10);

    // The rate grows: 200 EUR = 230 USD, nothing free, no deficit yet.
    await setEurUsdRate(page, '1.15');
    row = await openWalletReservations(page, walletName);
    await expect(cell(row, 'Свободно')).toHaveText(moneyText(0, 'USD'));
    await expect(cell(row, 'Дефицит обеспечения')).toHaveText('нет');

    // Deleting the payment restores exactly the released 100 EUR: 300 EUR = 345 USD against 340 USD → deficit 5 USD.
    expect((await apiRequest(page, 'DELETE', `/operations/${operationId}`)).status).toBe(204);
    fund = await getFund(page, fundId);
    expect(fund.allocations).toHaveLength(1);
    expect(amountOf(fund.allocations[0].amount)).toBe(300);
    const reservation = await walletReservation(page, walletId);
    expect(amountOf(reservation.balance)).toBe(340);
    expect(amountOf(reservation.free)).toBe(-5);
    expect(amountOf(reservation.deficit)).toBe(5);
    expect(amountOf(reservation.generalDeficit)).toBe(5);
    // The card: nominal 300 EUR, covered by all 340 USD, the shortfall in EUR as the server computed it.
    const shortfall = fund.allocations[0];
    expect(amountOf(shortfall.deficit)).toBeGreaterThan(0);
    const shortfallCard = await cardPosition(page, fundName, shortfall.id);
    await expect(positionValue(shortfallCard, 'Номинал')).toHaveText(moneyText(300, 'EUR'));
    await expect(positionValue(shortfallCard, 'Покрыто')).toHaveText(new RegExp(`^${moneyText(340, 'USD').source}`));
    await expect(positionValue(shortfallCard, 'Не хватает')).toHaveText(moneyText(amountOf(shortfall.deficit), 'EUR'));

    row = await openWalletReservations(page, walletName);
    await expect(cell(row, 'Факт')).toHaveText(moneyText(340, 'USD'));
    await expect(cell(row, 'Свободно')).toHaveText(moneyText(-5, 'USD'));
    await expect(cell(row, 'Дефицит обеспечения')).toHaveText(moneyText(5, 'USD'));
    await expectReportMatches(page, walletId, -5);

    // Once: a second deletion changes nothing.
    expect((await apiRequest(page, 'DELETE', `/operations/${operationId}`)).status).not.toBe(204);
    fund = await getFund(page, fundId);
    expect(amountOf(fund.allocations[0].amount)).toBe(300);
    expect(amountOf(fund.reserved)).toBe(300);
  } finally {
    await apiRequest(page, 'POST', `/funds/${fundId}/close`, {}).catch(() => undefined);
  }
});

test('позиция фонда в JPY без курса у источника: конкретная пара вместо нулевого эквивалента, покрытие в USD показано', async ({ page }) => {
  const stamp = Date.now();
  const walletName = `E2E ADR32 без курса ${stamp}`;
  const fundName = `E2E ADR32 фонд JPY ${stamp}`;

  await ensureCurrency(page, 'JPY');
  const walletId = await createWallet(page, { name: walletName, initialBalance: '1000', currencyCode: 'USD' });
  await setEurUsdRate(page, '1.10');
  const ids = await currencyIds(page);
  const fundId = await createEurFund(page, fundName, 'JPY');

  try {
    // The stub lists JPY and has no rate for it: EUR → JPY is unknown, EUR → USD is 1.10.
    const eurJpy = await apiRequest(page, 'GET', `/exchange-rates/rate?from=${ids['EUR']}&to=${ids['JPY']}`);
    expect(eurJpy.status, 'the rates stub has no JPY rate').toBe(404);

    await reserveViaUi(page, fundName, { walletName, currency: 'EUR', amount: '300' });
    const fund = await getFund(page, fundId);
    expect(fund.allocations).toHaveLength(1);
    const [position] = fund.allocations as Array<AllocationDto & { convertedAmount: MoneyDto | null }>;
    expect(position.convertedAmount).toBeNull();
    expect(amountOf(fund.reserved), 'the position is left out of the fund total, not valued at zero').toBe(0);
    expect((fund as FundDto & { missingRateCurrencyIds: string[] }).missingRateCurrencyIds).toEqual([ids['EUR']]);

    const card = await cardPosition(page, fundName, position.id);
    await expect(positionValue(card, 'Номинал')).toHaveText(moneyText(300, 'EUR'));
    await expect(positionValue(card, 'Покрыто')).toHaveText(new RegExp(`^${moneyText(330, 'USD').source}`));
    await expect(card.locator('[data-label="Нет курса"] dt')).toHaveText('Нет курса EUR → JPY');
    await expect(positionValue(card, 'Нет курса')).toHaveText(moneyText(300, 'EUR'));
    await expect(positionValue(card, 'Эквивалент')).toHaveCount(0);
    await expect(card).not.toContainText(/(?<![\d.,])0(?:[.,]0+)?\s*JPY/);

    // The rate changes: the coverage follows the rate, the pair is still named.
    await setEurUsdRate(page, '1.15');
    const after = await cardPosition(page, fundName, position.id);
    await expect(after.locator('[data-label="Нет курса"] dt')).toHaveText('Нет курса EUR → JPY');
    await expect(positionValue(after, 'Эквивалент')).toHaveCount(0);
    await expect(positionValue(after, 'Покрыто')).toHaveText(new RegExp(`^${moneyText(345, 'USD').source}`));
    const reservation = await walletReservation(page, walletId);
    expect(amountOf(reservation.reserved)).toBeCloseTo(345, 2);

    // #163: the wallet panel shows the same position from the same data — nominal, coverage and the missing pair.
    await expectWalletPanelShowsFundPosition(page, fundName, walletId, position.id, ['Номинал', 'Покрыто', 'Нет курса']);
  } finally {
    await apiRequest(page, 'POST', `/funds/${fundId}/close`, {}).catch(() => undefined);
  }
});

test('позиция фонда в GBP с курсом у источника: эквивалент 300 EUR по курсу EUR → GBP, пары без курса нет', async ({ page }) => {
  const stamp = Date.now();
  const walletName = `E2E ADR32 с курсом ${stamp}`;
  const fundName = `E2E ADR32 фонд GBP ${stamp}`;

  await ensureCurrency(page, 'GBP');
  const walletId = await createWallet(page, { name: walletName, initialBalance: '1000', currencyCode: 'USD' });
  await setEurUsdRate(page, '1.10');
  const ids = await currencyIds(page);
  const fundId = await createEurFund(page, fundName, 'GBP');

  try {
    await reserveViaUi(page, fundName, { walletName, currency: 'EUR', amount: '300' });
    const fundDetail = async () => (await getFund(page, fundId)) as FundDto & { missingRateCurrencyIds: string[] };
    let fund = await fundDetail();
    expect(fund.allocations).toHaveLength(1);
    let [position] = fund.allocations as Array<AllocationDto & { convertedAmount: MoneyDto | null }>;
    // The stub: USD 1.25 for 1 GBP, so EUR → GBP = 1.10 / 1.25 = 0.88 and 300 EUR = 264 GBP.
    expect(position.convertedAmount?.currencyId).toBe(ids['GBP']);
    expect(amountOf(position.convertedAmount)).toBeCloseTo(264, 2);
    expect(amountOf(fund.reserved)).toBeCloseTo(264, 2);
    expect(fund.missingRateCurrencyIds).toEqual([]);

    let card = await cardPosition(page, fundName, position.id);
    await expect(positionValue(card, 'Номинал')).toHaveText(moneyText(300, 'EUR'));
    await expect(positionValue(card, 'Эквивалент')).toContainText('GBP');
    await expect(positionValue(card, 'Эквивалент')).toContainText(/264/);
    await expect(positionValue(card, 'Покрыто')).toHaveText(new RegExp(`^${moneyText(330, 'USD').source}`));
    await expect(positionValue(card, 'Нет курса')).toHaveCount(0);

    // EUR → USD 1.15: EUR → GBP = 0.92, the equivalent is 276 GBP, the coverage 345 USD.
    await setEurUsdRate(page, '1.15');
    fund = await fundDetail();
    [position] = fund.allocations as Array<AllocationDto & { convertedAmount: MoneyDto | null }>;
    expect(amountOf(position.convertedAmount)).toBeCloseTo(276, 2);
    expect(amountOf(position.amount)).toBe(300);
    card = await cardPosition(page, fundName, position.id);
    await expect(positionValue(card, 'Эквивалент')).toContainText(/276/);
    await expect(positionValue(card, 'Покрыто')).toHaveText(new RegExp(`^${moneyText(345, 'USD').source}`));
    const reservation = await walletReservation(page, walletId);
    expect(amountOf(reservation.reserved)).toBeCloseTo(345, 2);

    // #163: the wallet panel shows the same position with its equivalent in GBP, exactly as the fund card does.
    await expectWalletPanelShowsFundPosition(page, fundName, walletId, position.id, ['Номинал', 'Эквивалент', 'Покрыто']);
  } finally {
    await apiRequest(page, 'POST', `/funds/${fundId}/close`, {}).catch(() => undefined);
  }
});

/**
 * The fund card and the wallet panel (#163) list one position with the same figures (`app-reserve-positions` over the same
 * `FundAllocation`): every «term amount» pair of the card equals the panel's, and the named figures are there.
 */
async function expectWalletPanelShowsFundPosition(
  page: Page,
  fundName: string,
  walletId: string,
  allocationId: string,
  required: string[],
): Promise<void> {
  const figures = (position: Locator) =>
    position.locator('[data-label]').evaluateAll((nodes) =>
      nodes.map((node) => `${node.querySelector('dt')?.textContent?.trim()} | ${node.querySelector('dd')?.textContent?.trim()}`),
    );
  const onCard = await figures(await cardPosition(page, fundName, allocationId));
  for (const label of required) {
    expect(onCard.some((figure) => figure.startsWith(label)), `the fund card shows «${label}»: ${onCard.join('; ')}`).toBe(true);
  }
  await page.goto(`/wallets?wallet=${walletId}`);
  const inPanel = page.locator(`#main-content app-reserve-positions li[data-allocation-id="${allocationId}"]`).filter({ visible: true });
  await expect(inPanel).toHaveCount(1);
  await expect(inPanel.locator('.reserve-position__label')).toContainText(fundName);
  expect(await figures(inPanel), 'the wallet panel shows the position as the fund card does').toEqual(onCard);
}
