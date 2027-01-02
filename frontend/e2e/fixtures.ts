import { test as base, expect, Locator, Page } from '@playwright/test';

/** Dev-only password from backend/README.md / appsettings.Development.json — never used in production. */
export const DEV_PASSWORD = 'ChangeMe123!';

/** Mirrors src/environments/environment.development.ts — the dev server's own API base URL. */
const API_BASE_URL = process.env['E2E_API_BASE_URL'] ?? 'http://localhost:5086/api/v1';

const CREATED_WALLETS_PROP = '__e2eCreatedWalletIds';
const TRACKED_CURRENCIES_PROP = '__e2eTrackedCurrencyCodes';

function trackedWalletIds(page: Page): string[] {
  const store = page as unknown as { [CREATED_WALLETS_PROP]?: string[] };
  return (store[CREATED_WALLETS_PROP] ??= []);
}

function trackedCurrencyCodes(page: Page): string[] {
  const store = page as unknown as { [TRACKED_CURRENCIES_PROP]?: string[] };
  return (store[TRACKED_CURRENCIES_PROP] ??= []);
}

/** Result of {@link apiRequest}: HTTP status and the parsed JSON body (`null` when there is none). */
export interface ApiResult<T = unknown> {
  status: number;
  body: T | null;
}

/**
 * Calls the real API from inside the page with the logged-in user's token — the same way the
 * teardown does. Requires a logged-in page (token in localStorage).
 */
export async function apiRequest<T = unknown>(
  page: Page,
  method: 'GET' | 'POST' | 'PUT' | 'PATCH' | 'DELETE',
  path: string,
  body?: unknown,
): Promise<ApiResult<T>> {
  const token = await page.evaluate(() => localStorage.getItem('lupexwallet.auth.token'));
  expect(token, 'apiRequest needs a logged-in page').toBeTruthy();
  return page.evaluate(
    async ({ apiBaseUrl, token, method, path, body }) => {
      const response = await fetch(`${apiBaseUrl}${path}`, {
        method,
        headers: { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' },
        body: body === undefined ? undefined : JSON.stringify(body),
      });
      const parsed = await response.json().catch(() => null);
      return { status: response.status, body: parsed };
    },
    { apiBaseUrl: API_BASE_URL, token, method, path, body },
  ) as Promise<ApiResult<T>>;
}

interface AvailableCurrencyDto {
  code: string;
  name: string;
  isActive: boolean;
}

interface ActiveCurrencyDto {
  id: string;
  code: string;
  name: string;
}

/**
 * Best-effort teardown for every wallet `createWallet` created during a test
 * (regardless of pass/fail) — without this, each E2E run leaves its throwaway
 * wallets in the shared dev database forever, and they accumulate across
 * sessions (found and manually purged once — see docs/PROGRESS.md 2026-09-16).
 * `DELETE /wallets/{id}` (UC-04) removes a wallet outright but 409s if it has
 * operation/snapshot history or is primary; those fall back to `/archive`
 * (UC-03), which at least drops them out of default wallet lists/dropdowns.
 * Errors are swallowed — a flaky cleanup call must never fail the test itself.
 */
async function cleanupCreatedWallets(page: Page): Promise<void> {
  const ids = trackedWalletIds(page);
  if (page.isClosed()) {
    return;
  }
  if (ids.length === 0) {
    await cleanupTrackedCurrencies(page);
    return;
  }
  const token = await page.evaluate(() => localStorage.getItem('lupexwallet.auth.token')).catch(() => null);
  if (!token) {
    return;
  }
  for (const id of ids) {
    await page
      .evaluate(
        async ({ apiBaseUrl, id, token }) => {
          const headers = { Authorization: `Bearer ${token}` };
          const deleted = await fetch(`${apiBaseUrl}/wallets/${id}`, { method: 'DELETE', headers });
          if (deleted.status === 409) {
            await fetch(`${apiBaseUrl}/wallets/${id}/archive`, { method: 'POST', headers });
          }
        },
        { apiBaseUrl: API_BASE_URL, id, token },
      )
      .catch(() => {
        // Best-effort: a page already navigating away, or a wallet another
        // test already cleaned up, must not fail this test's own result.
      });
  }
  await cleanupTrackedCurrencies(page);
}

/**
 * Best-effort removal of currencies a scenario registered with `trackCurrencyForCleanup` — after the
 * wallets above are gone (a currency used by a wallet or an operation, even an archived/deleted one,
 * answers 409 and simply stays active). Errors are swallowed for the same reason as above.
 */
async function cleanupTrackedCurrencies(page: Page): Promise<void> {
  const codes = trackedCurrencyCodes(page);
  for (const code of codes) {
    await removeCurrencyIfActive(page, code).catch(() => undefined);
  }
}

/**
 * `test`/`expect` for every E2E spec in this suite — import both from here
 * instead of '@playwright/test' directly. Wraps the built-in `page` fixture
 * so every wallet created via `createWallet` below is automatically deleted
 * (or archived, if it gained history) once the test finishes.
 */
export const test = base.extend({
  page: async ({ page }, use) => {
    await use(page);
    await cleanupCreatedWallets(page);
  },
});

export { expect };

const TOKEN_KEY = 'lupexwallet.auth.token';
const EXPIRES_AT_KEY = 'lupexwallet.auth.expiresAt';

/** Session of the first UI login in this worker, reused by later tests (see `login`). */
let cachedSession: { token: string; expiresAt: string } | null = null;

/**
 * Logs in. The first call in a worker goes through the login form; later calls put the same token into
 * localStorage, the way the app keeps it after a login. `POST /auth/login` is rate limited to 5 requests a minute
 * (`RateLimiting.cs`), so a form login in every test made later tests fail with "Неверный пароль" once the suite
 * ran faster than that. The login form itself keeps its own coverage through the first call.
 */
export async function login(page: Page): Promise<void> {
  await page.goto('/login');
  const session = cachedSession;
  if (session && new Date(session.expiresAt).getTime() - Date.now() > 60_000) {
    await page.evaluate(
      ({ token, expiresAt, tokenKey, expiresAtKey }) => {
        localStorage.setItem(tokenKey, token);
        localStorage.setItem(expiresAtKey, expiresAt);
      },
      { ...session, tokenKey: TOKEN_KEY, expiresAtKey: EXPIRES_AT_KEY },
    );
    await page.goto('/wallets');
    await expect(page).toHaveURL(/\/wallets$/);
    return;
  }

  await page.getByLabel('Пароль').fill(DEV_PASSWORD);
  // `exact`: with Google sign-in enabled the page also has «Войти через Google» (ADR-0033).
  await page.getByRole('button', { name: 'Войти', exact: true }).click();
  // UI v2: after login the app opens the Dashboard (docs/design/v2/07, A01).
  await expect(page).toHaveURL(/\/dashboard$/);
  // Scenarios start on Wallets (like the cached-session path above), as they did before v2.
  await page.goto('/wallets');
  await expect(page).toHaveURL(/\/wallets$/);
  cachedSession = await page.evaluate(
    ({ tokenKey, expiresAtKey }) => {
      const token = localStorage.getItem(tokenKey);
      const expiresAt = localStorage.getItem(expiresAtKey);
      return token && expiresAt ? { token, expiresAt } : null;
    },
    { tokenKey: TOKEN_KEY, expiresAtKey: EXPIRES_AT_KEY },
  );
}

/**
 * Makes sure the currency `code` is in the list of available currencies (ADR-0004 §7), which
 * is filled only by a rates refresh — a fresh database has none. If it is missing, runs
 * `POST /exchange-rates/refresh` against the real Frankfurter service (network required) and
 * checks again. Returns `true` when a refresh was needed, i.e. a page that was opened earlier
 * holds a stale (empty) list and must be reloaded. Fails with a clear message if the code is
 * still absent — without network access these e2e scenarios cannot run.
 */
export async function ensureAvailableCurrency(page: Page, code: string): Promise<boolean> {
  const isAvailable = async () => {
    const { body } = await apiRequest<AvailableCurrencyDto[]>(page, 'GET', '/currencies/available');
    return (body ?? []).some((currency) => currency.code === code);
  };

  if (await isAvailable()) {
    return false;
  }
  // 200 or 502 — only the resulting list matters; a 502 means the source is unreachable and fails below.
  await apiRequest(page, 'POST', '/exchange-rates/refresh');
  if (!(await isAvailable())) {
    throw new Error(
      `Currency ${code} is not in GET /currencies/available even after POST /exchange-rates/refresh — ` +
        'the e2e suite needs network access to the real Frankfurter service (https://api.frankfurter.dev/v2/).',
    );
  }
  return true;
}

/** {@link ensureAvailableCurrency} for the page the test is on: reloads it if the list had to be filled meanwhile. */
export async function ensureAvailableCurrencyOnPage(page: Page, code: string): Promise<void> {
  if (await ensureAvailableCurrency(page, code)) {
    await page.reload();
  }
}

/**
 * Makes sure the currency is active (`POST /currencies {code}`; 201 created, 409 already active) —
 * for scenarios that need an active currency without creating a wallet. Idempotent, not torn down
 * (see `trackCurrencyForCleanup` for the scenarios that want it removed again).
 */
export async function ensureCurrency(page: Page, code: string): Promise<void> {
  await ensureAvailableCurrency(page, code);
  const { status } = await apiRequest(page, 'POST', '/currencies', { code });
  expect([201, 409], `POST /currencies {code: ${code}} answered ${status}`).toContain(status);
}

/**
 * Removes the currency from the active ones if it is active (`DELETE /currencies/{id}`).
 * Returns the response status, or `null` when it was not active. 409 — still used by a wallet or an operation.
 */
export async function removeCurrencyIfActive(page: Page, code: string): Promise<number | null> {
  const { body } = await apiRequest<{ data: ActiveCurrencyDto[] }>(page, 'GET', '/currencies?limit=100');
  const active = body?.data.find((currency) => currency.code === code);
  if (!active) {
    return null;
  }
  return (await apiRequest(page, 'DELETE', `/currencies/${active.id}`)).status;
}

/**
 * The currency of the primary wallet (the calculation currency of the totals and the reports, ADR-0032 §1) among the active
 * currencies. A scenario that arranges its own wallet, loan or fund uses it instead of the first active currency: the order of
 * `GET /currencies` is not a contract, and a currency without a rate (JPY of `layout-state-missing-rate.spec.ts` stays active
 * in the shared database) would leave the new wallet out of the totals and its movements out of the forecast. No rate is added.
 * A database without a primary wallet gets one in USD (kept, as in `fund-kinds-plan-items.spec.ts`).
 */
export async function primaryWalletCurrency(page: Page): Promise<ActiveCurrencyDto> {
  const wallets = await apiRequest<{ data: Array<{ id: string; isPrimary: boolean; displayCurrencyId: string }> }>(
    page,
    'GET',
    '/wallets?limit=100',
  );
  expect(wallets.status, 'GET /wallets').toBe(200);
  let currencyId = wallets.body!.data.find((wallet) => wallet.isPrimary)?.displayCurrencyId;
  if (!currencyId) {
    await ensureCurrency(page, 'USD');
    const type = await apiRequest<{ id: string }>(page, 'POST', '/wallet-types', { name: `E2E основной тип ${Date.now()}` });
    const created = await apiRequest<{ id: string; displayCurrencyId: string }>(page, 'POST', '/wallets', {
      name: `E2E основной ${Date.now()}`,
      walletTypeId: type.body!.id,
      currencyCode: 'USD',
      initialBalanceAmount: 1000,
      accountingStartDate: isoDateDaysAgo(0),
    });
    expect(created.status, JSON.stringify(created.body)).toBe(201);
    expect((await apiRequest(page, 'POST', `/wallets/${created.body!.id}/set-primary`)).status).toBeLessThan(300);
    currencyId = created.body!.displayCurrencyId;
  }
  const { body } = await apiRequest<{ data: ActiveCurrencyDto[] }>(page, 'GET', '/currencies?limit=100');
  const currency = body?.data.find((item) => item.id === currencyId);
  expect(currency, `the primary wallet currency ${currencyId} is active`).toBeTruthy();
  return currency!;
}

/** Registers a currency to be removed from the active ones when the test finishes (after its wallets are cleaned up). */
export function trackCurrencyForCleanup(page: Page, code: string): void {
  trackedCurrencyCodes(page).push(code);
}

/**
 * Picks the option labelled `label` in a themed dropdown (`app-select`, ADR-0009 §6): opens it with a click on its
 * `role="combobox"` trigger and clicks the matching `role="option"` row. `target` is either the trigger itself
 * (e.g. `page.getByLabel('Кошелек')`) or a scope plus the `formcontrolname` of the field.
 */
export async function chooseOption(target: Locator, controlNameOrLabel: string, label?: string): Promise<void> {
  const trigger = label === undefined ? target : target.locator(`app-select[formcontrolname="${controlNameOrLabel}"]`).getByRole('combobox');
  const optionLabel = label ?? controlNameOrLabel;
  await expect(trigger).toBeEnabled();
  await trigger.click();
  // The selected row's check mark is decorative (excluded from the accessible name), so a preset value matches too.
  await trigger.page().getByRole('option', { name: optionLabel, exact: true }).click();
  await expect(trigger).toHaveText(optionLabel);
}

/** The text box of a themed date field (`app-date-input`, ADR-0009 §6); `fill()` accepts `YYYY-MM-DD` and `ДД.ММ.ГГГГ`. */
export function dateField(scope: Page | Locator, controlName: string): Locator {
  return scope.locator(`app-date-input[formcontrolname="${controlName}"] input`);
}

/** `YYYY-MM-DD` → `ДД.ММ.ГГГГ`, the way a themed date field shows a date. */
export function ruDate(isoDate: string): string {
  const [year, month, day] = isoDate.split('-');
  return `${day}.${month}.${year}`;
}

/**
 * Picks `code` in the wallet form's currency combobox (ADR-0004 §7: the choice comes from the list of
 * available currencies, there is no quick-add): type the code, choose the matching "CODE — name" option.
 */
export async function selectWalletCurrency(page: Page, code: string): Promise<void> {
  const combobox = page.locator('app-currency-select').getByRole('combobox');
  await expect(combobox).toBeEnabled();
  await combobox.click();
  await combobox.fill(code);
  await page.getByRole('option', { name: new RegExp(`^${code} —`) }).click();
  await expect(combobox).toHaveValue(new RegExp(`^${code} —`));
}

/**
 * In the open wallet create form: picks the first wallet type, or — on an empty reference list — creates
 * "E2E тип кошелька" through the dropdown's "+ добавить новый" row and its dialog (ADR-0009 §7), which selects it.
 */
export async function pickOrCreateWalletType(page: Page): Promise<void> {
  const trigger = page.locator('app-select[formcontrolname="walletTypeId"]').getByRole('combobox');
  // The placeholder says "Загрузка…" until the list has loaded — without waiting for it the option count below
  // races the request and could create a type that already exists (500 on the unique constraint).
  await expect(trigger).not.toHaveText('Загрузка…');
  await trigger.click();
  // `count()` does not wait: let the panel render (its last row is always "+ добавить новый") before counting,
  // otherwise an empty count right after the click makes every test try to create the same type again.
  const createRow = page.getByRole('option', { name: '+ добавить новый' });
  await expect(createRow).toBeVisible();
  const options = page.getByRole('option');
  const first = options.first();
  if ((await options.count()) <= 1) {
    await createRow.click();
    const dialog = page.getByRole('dialog', { name: 'Новый тип кошелька' });
    await dialog.locator('input[formcontrolname="name"]').fill('E2E тип кошелька');
    await dialog.getByRole('button', { name: 'Добавить' }).click();
    await expect(dialog).toBeHidden();
    await expect(trigger).toHaveText('E2E тип кошелька');
  } else {
    await first.click();
  }
}

/**
 * Creates a wallet type via the Wallets create-form "+ добавить новый" row if none exists yet, picks the currency
 * from the available ones (default EUR — every caller assumes it: transfer/balance-history/exchange-rates
 * scenarios need same-currency wallets), then fills and submits the form. Returns once the new wallet
 * card is visible, and returns the created wallet's id (also tracked automatically for teardown by the
 * `page` fixture above — no extra call needed at test sites). `name` should be unique per test to avoid
 * clashing with wallets left over from other scenarios sharing the same DB.
 *
 * The available list is filled only by a rates refresh, which `ensureAvailableCurrencyOnPage` triggers
 * against the real Frankfurter service when the code is missing (network required). The server activates
 * the currency itself when the wallet is created.
 */
export async function createWallet(
  page: Page,
  options: { name: string; initialBalance?: string; accountingStartDate?: string; currencyCode?: string },
): Promise<string> {
  const currencyCode = options.currencyCode ?? 'EUR';
  await ensureAvailableCurrencyOnPage(page, currencyCode);

  await page.getByRole('button', { name: 'Добавить кошелек' }).click();

  await pickOrCreateWalletType(page);

  await selectWalletCurrency(page, currencyCode);

  await page.locator('input[formcontrolname="name"]').fill(options.name);
  if (options.initialBalance) {
    await page.locator('input[formcontrolname="initialBalanceAmount"]').fill(options.initialBalance);
  }

  if (options.accountingStartDate) {
    // Defaults to today; operations/transfers dated before it are rejected, so scenarios that
    // create a past-dated record (ADR-0002: deletable with any date) need an earlier start date.
    await dateField(page, 'accountingStartDate').fill(options.accountingStartDate);
  }

  const [response] = await Promise.all([
    page.waitForResponse(
      (res) => res.request().method() === 'POST' && new URL(res.url()).pathname === '/api/v1/wallets',
    ),
    page.getByRole('button', { name: 'Создать', exact: true }).click(),
  ]);
  await expect(page.locator('.wallet-card', { hasText: options.name })).toBeVisible();

  const created = (await response.json().catch(() => null)) as { id?: string } | null;
  if (created?.id) {
    trackedWalletIds(page).push(created.id);
  }
  return created?.id ?? '';
}

/**
 * UTC calendar date `daysAgo` days before today, as `YYYY-MM-DD` (the format of `<input type="date">`).
 * UTC on purpose: the app's forms compute "today" as `new Date().toISOString().slice(0, 10)`.
 */
export function isoDateDaysAgo(daysAgo: number): string {
  const date = new Date();
  date.setUTCDate(date.getUTCDate() - daysAgo);
  return date.toISOString().slice(0, 10);
}

/** An operation type as GET /operation-types/tree returns it (ADR-0018). */
export interface OperationTypeDto {
  id: string;
  name: string;
  behaviorKind: 'Income' | 'Expense' | 'DeltaAdjustment' | 'Transfer';
  isActive: boolean;
  parentId: string | null;
  sortOrder: number;
}

const BEHAVIOR_BY_LABEL = { Доход: 'Income', Расход: 'Expense', 'Ручная корректировка': 'DeltaAdjustment' } as const;

/** The whole operation type reference, archived included (GET /operation-types/tree, no 100 limit). */
export async function operationTypeTree(page: Page): Promise<OperationTypeDto[]> {
  const { body } = await apiRequest<{ data: OperationTypeDto[] }>(page, 'GET', '/operation-types/tree?includeInactive=true');
  return body?.data ?? [];
}

/**
 * Makes sure an active root operation type with this exact name and behavior exists — the forms choose it in the
 * tree selector. Created through the API (the reference editor has its own scenarios in operation-type-tree.spec).
 * Reused across tests by design (idempotent) — not torn down, since it doesn't accumulate the way per-test wallets do.
 * Returns the type id. Must be called before the page that chooses the type is opened (the app caches the tree).
 */
export async function ensureOperationType(
  page: Page,
  name: string,
  behaviorKindLabel: 'Доход' | 'Расход' | 'Ручная корректировка',
): Promise<string> {
  const behaviorKind = BEHAVIOR_BY_LABEL[behaviorKindLabel];
  const existing = (await operationTypeTree(page)).find(
    (type) => type.isActive && !type.parentId && type.behaviorKind === behaviorKind && type.name === name,
  );
  if (existing) {
    return existing.id;
  }
  const created = await apiRequest<OperationTypeDto>(page, 'POST', '/operation-types', { name, behaviorKind });
  expect(created.status, `POST /operation-types «${name}»`).toBe(201);
  return created.body!.id;
}

/**
 * Chooses an operation type in the tree selector (`app-operation-type-picker`, ADR-0018 §3) of `scope`: opens it,
 * searches by the last name of `path` and clicks the hit with the full path («Родитель / Ребёнок»).
 */
export async function chooseOperationType(scope: Locator, path: string, controlName = 'operationTypeId'): Promise<void> {
  const picker = scope.locator(`app-operation-type-picker[formcontrolname="${controlName}"]`);
  const trigger = picker.locator('button.otp__trigger');
  await expect(trigger).toBeEnabled();
  await trigger.click();
  const name = path.split(' / ').at(-1)!;
  await picker.locator('input.otp__search').fill(name);
  await picker.getByRole('treeitem', { name: path, exact: true }).click();
  await expect(trigger).toHaveText(path);
}

/**
 * Chooses the parent of an operation type in the shared tree field (`app-operation-type-parent-picker`, issue #109) of
 * `scope` — the create dialog, the editor card or «Переместить»: opens it, searches by the last name of `path` and
 * clicks the hit with the full path. `ROOT_PARENT` chooses «Без родителя (корень)».
 */
export const ROOT_PARENT = 'Без родителя (корень)';

export async function chooseParentType(scope: Locator, path: string): Promise<void> {
  const picker = scope.locator('app-operation-type-parent-picker');
  const trigger = picker.locator('button.otp__trigger');
  await expect(trigger).toBeEnabled();
  await trigger.click();
  if (path !== ROOT_PARENT) {
    await picker.locator('input.otp__search').fill(path.split(' / ').at(-1)!);
  }
  await picker.getByRole('treeitem', { name: path, exact: true }).click();
  await expect(trigger).toHaveText(path);
}

/** Opens the Operations screen unless it is already open (a repeated `goto` would drop the list filter). */
async function ensureOperationsPage(page: Page): Promise<void> {
  if (new URL(page.url()).pathname !== '/operations') {
    await page.goto('/operations');
  }
}

/**
 * Narrows the Operations list to one wallet through the filter card, so a scenario sees only its own rows
 * regardless of what other scenarios left in the shared database. The filter survives the list reloads that
 * follow `createOperation` / `setStatedBalance` (they stay on the same page without a new `goto`).
 */
export async function filterOperationsByWallet(page: Page, walletName: string): Promise<void> {
  await ensureOperationsPage(page);
  await chooseOption(page.locator(".filters"), 'walletId', walletName);
  await page.locator('.filters').getByRole('button', { name: 'Применить' }).click();
}

/** Segment of the create-operation form (UI v2): the type dropdown lists only the selected kind's types. */
export type OperationKindLabel = 'Расход' | 'Доход' | 'Корректировка';

export async function selectOperationKind(dialog: Locator, kind: OperationKindLabel): Promise<void> {
  const segment = dialog.getByRole('group', { name: 'Вид операции' }).getByRole('button', { name: kind, exact: true });
  await segment.click();
  await expect(segment).toHaveAttribute('aria-pressed', 'true');
}

/** localStorage key of the last created operation: its date and the expense choice (offered for an hour, UC-11/UC-12, issue #136). */
export const LAST_OPERATION_DATE_KEY = 'lw.operations.lastDate.v1';

/**
 * Creates an operation of the named type through the "Добавить операцию" dialog, dated `date` (yyyy-MM-dd;
 * defaults to today — what was remembered from the previous operation is forgotten first). The type must already exist
 * (`ensureOperationType`). Returns once the dialog is closed and the "Операция создана" toast is shown. Stays on the
 * Operations screen.
 */
export async function createOperation(
  page: Page,
  options: { walletName: string; typeName: string; amount: string; date?: string; kind?: OperationKindLabel },
): Promise<void> {
  await ensureOperationsPage(page);
  // The remembered date and expense choice (wallet, type, currency — issue #136) of the previous operation are forgotten:
  // every field is set explicitly below.
  await page.evaluate((key) => localStorage.removeItem(key), LAST_OPERATION_DATE_KEY);
  await page.locator('.page-heading').getByRole('button', { name: 'Добавить операцию' }).click();

  const dialog = page.getByRole('dialog', { name: 'Новая операция' });
  await expect(dialog).toBeVisible();
  await selectOperationKind(dialog, options.kind ?? 'Расход');
  await chooseOption(dialog, 'walletId', options.walletName);
  if ((options.kind ?? 'Расход') === 'Корректировка') {
    await chooseOption(dialog, 'operationTypeId', options.typeName);
  } else {
    await chooseOperationType(dialog, options.typeName);
  }
  await dialog.locator('input[formcontrolname="amount"]').fill(options.amount);
  if (options.date) {
    await dateField(dialog, 'operationDate').fill(options.date);
  }
  await dialog.getByRole('button', { name: 'Создать', exact: true }).click();

  await expect(dialog).toBeHidden();
  await expect(page.getByText('Операция создана')).toBeVisible();
}

/**
 * States the wallet balance at the end of `date` through the "Указать баланс" dialog (ADR-0003 §6) and waits
 * for the `PUT /wallets/{id}/accounts/{accountId}/stated-balances/{date}` response (the account of a one-account
 * wallet is selected by the form). Returns its status: 201 when the balance was
 * stated for the first time, 200 when a previous value was replaced. Stays on the Operations screen with the
 * dialog closed.
 */
export async function setStatedBalance(
  page: Page,
  options: { walletName: string; date: string; amount: string },
): Promise<number> {
  await ensureOperationsPage(page);
  await page.locator('.page-heading').getByRole('button', { name: 'Указать баланс' }).click();

  const dialog = page.getByRole('dialog', { name: 'Указать баланс на дату' });
  await expect(dialog).toBeVisible();
  await chooseOption(dialog, 'walletId', options.walletName);
  // The lookup for the wallet and date puts an already stated balance into the empty amount field: wait for its
  // answer first, otherwise it can land between the focus and the typing of fill() and give «350320» instead of «320».
  // The hint alone is not enough: the hint of the previous date (the dialog's default) is already visible while the
  // lookup of the typed date is still in flight, so wait for both lookup requests of exactly this date.
  const lookupResponse = (matches: (params: URLSearchParams) => boolean) =>
    page.waitForResponse((r) => r.request().method() === 'GET' && matches(new URL(r.url()).searchParams));
  const lookupResponses = Promise.all([
    lookupResponse((params) => params.get('date') === options.date),
    lookupResponse((params) => params.get('kind') === 'StatedBalanceCorrection' && params.get('dateFrom') === options.date),
  ]);
  await dateField(dialog, 'date').fill(options.date);
  await lookupResponses;
  await expect(
    dialog.locator('.balance-lookup').getByText(/^(По операциям на конец дня|Не удалось получить баланс)/),
  ).toBeVisible();
  await dialog.locator('input[formcontrolname="amount"]').fill(options.amount);
  await expect(dialog.locator('input[formcontrolname="amount"]')).toHaveValue(options.amount);

  const [response] = await Promise.all([
    page.waitForResponse(
      (res) => res.request().method() === 'PUT' && new URL(res.url()).pathname.includes('/stated-balances/'),
    ),
    dialog.getByRole('button', { name: 'Указать баланс', exact: true }).click(),
  ]);
  await expect(dialog).toBeHidden();
  return response.status();
}

/**
 * The shared dev DB accumulates wallets across E2E runs (own known limitation,
 * see docs/PROGRESS.md), so the grid can be tall enough that Playwright's
 * built-in auto-scroll-then-click races the page's own scroll/reflow and the
 * click lands before the target has actually settled at its post-scroll
 * position — confirmed by comparing a plain `.click()` (flaky here) against
 * `.scrollIntoViewIfNeeded()` + a settle wait + `.click()` (reliable). Not an
 * app bug: a manual click in a real browser and `el.click()` via
 * `page.evaluate` both toggle the menu correctly regardless of list length.
 */
export async function clickWalletMenuTrigger(trigger: Locator): Promise<void> {
  await trigger.scrollIntoViewIfNeeded();
  await trigger.page().waitForTimeout(150);
  await trigger.click();
}

// ---- Saved financial plans (#114: one open plan per calendar month and scope) ----

interface OpenPlanDto {
  id: string;
  name: string;
  from: string;
  to: string;
  scope: string;
  status: 'Open' | 'Archived';
  version: number;
}

/**
 * Frees the months `from`..`to` of a scope in the shared e2e database: every open plan over them is archived (#114 — a new
 * plan over an occupied month answers 409). Returns the names of the archived plans.
 */
export async function archiveOpenPlansOverlapping(page: Page, from: string, to: string, scope = 'SpendableIncluded'): Promise<string[]> {
  const list = await apiRequest<OpenPlanDto[]>(page, 'GET', '/financial-plans');
  expect(list.status).toBe(200);
  const archived: string[] = [];
  for (const plan of list.body!.filter((p) => p.status === 'Open' && p.scope === scope && p.from.slice(0, 7) <= to.slice(0, 7) && from.slice(0, 7) <= p.to.slice(0, 7))) {
    const result = await apiRequest(page, 'POST', `/financial-plans/${plan.id}/archive`, { version: plan.version });
    expect(result.status, `archive ${plan.name}`).toBe(200);
    archived.push(plan.name);
  }
  return archived;
}

/** Archives (when open) and deletes the plans whose name starts with `prefix` — only an archived plan is deleted (#114). */
export async function removePlansNamed(page: Page, prefix: string): Promise<void> {
  const list = await apiRequest<OpenPlanDto[]>(page, 'GET', '/financial-plans');
  expect(list.status).toBe(200);
  for (const plan of list.body!.filter((p) => p.name.startsWith(prefix))) {
    let version = plan.version;
    if (plan.status === 'Open') {
      const archived = await apiRequest<OpenPlanDto>(page, 'POST', `/financial-plans/${plan.id}/archive`, { version });
      expect(archived.status).toBe(200);
      version = archived.body!.version;
    }
    expect((await apiRequest(page, 'DELETE', `/financial-plans/${plan.id}?version=${version}`)).status).toBe(204);
  }
}

/**
 * #116: adds an everyday limit to the open saved plan cabinet through «+ Лимит» of the editor — the template (open months)
 * or one month (`month`, yyyy-MM). Chooses the expense type in the drawer's tree picker; waits for the drawer to close.
 */
export async function addPlanEveryday(page: Page, options: { name: string; amount: string; typeName: string; month?: string }): Promise<void> {
  await page.locator('[data-editor] [data-add="Everyday"]').first().click();
  const dialog = page.locator('[data-entry-dialog]');
  await expect(dialog).toBeVisible();
  if (options.month) {
    await dialog.locator('[data-entry-scope]').selectOption('month');
    await dialog.locator('[data-entry-month]').selectOption(options.month);
  }
  const form = dialog.locator('[data-everyday-form]');
  await form.locator('input[formcontrolname="name"]').fill(options.name);
  await form.locator('input[formcontrolname="amount"]').fill(options.amount);
  const picker = form.locator('app-operation-type-tree-picker');
  await picker.locator('button.otp__trigger').click();
  await picker.locator('input.otp__search').fill(options.typeName);
  await picker.getByRole('treeitem', { name: options.typeName, exact: true }).click();
  await expect(form.locator('[data-everyday-types]')).toContainText(options.typeName);
  await form.getByRole('button', { name: 'Добавить в план' }).click();
  await expect(dialog).toBeHidden();
}

/** #116: links an existing source to the template through «+ <group>» → «Связать существующую» of the editor. */
export async function linkPlanSource(page: Page, options: { group: string; kind?: string; search: string; id: string; limit?: string }): Promise<void> {
  await page.locator(`[data-editor] [data-add="${options.group}"]`).first().click();
  const dialog = page.locator('[data-entry-dialog]');
  await expect(dialog).toBeVisible();
  if (options.kind) {
    await dialog.locator('[data-entry-kind]').selectOption(options.kind);
  }
  // #127: a legacy fund link only links — the dialog shows no «Создать новую / Связать существующую» tabs for it.
  const linkTab = dialog.locator('[data-mode="link"]');
  if ((await linkTab.count()) > 0) {
    await linkTab.click();
  }
  await dialog.locator('[data-entry-search]').fill(options.search);
  await dialog.locator(`[data-option="${options.id}"]`).click();
  await expect(dialog.locator(`[data-option="${options.id}"]`)).toHaveAttribute('aria-selected', 'true');
  if (options.limit !== undefined) {
    // #143: a category limit takes the plan's own amount when it is linked.
    await dialog.locator('[data-limit-amount]').fill(options.limit);
  }
  await dialog.locator('[data-link-submit] button').click();
  await expect(dialog).toBeHidden();
  await expect(page.locator(`[data-editor] [data-row][data-source="${options.id}"]`)).toBeVisible();
}

const CLOCK_INSTALLED_PROP = '__e2eClockInstalled';

/**
 * The controllable business date of the e2e stand (ADR-0020 §1, #116): moves the application clock of the API
 * (`PUT /api/v1/e2e/clock`, only a Development host with `E2E__ControllableClock=true`) and the browser clock
 * (`page.clock`) to `iso`, then logs in again — the token's expiry is counted from the shifted clock, so a reload keeps the
 * session. Time keeps flowing from `iso` on both sides. Undo with {@link resetBusinessNow} in a `finally`. A spec using
 * it must run serially. Each call is one login (5 a minute; a 429 waits for the window).
 */
export async function setBusinessNow(page: Page, iso: string): Promise<void> {
  const clock = await apiRequest(page, 'PUT', '/e2e/clock', { utcNow: iso });
  expect(clock.status, 'the e2e stand needs the controllable clock: run the API in Development with E2E__ControllableClock=true (e2e/README.md)').toBe(200);
  const store = page as unknown as { [CLOCK_INSTALLED_PROP]?: boolean };
  if (store[CLOCK_INSTALLED_PROP]) {
    await page.clock.setSystemTime(new Date(iso));
  } else {
    await page.clock.install({ time: new Date(iso) });
    store[CLOCK_INSTALLED_PROP] = true;
  }
  // `POST /auth/login` is limited to 5 a minute (its window does not follow the application clock): a 429 waits for it.
  let session: { token: string; expiresAt: string } | null = null;
  for (let attempt = 0; attempt < 15 && !session; attempt++) {
    const answer = await page.evaluate(
      async ({ apiBaseUrl, password }) => {
        const response = await fetch(`${apiBaseUrl}/auth/login`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ password }) });
        return { status: response.status, body: response.ok ? ((await response.json()) as { token: string; expiresAt: string }) : null };
      },
      { apiBaseUrl: API_BASE_URL, password: DEV_PASSWORD },
    );
    expect([200, 429], 'login under the shifted clock').toContain(answer.status);
    session = answer.body;
    if (!session) {
      await page.waitForTimeout(5_000);
    }
  }
  expect(session, 'login under the shifted clock (rate limit 5/min)').not.toBeNull();
  await page.evaluate(
    ({ token, expiresAt, tokenKey, expiresAtKey }) => {
      localStorage.setItem(tokenKey, token);
      localStorage.setItem(expiresAtKey, expiresAt);
    },
    { ...session!, tokenKey: TOKEN_KEY, expiresAtKey: EXPIRES_AT_KEY },
  );
}

/** Back to the system time on the API (the browser page of the test is closed with the test). */
export async function resetBusinessNow(page: Page): Promise<void> {
  await apiRequest(page, 'DELETE', '/e2e/clock').catch(() => undefined);
}
