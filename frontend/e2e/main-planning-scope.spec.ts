import { test, expect, login, apiRequest, ensureCurrency, isoDateDaysAgo } from './fixtures';

/**
 * Release blocker #99 on the real API: «Финансовый план» opens in the scope of the main page (SpendableIncluded), so with an
 * archived wallet «в общей сумме» both pages show the same «Свободно на конец» for the same asOf, currency and scope; the
 * legacy API without `scope` stays IncludedInTotal (the archived wallet counts there). A deep link with the legacy scope
 * survives a reload. The archived wallet is removed at the end.
 */

interface DailyDto {
  asOf: string;
  monthEnd: string;
  currencyId: string;
  freeEnd: { amount: string };
}

interface PlanDto {
  scope: { kind: string };
  totals: { balances: { freeEnd: { amount: string } | null } };
}

const ARCHIVED_BALANCE = 700;

test.beforeEach(async ({ page }) => {
  await login(page);
});

test('#99: главная и «Финансовый план» — один scope и один freeEnd при архивном кошельке, legacy API без scope', async ({ page }) => {
  test.setTimeout(120_000);
  let daily0 = await apiRequest<DailyDto>(page, 'GET', '/reporting/daily-finance');
  if (daily0.status !== 200) {
    // A shard's fresh database may reach this scenario before any other made a primary wallet: make one here.
    await ensureCurrency(page, 'USD');
    const type = await apiRequest<{ id: string }>(page, 'POST', '/wallet-types', { name: `E2E #99 основной тип ${Date.now()}` });
    const primary = await apiRequest<{ id: string }>(page, 'POST', '/wallets', {
      name: `E2E #99 основной ${Date.now()}`,
      walletTypeId: type.body!.id,
      currencyCode: 'USD',
      initialBalanceAmount: 1000,
      accountingStartDate: isoDateDaysAgo(30),
    });
    expect(primary.status, JSON.stringify(primary.body)).toBe(201);
    const set = await apiRequest(page, 'POST', `/wallets/${primary.body!.id}/set-primary`);
    expect(set.status, JSON.stringify(set.body)).toBeLessThan(300);
    daily0 = await apiRequest<DailyDto>(page, 'GET', '/reporting/daily-finance');
  }
  expect(daily0.status, 'the e2e user needs a primary wallet').toBe(200);
  const { asOf, currencyId } = daily0.body!;
  const currencies = await apiRequest<{ data: { id: string; code: string }[] }>(page, 'GET', '/currencies?limit=100');
  const code = currencies.body!.data.find((currency) => currency.id === currencyId)!.code;
  const stamp = Date.now();
  // Other scenarios leave their own wallets in the shared DB (some outside SpendableIncluded): the legacy scope is compared
  // with its own value before the archived wallet appears, not with the main page.
  const legacyBefore = (await apiRequest<PlanDto>(page, 'GET', `/reporting/financial-plan?currencyId=${currencyId}`)).body!;

  const walletType = await apiRequest<{ id: string }>(page, 'POST', '/wallet-types', { name: `E2E #99 тип ${stamp}` });
  const created = await apiRequest<{ id: string }>(page, 'POST', '/wallets', {
    name: `E2E #99 архивный ${stamp}`,
    walletTypeId: walletType.body!.id,
    currencyCode: code,
    initialBalanceAmount: ARCHIVED_BALANCE,
    accountingStartDate: asOf,
  });
  expect(created.status, JSON.stringify(created.body)).toBe(201);
  const walletId = created.body!.id;

  try {
    expect((await apiRequest(page, 'POST', `/wallets/${walletId}/archive`)).status).toBeLessThan(300);

    // ---- API: SpendableIncluded = main page; the legacy default (no scope) still counts the archived wallet ----
    const daily = (await apiRequest<DailyDto>(page, 'GET', '/reporting/daily-finance')).body!;
    const spendable = (await apiRequest<PlanDto>(page, 'GET', `/reporting/financial-plan?currencyId=${currencyId}&scope=SpendableIncluded`)).body!;
    const legacy = (await apiRequest<PlanDto>(page, 'GET', `/reporting/financial-plan?currencyId=${currencyId}`)).body!;
    expect(legacy.scope.kind).toBe('IncludedInTotal');
    expect(Number(spendable.totals.balances.freeEnd!.amount)).toBe(Number(daily.freeEnd.amount));
    expect(Number(legacy.totals.balances.freeEnd!.amount) - Number(legacyBefore.totals.balances.freeEnd!.amount)).toBeCloseTo(ARCHIVED_BALANCE, 6);

    // ---- UI: «Финансовый план» asks for SpendableIncluded and gets the main page freeEnd ----
    const planResponse = page.waitForResponse((response) => response.url().includes('/reporting/financial-plan?'));
    await page.goto('/planning');
    const response = await planResponse;
    expect(new URL(response.url()).searchParams.get('scope')).toBe('SpendableIncluded');
    const shown = (await response.json()) as PlanDto;
    expect(Number(shown.totals.balances.freeEnd!.amount)).toBe(Number(daily.freeEnd.amount));
    await expect(page.locator('#main-content').getByRole('button', { name: 'Доступные счета', includeHidden: true }).first()).toHaveAttribute('aria-pressed', 'true');

    // The report of the page, not the card's own report in another currency (#138: ?currencyId=).
    const dailyResponse = page.waitForResponse((r) => r.url().includes('/reporting/daily-finance') && !r.url().includes('currencyId='));
    await page.goto('/');
    const mainPage = (await (await dailyResponse).json()) as DailyDto;
    expect(mainPage.freeEnd.amount).toBe(daily.freeEnd.amount);

    // ---- Deep link with the legacy scope: kept in the URL and in the request after a reload ----
    const legacyRequest = page.waitForRequest((request) => request.url().includes('/reporting/financial-plan?'));
    await page.goto('/planning?scope=IncludedInTotal');
    expect(new URL((await legacyRequest).url()).searchParams.get('scope')).toBe('IncludedInTotal');
    const reloaded = page.waitForRequest((request) => request.url().includes('/reporting/financial-plan?'));
    await page.reload();
    expect(new URL((await reloaded).url()).searchParams.get('scope')).toBe('IncludedInTotal');
    await expect(page.locator('#main-content').getByRole('button', { name: 'В общей сумме', includeHidden: true }).first()).toHaveAttribute('aria-pressed', 'true');
  } finally {
    // A wallet without operations is deleted even when archived (UC-04): other scenarios keep their totals.
    expect((await apiRequest(page, 'DELETE', `/wallets/${walletId}`)).status).toBe(204);
  }
});
