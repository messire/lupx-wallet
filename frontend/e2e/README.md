# Browser smoke tests (Playwright)

Runs against the real running app — a live Angular dev server talking to the
real .NET API and a real Postgres — not a mocked frontend. The only
intentional exception is `wallets.spec.ts`'s save-error scenario, which
intercepts just the one request that must fail, so that scenario is
deterministic instead of depending on a specific business-rule conflict.

## Running locally

Requires the full stack already running (see repo root README for Docker
Compose, or run backend + `ng serve` from each project's own README) and a
database with the auth password from `backend/README.md`
(`ChangeMe123!`, dev-only).

```bash
npx playwright install --with-deps chromium   # once
npm run e2e
```

Set `E2E_BASE_URL` if the frontend isn't on `http://localhost:4200`. Set `E2E_API_BASE_URL` (default `http://localhost:5086/api/v1`) if the API runs elsewhere — the helpers in `fixtures.ts` call it directly; the dev server's own API address is `src/environments/environment.development.ts`.

**Rates come from a local stub, not the real Frankfurter service.** `e2e/support/rates-stub.mjs` is a Frankfurter v2
stand-in (`currencies`, `rates` latest and for a period, 422 for an unknown code): fixed rates for USD, EUR (1.08 USD — not
1.1, see `multi-currency.spec.ts`), GBP (1.25), CHF, RUB, PLN, and JPY listed **without** any rate. CI starts it in the e2e job
and points the backend at it (`ExchangeRates__FrankfurterBaseUrl`, job env only — production keeps
`https://api.frankfurter.dev/v2/`). The list of available currencies (ADR-0004 §7) is empty on a fresh database and is filled by a
rates refresh; `createWallet` and the currency helpers in `fixtures.ts` (`ensureAvailableCurrency`, `ensureCurrency`) call
`POST /exchange-rates/refresh` when the needed code is missing. JPY stays active in the shared database once a spec used it,
so a scenario that arranges its own wallet, loan or fund takes `primaryWalletCurrency(page)` (the primary wallet currency, the
calculation currency of the reports), never the first entry of `GET /currencies` — that order is not a contract.
`wallet-reserves.spec.ts` also drives the stub's EUR → USD
through its control address `E2E_RATES_STUB_URL` (`PUT /__stub/rates`, `POST /__stub/reset`, `GET /__stub/state`) and is
skipped locally without it (in CI it fails instead). Locally, the same way as CI:

```bash
node e2e/support/rates-stub.mjs &            # RATES_STUB_PORT, default 5967
ASPNETCORE_ENVIRONMENT=Development E2E__ControllableClock=true \
  ExchangeRates__FrankfurterBaseUrl=http://127.0.0.1:5967/v2/ \
  dotnet run --project backend/src/Host/LupexWallet.Api --urls http://localhost:5086
E2E_RATES_STUB_URL=http://127.0.0.1:5967 npx playwright test e2e/wallet-reserves.spec.ts --retries=0
```

The other specs pass against the real service too (their assertions do not depend on rate values); `wallet-reserves.spec.ts`
needs the stub. A wallet's currency is chosen by code in
the currency combobox — there is no quick-add for currencies.

### Controllable business date

`setBusinessNow(page, iso)` / `resetBusinessNow(page)` in `fixtures.ts` move the business date of the stand (ADR-0020 §1, #116):
`PUT /api/v1/e2e/clock {utcNow}` shifts the application clock of the API (time keeps flowing from there), `page.clock` shifts the
browser, and a new login gives a token whose expiry follows the shifted clock. The endpoints exist only when the API runs in
`Development` with `E2E__ControllableClock=true` (the CI e2e job sets it); in any other environment the flag stops the host
at startup, without it the endpoints answer 404 and are not in OpenAPI. Run the API for the e2e suite like this:

```bash
ASPNETCORE_ENVIRONMENT=Development E2E__ControllableClock=true dotnet run --project backend/src/Host/LupexWallet.Api --urls http://localhost:5086
```

A spec that uses the clock runs serially (`test.describe.configure({ mode: 'serial' })`) and resets it in a `finally`.

Login is limited to 5 requests/minute and every test logs in: run spec files one at a time with a pause
of about a minute between them.

CI splits the suite into three shards (`--shard=N/3`, by spec file), each against its own fresh database, backend and
clock: a spec must not rely on data or state left by another spec — seed what it needs through the `ensure*`/`create*`
helpers of `fixtures.ts`.

### Legacy addressed reserve after the migration (#161)

`legacy-addressed-reserve.spec.ts` checks data written in the OLD schema (before the Funds migration `ReservePositions`) and
migrated by the backend at startup, so it needs a stand of its own. `e2e/support/legacy-addressed-reserve.sh` builds it, runs
the given command (default: the spec with `--retries=0`) and removes it:

- **Local server only.** `PGHOST` must be `localhost`, `127.0.0.1`, `::1` or a unix socket directory (`PGHOSTADDR`, if set,
  `127.0.0.1`/`::1`); anything else (`PGHOST=db.example.com`) is refused with exit code 2 before any connection, build or
  process start. `PGSERVICE`, `PGSERVICEFILE`, `PGDATABASE` and the former `LEGACY_DB` are refused too.
- **A new one-off database.** `lupex_e2e_legacy_<UTC timestamp>_<8 random hex>`; if that name already exists (checked, then
  `createdb` itself), the script stops with exit code 1 and touches nothing. Only the database it created is dropped, on any
  exit (success, failure, Ctrl+C) — never another one.
- **A backend of its own.** On `BACKEND_PORT` (default 5087, not the suite's 5086), in its own process group; if the port is
  already taken the script stops — it never stops other processes (no `pkill`), and the suite's backend keeps running. On exit
  only that process group is stopped.
- **The stand.** The backend on the new database applies every migration, `legacy-addressed-reserve-seed.mjs` creates the
  wallet (USD 1000 + EUR 200) and the fund in USD through the API, the backend stops, `dotnet ef database update
  20261223004605_DropFundDeadlineTargetDateCheck --context FundsDbContext` rolls the Funds schema back, psql writes two
  addressed positions with their journal in the old schema (250 USD on the USD account — reserve 300, release 50, no position
  id; 40 EUR on the EUR account — a legacy id), and the backend starts again and migrates them.
- **The command** gets `E2E_LEGACY_RESERVE_FILE` (a temporary file with the ids and `apiBaseUrl` of the stand, removed on exit)
  and `E2E_API_BASE_URL` (the stand's backend, for `apiRequest`). The dev server's app calls the suite's API
  (`environment.development.ts`, http://localhost:5086/api/v1; another address — `E2E_APP_API_BASE_URL`): the spec sends every
  request of the page to that address to the stand's backend instead (`page.route`), so the suite's backend and database see
  nothing. Without `E2E_LEGACY_RESERVE_FILE` the spec is skipped, so the normal runs and shards never depend on it. The exit
  code is the command's.

Needs dotnet-ef 8 (`dotnet tool install --global dotnet-ef --version 8.0.11`), psql/createdb/dropdb, the rates stub and the
Angular dev server:

```bash
cd frontend
node e2e/support/rates-stub.mjs &
npm start -- --port 4200 &   # if not running yet
export ASPNETCORE_ENVIRONMENT=Development E2E__ControllableClock=true \
  ExchangeRates__FrankfurterBaseUrl=http://127.0.0.1:5967/v2/ PGHOST=localhost PGUSER=postgres PGPASSWORD=...
bash e2e/support/legacy-addressed-reserve.sh            # the spec, --retries=0
bash e2e/support/legacy-addressed-reserve.sh npx playwright test e2e/legacy-addressed-reserve.spec.ts --headed
```

CI runs it in shard 1 only, after the shard's own specs, in one step «Browser check of a legacy addressed reserve…» (the
shard's backend on 5086 keeps running; the stand uses 5087). The shard's database and the other shards are untouched.

### Вход через Google (#166, ADR-0033)

Настоящий Google в e2e не используется. `google-sign-in.spec.ts` подменяет ответы `/auth/config`, `/auth/google/start`
и `/auth/google/exchange` в браузере и работает на любом стенде. Полная цепочка SPA → backend → провайдер → backend → SPA
проверяется против локального фейкового OIDC-провайдера `e2e/support/fake-oidc-server.mjs` (порт `FAKE_OIDC_PORT`,
по умолчанию 5966; subject `FAKE_OIDC_SUBJECT`, по умолчанию `e2e-owner-subject`):

```bash
node e2e/support/fake-oidc-server.mjs &
ASPNETCORE_ENVIRONMENT=Development E2E__ControllableClock=true \
  Auth__Mode=Transition Auth__Google__Authority=http://localhost:5966 Auth__Google__RequireHttpsMetadata=false \
  Auth__Google__ClientId=e2e-client Auth__Google__ClientSecret=e2e-secret \
  Auth__Google__CallbackUri=http://localhost:5086/api/v1/auth/google/callback \
  Auth__Google__FrontendRedirectUris__0=http://localhost:4200/auth/callback \
  Auth__Google__OwnerSubject=e2e-owner-subject \
  dotnet run --project backend/src/Host/LupexWallet.Api --urls http://localhost:5086
E2E_FAKE_OIDC_URL=http://localhost:5966 npx playwright test e2e/google-sign-in.fake-provider.spec.ts
```

`google-identify.fake-provider.spec.ts` (получение subject владельцем, ничего не привязывается) требует тот же backend,
но **без** `Auth__Google__OwnerSubject`, и запускается с `E2E_FAKE_OIDC_IDENTIFY=1`. Без этих переменных оба
fake-provider-спека пропускаются.

## What each file covers

- `wallets.spec.ts` — the four scenarios required by the architecture audit
  (docs/PROGRESS.md, "CI и браузерные проверки"): create a wallet, a failed
  save shows a readable error and keeps the entered data, delete-confirmation
  dialog removes the wallet, Escape dismisses the dialog without deleting and
  returns focus to the button that opened it.
- `operations.spec.ts` — create an operation (toast, row), Escape, soft delete/restore of a past-dated operation; an amount typed as an expression or with a comma reaches `POST /operations` as its result (`(100-55)/9` → `5`, `110 + 34` → `144`, `12,5` → `12.5`), a malformed expression and a division by zero are rejected; a new operation opens with the date of the one created within the last hour (also after a reload) and with today once the remembered moment is an hour old. 6 scenarios, each logs in: run it alone, with a pause of about a minute before and after it. `createOperation` without a date forgets the remembered date first, so its operation is dated today.
- `operation-description.spec.ts` — issue #130 (UC-14a): one serial test, one login. Through the form: an expense «Пиво» with `"  Guinness Draught "` (saved trimmed), one without a description, an income with one and without; the description is the second line under the category after a reload, rows without it have no empty line. 255 characters are accepted, 256 show «Не длиннее 255 символов — сейчас 256» and block «Создать». Suggestions: «Gu» in «Пиво» offers «Guinness Draught», in «Кухня» it does not, back in «Пиво» it does again; free text «Budweiser» is saved; a keyboard pick (ArrowDown + Enter). 22 filler operations through the API, then the «Описание» filter finds «guinness» beyond the first page together with the wallet filter, keeps `search` in the URL across a reload. Wallet detail shows the description. Every theme of `themes.json` × 1440/390: the description line count equals the API's, no horizontal overflow; screenshots go to `E2E_SCREENSHOT_DIR` when set. Edit to «Guinness Draught 0,5», reload, clear → `description: null`. Run it alone (one login), a pause of about a minute before the next spec.
- `reference-data.spec.ts` — the currencies tab: add a currency from the available ones, then remove it
  from the active ones (with the confirmation dialog).
- `stated-balance.spec.ts` — "Указать баланс" (ADR-0003 §6): the worked example with the correction amounts, replacing a stated
  value (200), the date range, the live hint "По операциям на конец дня" in its `aria-live` region, the amount format and focus
  return on Escape, and an adjustment next to a stated balance. It has 3 scenarios and every scenario logs in, so it counts
  as 3 of the 5 logins per minute: run it alone, with a pause of about a minute before and after it.
- `wallets.spec.ts` additionally checks that a wallet in a not-yet-active currency activates it.
- `exchange-rates.spec.ts` additionally checks that without a primary wallet "Обновить сейчас" still loads
  the list of available currencies.
- `ui-v2-shell.spec.ts` — UI v2 shell (docs/design/v2/07, A01–A03): a form login opens the Dashboard, the root path
  and a v0.4 audit link with query params redirect to the new paths (the «Аудит» tab is current), a stored
  `premium-fintech` migrates to `indigo-glass` (storage rewritten, `link#lw-theme-css` → `theme-indigo-glass.css`), the
  header menu lists only the released themes of the registry, and the theme survives a reload and a logout. One form login of
  its own plus `login()`.
- `funds.spec.ts` — stage 1 of the debt/fund merge (ADR-0010 В13–В16): creates a fund of the type «Долг» (#125) with a free-text creditor
  (EUR wallet, an expense operation type), reserves 200 of 500, records «Расход в счёт фонда» of 150 and checks that
  «Осталось» on the card is 350 and the server's `spent`/`remaining`/`reserved` and the wallet reservation (released
  from 200 to 50); the expense is listed in the fund detail. Closes the fund at the end so the wallet teardown can
  archive the wallet. One `login()`.
- `fund-kinds-plan-items.spec.ts` — #125–#127 (ADR-0027): the fund form starts with the type («Накопление»/«Долг»), the creditor
  only for a debt, no start date or loan link, the cross «Закрыть окно» closes it; a fund created without a type is «Тип не
  выбран»; the list filter «Долги». A yearly plan 2027 gets «Накопление на цель» USD 100 (an existing goal) and «Погашение
  долгов» USD 100 through the compact forms (no fund fields), March of the debt budget set to 0 (the template keeps 100); the
  debt queue (A 300 p100, B 200 p99 due 2027-02-15) is covered in April / June, B «не успевает»; the goal is not in the queue;
  every theme at 390 px without horizontal overflow. `E2E_SCREENSHOTS_DIR` saves screenshots at 1440 and 390. One `login()`;
  archives the open plans of 2027, closes its funds at the end.
- `fund-reserves-without-schedule.spec.ts` — issue #139 (ADR-0028): a goal fund EUR 100 is created through the form without
  any contribution field (no strategy, account, day, amount); 40 is reserved without a plan (`reserved` = 40), the detail shows
  «Покрыто» 40 and no «Ближайший взнос» / «Планы пополнения»; an old `/funds?tab=contributions` opens «Фонды» and there is no
  «Взносы» tab; `GET /reporting/fund-contributions`, `/funds/contribution-executions`, `/funds/{id}/reserve-plans` answer 404;
  the reserve is released without a plan (`reserved` = 0). Closes the fund at the end. One `login()`. (Replaces
  `fund-strategies.spec.ts` of R3, removed with the contribution schedules.)
- `wallets-layout.spec.ts` — issue #163, the list + detail panel of «Кошельки». Serial; seeds wallets through the API (1000 USD,
  340 USD, a long name with a large EUR amount, …) and a Goal fund in EUR with a whole-wallet reserve of 300 EUR on two of them,
  sets EUR → USD as `wallet-reserves.spec.ts` does (at the rates stub, a barrier refresh, then by hand; without
  `E2E_RATES_STUB_URL` a local run skips the panel-numbers test only, CI fails it). Panel numbers: «Свободно» 670 → 655 USD at 1.10 → 1.15 and a deficit of
  5 USD at 340 USD, the position (the shared `app-reserve-positions` of the fund card: «Фонд · весь кошелёк», «Номинал»,
  «Покрыто», «Не хватает»), reconciled with `GET /reporting/free-funds`. Selection: the first row on entry, click and ArrowDown
  without a dialog, reload and a theme switch keep it. Layout in every theme of the registry (`src/app/themes/themes.json`, 8;
  `E2E_THEMES`, comma-separated, only narrows the run) at 1440/768/390 × 900 — 24 combinations in a plain CI run, each opened
  at its size after the theme, the fonts and the data: split at 1440, the narrow drawer returns focus to its row, no
  horizontal scroll, no clipped amounts, nothing under the bottom bar, at least one row on the first screen at 1440. With
  `E2E_SCREENSHOT_DIR` set: per combination the first screen `wallets-<theme>-<width>.png` (plus `-end`, and `-detail` of the
  narrow drawer) and the measurements `wallets-<theme>-<width>.json` (page scroll width, clipped/outside amounts, bottom bar
  top and content bottom, rows total / fully visible on the first screen). #163 «с возвратом к той же строке, фокусу и позиции»
  (`expectReturnToRow`, every width where the detail opens over the list — 768 and 390): ten more USD wallets make the 390
  list 15 rows, longer than the screen; from `/wallets` the row in the middle of the list is scrolled to the centre of the
  screen (at 390 asserted: scrollable height > 300, offset > 100 and at least 100 px before the end — neither 0 nor the end
  can be «restored» by chance; the theme's entrance animations are awaited), opened with a click and closed once with
  «Закрыть» and once with the browser's «Назад» — the same `scrollY` and row top (±2 px), the row in the viewport, its link
  focused; measurements in `wallets-<theme>-<width>-return.json`. Archives the wallets and closes the fund at the end. One
  `login()`.
- `layout-matrix.spec.ts` — issue #165 (preparation; final acceptance on the integrated staging): the new composition of
  «Главная» (#162), «Кошельки» (#163) and «Финансовый план» (#164) in every released theme of `themes.json` at 1440×900,
  768×900 and 390×900 — 3 × 8 × 3 = 72 combinations, whose count and uniqueness are asserted before the run and over the
  recorded results (no gaps, no extras). **Skipped unless `E2E_LAYOUT_MATRIX=1`** (`npm run e2e:layout-matrix`), so the
  sharded CI run is not longer; ~1.5–2 min on its own. One fixture seeded once through the API (a primary USD wallet with an
  EUR account, five wallets with a long name, a large and a negative amount, whole-wallet reserves — mixed coverage and a
  deficit after EUR → USD 1.10 → 1.50 entered by hand, planned income/expenses and a saved plan of the month, an expense of
  today); the reference answers of #160 (`/reporting/daily-finance`, `/reporting/free-funds`, `/reporting/financial-plan` of
  the month, USD, `SpendableIncluded`) are read once on one date and every combination reconciles the visible values with
  them (a loading placeholder, an API error or an empty list fails the combination). Per combination the viewport is set
  first and the route opened directly, then `data-theme-ready`, `document.fonts.ready` and the data are awaited; the first
  screen goes to `<route>__<theme>__<w>x<h>.png` and the measurements (horizontal page scroll, clipped amounts, amounts
  outside the viewport, overlaps of the key blocks, actions under the fixed bottom bar; at 1440 — the quick-entry button, five
  rows and the panel, four summary values and the start of the chart with the details collapsed) to `combos/<id>.json` in
  `E2E_LAYOUT_DIR` (default `e2e/screenshots/issue165`); `manifest.json` collects them with the reference answers, the last
  test fails with the deviations listed by id. Separately: a theme switch without a reload keeps the quick-entry draft and the
  expanded «Расчёт и исполнение»; keyboard — Enter on a wallet row selects it, Enter/Space toggle «Расчёт и исполнение»;
  390 px — the browser's «Назад» after a bottom-bar jump returns each screen with its data, and closes an open wallet detail.
  The #161 control examples (`wallet-reserves.spec.ts`) and the #163 checks (`wallets-layout.spec.ts`) are not repeated;
  menus and DnD stay in `wallet-card-menu.spec.ts` / `wallet-drag-transfer.spec.ts`. Cleans up its data in `afterAll`
  (wallets without history are deleted, others archived; the previous primary wallet is restored). One `login()`. With the
  rates stub (`E2E_RATES_STUB_URL`) EUR → USD 1.50 is also set at the stub behind the refresh barrier of `wallet-reserves.spec.ts`
  (`e2e/support/rates-stub-client.ts`), so no background refresh brings its rate back after the reference answers are read; the
  stub is reset after the file. The measurements live in `e2e/support/layout-measure.ts` (shared with the state scenarios below):
  a control inside a closed `<details>`/`content-visibility: hidden` block or fully clipped by an ancestor is not counted as «under
  the bottom bar».

  ```bash
  E2E_BASE_URL=http://localhost:4200 E2E_LAYOUT_DIR=/tmp/issue165 E2E_COMMIT=$(git rev-parse HEAD) \
    E2E_RATES_STUB_URL=http://127.0.0.1:5967 npm run e2e:layout-matrix -- --retries=0
  ```
  **«До/после» on the same data (#165)**: `E2E_LAYOUT_BASELINE=1` runs the same spec, fixture and measurements against an older
  frontend; a screen that does not reach the filled state of the new composition (its data request, blocks, reconciled values)
  is recorded as a problem of that combination (first line of the failed check) instead of stopping it, and the checks of the
  new composition only (theme switch, keyboard, mobile back, «no deviations») are skipped; `manifest.json` gets `baseline: true`
  and `frontendCommit` (`E2E_FRONTEND_COMMIT`). The old frontend is a second worktree with only `frontend/` checked out, served
  on the same port against the current backend (fresh database), e.g. before #162/#164 (`28743e8`, the parent of PR #178):

  ```bash
  git worktree add --no-checkout --detach ../wt-before 28743e8 && cd ../wt-before && git sparse-checkout set --no-cone /frontend/ && git checkout
  cd frontend && npm ci && npx ng serve --port 4200 &            # instead of the current frontend
  cd <current>/frontend && E2E_LAYOUT_MATRIX=1 E2E_LAYOUT_BASELINE=1 E2E_FRONTEND_COMMIT=28743e8 E2E_LAYOUT_DIR=/tmp/before \
    E2E_RATES_STUB_URL=http://127.0.0.1:5967 CI=true npx playwright test e2e/layout-matrix.spec.ts --retries=0
  ```
- `layout-gaps.spec.ts` — issues #162–#164, what the closing evidence had only on screenshots, **in every CI run** (not opt-in),
  real data through the API (a primary USD wallet, planned income/expense of the month),
  every released theme of `themes.json`. Each test quotes its issue text. #162: at 1440×900 with the side menu expanded
  (`lw.sidebar.collapsed = false`) the quick entry in «Расход» and «Доход», filled and with validation errors (empty submit) —
  the kind switch, every field, every error text and the whole submit button inside the viewport at scroll 0, no two of them
  overlap, no ancestor up to the grid cell clips/scrolls the form; the grid by rects — «Ориентир ширины 59/41» is a guide, not a
  threshold: the left share is measured and recorded (`leftShare` in `162-grid-<theme>.json`, a `ratio` annotation of the
  test in the report), only the orientation is asserted (the left column wider than the right one; the theme's entrance
  animations are awaited first); the form on the right from the top of the balance to the bottom
  of the daily block, the eight links under both columns; at 390 the DOM and top-to-bottom order balance → limit → quick entry →
  links in one column. #163 is not repeated here: the return to the same row, focus and scroll position is asserted by
  `wallets-layout.spec.ts` (`expectReturnToRow`). #164: the four summary values by rects — one row at 1440, 2×2 or one column at 768 and
  390 (the issue allows either); the currency control of the overview switches USD → EUR (request, URL, the four values =
  `GET /reporting/financial-plan` in EUR); a planned expense of 999 999 999 999 USD at the end of the month gives «Кассовый
  разрыв» and «Свободные уходят в минус» with the details collapsed — each with its text label in the accessibility tree
  (`ariaSnapshot`) and a date, negative values with the sign in the text; a JPY wallet (needs the rates stub) gives the note
  «не учтено 50 000 JPY — нет курса JPY → USD» in every theme. Measurements go to `E2E_LAYOUT_DIR` (default
  `e2e/screenshots/issue165`) `/gaps/*.json`. Serial; cleans up (planned transactions finished, wallets deleted, the previous
  primary wallet restored). ~4 min.
- `layout-state-no-primary.spec.ts`, `layout-state-empty.spec.ts`, `layout-state-missing-rate.spec.ts` — issue #165, the states
  the filled matrix does not cover, **in every CI run** (not opt-in). Each: «Главная», «Кошельки», «Финансовый план» × every
  released theme of `themes.json` × 1440/768/390 × 900 = 72 combinations (216 in all), opened the same way as the matrix (size,
  theme, route directly; theme, fonts and the state awaited, a loading placeholder fails), the same measurements (horizontal page
  scroll, clipped amounts, amounts outside the viewport, overlaps of the key blocks, actions under the fixed bottom bar); the last
  test of each file checks 72 unique combinations, writes `manifest.json` and fails on any deviation, listed by id. First screens
  and `<id>.json` go to `E2E_LAYOUT_DIR` (default `e2e/screenshots/issue165`) `/states/<state>/` — in CI that is inside the
  uploaded `playwright-report-shard-N` artifact. Not serial: a failing theme does not hide the others.
  (1) `no-primary`: the real wallets with `isPrimary: false` and every `GET /reporting/**` answered as the server answers without
  a primary wallet (404 «Основной кошелёк не найден.») — a shard's database has a primary wallet with history, which cannot be
  deleted; «Главная» shows «Назначьте основной кошелёк» and no daily block (quick entry stays), «Кошельки» the rows and «Сводка
  появится после назначения основного кошелька», «Финансовый план» the alert with the server's reason and no summary values.
  (2) `empty`: `GET /wallets` is the real answer with an empty page, reports 404 as above; «Создайте первый кошелёк» without quick
  entry, «Кошельков пока нет» without rows and panel, the plan's alert. (3) `missing-rate`: real data, nothing intercepted — a
  wallet of 50 000 JPY (the stub lists JPY without a rate) next to the primary wallet: «Главная» — «Счета без курса не учтены»,
  «Кошельки» — «Сумма неполная: без курса не учтены — <wallet>» and the row in JPY, «Финансовый план» — «Нет курса JPY → …» with
  the four summary values; needs `E2E_RATES_STUB_URL` (skipped locally without it, fails in CI); the wallets it made are deleted.
  Menus and drag-and-drop of the wallet rows are covered by `wallet-card-menu.spec.ts`, `context-menus.spec.ts` and
  `wallet-drag-transfer.spec.ts`, not repeated here. ~1 min per file.
- `wallet-reserves.spec.ts` — issue #161, the control examples of ADR-0032 §5 through the UI, against the rates stub (see above; the
  file runs serially; works with either EUR or USD as the primary currency). (1) USD 1000, a reserve of 300 EUR with «Счёт» left at
  «Весь кошелёк» (the default with one account): coverage 330 USD, «Свободно» 670 USD at 1.10 and 655 USD at 1.15; the nominal
  300 EUR, the position id and the fund audit are unchanged. (2) USD 1000 + EUR 500 (account added through the API), «Весь
  кошелёк» 700 EUR: coverage 500 EUR + 220 USD, free 780; an addressed 100 EUR on the EUR account (whose free is 0 — the general
  coverage moves) gives 400 EUR + 330 USD, free 670, account rows EUR 500 / USD 330; «Снять резерв» by position releases the
  addressed one (`allocationId`), back to 500 EUR + 220 USD, free 780. (3) USD 340, 300 EUR: a fund expense of 110 USD releases
  100 EUR; after 1.10 → 1.15 the deletion of the expense restores exactly 100 EUR (nominal 300), «Свободно» −5 USD and «Дефицит
  обеспечения» 5 USD (`generalDeficit` 5); a second deletion changes nothing. Every wallet figure is reconciled with
  `GET /reporting/free-funds`. The fund card's reserve position (`app-reserve-positions`, the same in every theme) is checked
  too: nominal 300 EUR, «Покрыто» 330 USD at 1.10 and 345 USD at 1.15, the fund detail, «Не хватает» in (3). (4) A fund in JPY
  (listed by the stub without a rate): «Нет курса EUR → JPY 300 EUR», no equivalent and no zero, the fund total leaves the
  position out (`missingRateCurrencyIds` = [EUR]); the coverage in USD follows the rate. (5) A fund in GBP (rate 1.25): the
  equivalent 264 GBP at 1.10 and 276 GBP at 1.15, nothing missing. In (4) and (5) the wallet panel of «Кошельки» (#163) shows
  the position with exactly the fund card's «term amount» pairs (one source: the same allocation through `app-reserve-positions`)
  — «Нет курса» for JPY, «Эквивалент» for GBP. Rates: `setEurUsdRate` sets EUR → USD at the stub, waits for a
  barrier (a throw-away wallet signals a background refresh; the background passes run one after another and each starts with
  `GET /v2/currencies`, so once the stub has served it after the change, no pass that read the previous rate can still write),
  then enters the same rate by hand (`PUT /exchange-rates/manual`, latest and of today). Every later refresh writes the same
  value — no retries, no waiting for quiet. The stub is reset after the file. Closes its funds at the end. One `login()` per
  scenario.
- `legacy-addressed-reserve.spec.ts` — issue #161, «проверить существующий адресный резерв после миграции» on the legacy stand
  (see «Legacy addressed reserve after the migration»; skipped without `E2E_LEGACY_RESERVE_FILE`). (1) After the migration the
  fund has both positions: 250 USD on the USD account (it got an id) and 40 EUR on the EUR account (its legacy id kept); the fund
  card shows the nominal, the label «<wallet> · USD» / «<wallet> · EUR» (the addressed account), no equivalent for the USD one and
  the equivalent 43.2 USD of the EUR one (rates stub 1.08), as `GET /funds/{id}`. (2) «Снять резерв» → «<wallet> · EUR · EUR» 15
  sends `{allocationId, amount}` of the EUR position; it becomes 25 EUR with the same id, the USD position stays 250 USD, the card
  shows both. Runs serially, one `login()` per test.
- `financial-plan.spec.ts` — R4/#114 (issues #80/#114, ADR-0020 §5, ADR-0024): the saved financial plan on the real API.
  Frees the business date's month of other open plans (`archiveOpenPlansOverlapping`), creates a plan for it in the
  daily-limit currency through «Новый план» — it is «Открыт» at once, without «Активировать»/«Утвердить»; a second plan over
  the same month is refused (409) with «Пересекается с планом «…»» in the dialog; adds an everyday assignment on a test
  expense type in «Редактор»; the main page shows the plan line (`data-metric="assigned-budget"`) with the server's status
  and links to the plan; «История изменений» lists «1 · Создан» and opens «2 · Шаблон»; then the plan page and the list in
  every theme at 1440 and 390 px without horizontal overflow. Archives and deletes the plans of this test at the start and
  the end. One `login()`.
- `financial-plan-cabinet.spec.ts` — R5 (issue #81, ADR-0020 §5–§6, ADR-0025): the annual cabinet of a saved plan. Through
  the API a one-off planned income of 6000 on the 5th of the next month and a plan of the business date's month and the next
  one in the daily-limit currency; in «Редактор» links the income to the template, adds an everyday assignment of 4600 (next
  month: 1400 unallocated by `GET …/matrix`), overrides next month's assignment to 5000 (1000) and returns it with «Как в
  шаблоне»; «Матрица» cells (unallocated, free) equal the API, the drill-down lists the income's scheduled date; the open
  plan applies at once (#114): the reconciliation block is `Comparable` with «Совпадает» and equals `GET
  /reporting/daily-finance` (freeEnd, availableToMonthEnd); no «Утвердить» and no baseline select; the matrix with the
  drill-down and the editor in every theme at 1440 and 390 px without horizontal overflow; «В архив» (mainPage `Archived`)
  returns daily-finance and the default `GET /reporting/financial-plan` to the numbers before the plan. Frees both months
  of other open plans first; removes its plans and the planned income at the end. Needs a primary wallet. One `login()`.
- `financial-plan-editor.spec.ts` — issue #116 (S5, ADR-0025 §4–§5а, review S5 №1/№5/№6/№7/№13): the editor and «План/факт» of
  a saved plan with a controllable business date (`setBusinessNow`, see «Controllable business date» above; the file runs
  serially). а) 2026-12-20: «Новый план» 2027 opens the editor (`?tab=editor`); «+ Доход» creates the salary 5000 with the
  planned transaction form and adds it in a second command — the add answers 409 (the header shows `error`, not «Сохранение…»),
  then times out (`page.route`), «Повторить добавление» re-sends only the add (one `POST /planned-transactions`); rent 750, a
  loan 500/month and a goal fund are linked (#139: a fund link has no planned amount of its own); «+ Лимит» Продукты 400 and
  Развлечения 200 → January 1850 / 3150 (KPI = `GET …/matrix`); June Продукты 500 — the template column stays 400, the other 11
  months 400 without `hasOverride`; a June-only trip 800 → 2750 / 2250, «Вернуть к шаблону» → 2650 / 2350, «Исключить в месяце»
  → 2450 / 2550; a plan over March–April 2027
  answers 409 with the name, the months and a link. б) 2027-06-15: an expense Продукты 130 through the operation form of the app
  (dated today) and a taxi expense of a type not in the plan («Вне плана») → June «Факт на сегодня» without a baseline; July
  (future) — deviation «—» «будущий месяц», forecast 400; May (closed) — lock and read-only cells in the editor, the fund
  link without a planned amount and without a fact (#139). в) June Продукты → 450 through the cell: the deviation is recomputed (UI = API),
  the previous history record has 400 (API and «История изменений»), a reload keeps mode, month and value. г) The answer of a
  create is lost (`route.fetch()`, then `abort('timedout')`): the record is found in «Связать» and linked, one POST. д) Another
  plan (2028) is opened while the add is held: it has no link, the record exists. е) A category limit (#143) with a June budget of 100 (through
  the API): linked with the plan's own 300 — every month plans 300; the June cell → 250 only in June, the budget stays 100
  (`GET /budgets/{id}`); July (no budget) is edited the same way; «Вернуть к шаблону» puts June back to 300. ж) `?tab=matrix` → «План/факт», `?revision=N` → the history with the record N. Screenshots
  into `E2E_SCREENSHOTS_DIR` (default `e2e/screenshots/issue116`): `<theme>_<width>_<editor|plan-fact>.png` for every theme at
  1440 and 390 px (no page overflow); `drawer-create`, `drawer-link`, `cell` — every theme at 1440, the first two themes at 390;
  `closed-month`, `history` — the first three themes at 1440. Removes everything it created and resets the clock.
- `main-planning-scope.spec.ts` — release blocker #99: with an archived wallet «в общей сумме» (700, deleted at the end),
  `daily-finance.freeEnd` equals `financial-plan?scope=SpendableIncluded`, the legacy request without `scope` is
  IncludedInTotal (+700); `/planning` asks for `scope=SpendableIncluded` («Доступные счета» pressed) and shows the main
  page freeEnd; `/planning?scope=IncludedInTotal` keeps the scope after a reload.
- `financial-plan-switching.spec.ts` — release blocker #100: the cabinet of a saved plan follows the route. Two plans through
  the API — A of the business date's month, B of the next one (#114: one open plan per month and scope); on back to A /
  forward to B the GET of A is held back 2.5 s (`page.route`), B answers first — only B is shown; `?tab=revisions`
  («История изменений») survives a reload; the editor's template command goes to B; 105 expense categories are all offered in
  «Источник» (more than a page of 100), the linked 105th keeps its name after a reload; a 503 of the categories shows
  `[data-sources-error]` with «Повторить» (not «Источник недоступен»), the retry restores the name; the editor and the source
  dialog in every theme at 1440 and 390 px without horizontal overflow. Plans and categories are removed at the end.
- `planning.spec.ts` — «Планирование» (ADR-0017 §11, §13, P4): a USD wallet of 1000, through the API a planned income
  300 and a planned expense 100 today and a budget limit 500 on the expense's category; every page narrowed to the
  wallet (`scope=Wallets`) and USD. Обзор — «Запланировано» 300/100, «Осталось» доходов/расходов, «На конец периода»
  1200; the matrix rows of both types; the calendar cell sums and arrow-key focus in the grid; executing the expense from
  the day panel («Действия» → «Исполнить…» → «Создать операцию») updates the cell and the Обзор (исполнено 100, осталось
  0); `/forecast` and `/analytics/forecast?months=3` redirect to `/planning`; «Бюджеты» shows «осталось 400 USD · в
  день 400 / days left» (owner's rule). Deletes the operation, plans, limit and category at the end. One `login()`.
- `transfers.spec.ts` — create a same-currency transfer, Escape with unsaved input, soft delete/restore of a past-dated
  transfer, one row «A → B» in «Операции»; issue #120 (optional fee, charged on top of the transfer amount — owner's decision of
  2026-12-16): a fixed fee of 2 EUR on a transfer of 100 (−102 / +100 balances, `fee` in the request, the note in the list,
  «Сумма перевода / Комиссия / Списано / Зачислено» in the details, one row with the note in «Операции» of the target
  wallet, delete/restore) and, from the wallet card menu «Перевод», a 2.5 % fee on 99.99 with the exact
  2.49975 / 102.48975 in the summary, «Сумма / %» clearing the value and the fee turned off leaving no `fee` in the request.
- `multi-currency.spec.ts` — stage 2, multi-currency wallets (ADR-0012): «Добавить счёт» in the wallet detail; the owner
  example 100 EUR + 100 USD with an expense of −150 EUR — the «Списание по счетам» preview (−100 EUR from the EUR account,
  50 EUR covered from USD), the edited rate of the USD part (1.2 → −60 USD) and the resulting balances 0 EUR / 40 USD; an
  expense in a currency the wallet has no account in creates the account (М9); a transfer EUR → USD with the target amount
  prefilled by the rate and then edited («Ваш курс»; with a local Frankfurter stub the EUR → USD rate must not be exactly
  1.1, otherwise the edited 11 USD equals the prefill); a conversion with a fixed fee (issue #120: 1 EUR on top of 10 EUR —
  «Спишется 11 EUR», the prefill unchanged by the fee, «Курс конвертации» and «С учётом комиссии», the rounded prefill
  stored with `isManualRate = false`, `transferAmount` 10 / `amount` 11); the display currency changed to USD shows the balance converted at
  `GET /exchange-rates/rate`; an account with operations is archived and a new operation in its currency returns it
  (К10 «Б», М18); an account without operations is deleted (М16). The assertions do not depend on the rate value; the
  scenarios wait for the needed pair (`ensureRate`: a new account currency triggers a rates refresh — network required).
  One `login()`.
- `spending-plans.spec.ts` — issue #67 «Планы расходов» (ADR-0019): a USD wallet, a plan of 1000 USD for 20 days created
  through the form (start five days ago, the wallet checked), expenses 30, 65, 45, 60, 20 on the first five days through the
  API; the detail shows the ADR oracle (spent 220, remaining 780, daily limit 50, dynamic 52, 52 a day on average from today,
  deviation +30) and 20 table rows; the plan is in the list and the Обзор widget; deleted with confirmation. One `login()`.
- `plan-links.spec.ts` — R1b (issue #83, ADR-0020 §2/§8): through the API a wallet in an active currency (EUR is
  activated on an empty stand — it must be in the available list), an expense type, a creditor and a loan; the plan detail
  («Связи») links a monthly planned expense to the loan as «Это платёж кредита» (the server then refuses the plan's own
  execution, 409); the loan form («Изменить условия») sets «Кошелёк платежей» and «Тип расхода»; the category editor marks
  a category «Обязательная категория» (badge in the list); at 390 px «Бюджеты в прогнозе» of the current month shows the
  overlap of the EUR and USD budgets, an explicit choice is saved and reset back to all budgets (limits removed at the end).
  One `login()` per test.
- `wallet-card-menu.spec.ts` — the «···» menu of a wallet row: mouse and keyboard open it, Escape and an outside click close it,
  focus returns to the trigger, «Изменить»/«Удалить» hand over to the form/dialog, only one menu at a time. The compact rows
  of #163 stand one under another, so an open popover can cover the neighbouring trigger: the scenario opens first the menu
  whose popover leaves the other trigger free and, if both cover (a short viewport), opens the second from the keyboard.
- `wallet-drag-transfer.spec.ts` — issue #128 / UC-16: a wallet card dragged onto another opens the shared «Новый перевод» form with both wallets, with real input in every theme of the registry — mouse (`page.mouse` down → steps → up) at 1440 px and touch (CDP `Input.dispatchTouchEvent`, `hasTouch`, 390 px: long press + move); cancel sends no `POST /transfers`, saving USD → RUB sends exactly one; drop on itself / outside the cards / Escape open nothing, click opens the wallet, right click and a long press without a move open the menu, a swipe scrolls (on a fresh database the compact rows of #163 fit 390 × 844, so that scenario adds rows after the seed until the page scrolls ≥ 400 px below it), an archived card does not drag, a theme switch during a drag leaves no ghost (the switch goes through the dev-server `ng` debug API, so the spec needs `ng serve`). Seeds three active wallets (EUR, USD, RUB, `displayOrder` below every earlier run) and an archived one through the API and removes (or, with history, archives) them afterwards. One form login per worker (20 scenarios).
- `context-menus.spec.ts` — issue #65: the wallet context menu (right click → the six actions in order with a separator,
  Escape, «Добавить доход» opens the form with the wallet, «История» opens `/operations?walletId=`, the menu stays inside a
  390 px screen without page overflow; the same menu on the wallet detail header and on a row of the Dashboard block «Кошельки»); the calendar day menu (a past day → «Добавить трату» opens the form on that date,
  a future day — items disabled with «Нельзя добавить операцию на будущую дату»); the «Анимации» switch (Вкл. by default,
  Выкл. survives a reload and a theme change, no ambient layer).
- `operation-type-icons.spec.ts` — issue #108: the icon picker of the operation type editor. Choose «Пиво» by a Russian
  search, save, the row and the button keep it after a reload and a theme switch, «Недавние» shows it; an English search
  («chicken») then «Отменить» keeps the saved icon; «Без иконки» clears it; a first-version key (`food`, with a colour) and
  an unknown key survive a rename; at 390 px a keyboard choice (type, ↓, Enter) without page overflow. Types created
  through the API with a run suffix.
- `navigation.spec.ts` — R6 (issue #82, ADR-0020 §6): the sidebar groups «Повседневное», «Управление», «Стратегия» (role
  `group` with the group name) and «Настройки»; exactly one current item on every URL (`/planning/budgets` is «Бюджеты и
  планы расходов», not «Финансовый план»); the tabs of «Бюджеты и планы расходов» and «Цели и обязательства» over the old
  URLs; back/forward between the two sections that share `/planning` and a reload keep the page and the current item; old
  URLs with query and `:id` deep links (`/budgets`, `/debts?debtId`, `/loans`, `/forecast?months`, `/planning?planId`,
  `/free-funds`, …) land on the same pages; the audit «Открыть запись» of a fund opens `/funds?fundId=`; at 390 px the bottom
  bar (Главная, Операции, Кошельки, План) and «Ещё» reach the grouped sections without horizontal overflow. Creates and closes
  one USD fund. One `login()`.
- `full-scenario.spec.ts` — R6 end-to-end scenario (ADR-0020 §8): a new USD wallet made primary for the test; income 2000
  (API) → expense 40 from the main page's quick form (no plan) → the main page shows `GET /reporting/daily-finance` (daily
  limit, spending, month end, available) → goal and debt funds with reserves 300 and 100 (free −400, money unchanged) → a
  planned rent 200 today (month end −200) and an open (#114: applies at once) 12-month financial plan whose matrix reconciles with the main page
  («Совпадает») → executing the rent: spent today +200, month end unchanged (no double counting) → deleting the operation
  returns every number. Each step is checked as a delta to the previous one. Restores the previous primary wallet and
  removes its data at the end; archives other open plans over its 12 months first. USD only, no exchange rates. One `login()`.
- `themes.spec.ts` — UI v3 themes (ADR-0015): one test per theme of `src/app/themes/themes.json` (unreleased ones through
  `lw.theme.preview = '1'`). Every main route (Главная, Свободные средства, Кошельки, Операции, Переводы, Финансовый план с вкладками,
  Бюджеты, Планы расходов, Кредиты, Фонды, вкладки Аналитики и Настроек) at 1440 and 390 px: `data-theme-ready` of the theme,
  the page `<h1>` (a theme renderer may add a suffix), no horizontal overflow; shell navigation (desktop links, the mobile
  bottom bar and «Ещё»); a theme switch from the menu keeps the URL with its query; a theme switch with the «Новая
  операция» form open keeps it modal with its draft and the query; no console errors. Read-only, one `login()` per worker;
  about 10 s per theme. «Настройки → Часовой пояс» (`/settings/time-zone`) is one of the routes.
- `business-date.spec.ts` — the business date (ADR-0020 §1, R0 #84), browser zone emulated as `Europe/Belgrade`:
  «Настройки → Часовой пояс» shows the stored zone and «Сегодня: дд.мм.гггг» of that zone (and «UTC — установлен по
  умолчанию» while the database still has the migration default), opening the page saves nothing, a zone picked in the
  list (`Asia/Tokyo`) is saved with «Сохранить» and survives a reload, «Использовать Europe/Belgrade» saves the browser
  zone by an explicit click; `GET /settings` agrees. Changes the shared singleton setting and restores the original zone
  in `finally` (the `timeZoneIsDefault` flag stays `false` afterwards — it cannot be reset through the API). One `login()`.
- `responsive-visual.spec.ts` — not a pass/fail suite; captures the Wallets
  screen at 360/768/1440px and at 200% zoom with a long Russian wallet name
  and a large amount, for manual visual review (screenshots saved under
  `e2e/screenshots/manual-review/`, gitignored — see docs/PROGRESS.md for the
  reviewed set from this audit).

## Known limitations

- `document.documentElement.style.zoom` approximates browser page-zoom; it is
  not a pixel-identical reproduction of a real Ctrl/Cmd+Plus zoom (which
  Playwright cannot drive without a raw CDP session), but it exercises the
  same CSS (`clamp()`/container queries/`rem`) a real zoom would.
- Tests share one backend/database (`fullyParallel: false`, one worker) —
  each wallet name includes `Date.now()` so scenarios don't collide with
  leftover data from a previous run against the same database.
