# ADR-0034: Интеграционный доступ к API — этап 1, только чтение

## Статус

Принято (2027-01-01), issue #167 (редакция «этап 1 — только чтение»). Запись через интеграцию — отложенный issue #168: write-учётных данных, write-scope и write-политики на этом этапе нет.

Дополняет [high-level-architecture.md](../high-level-architecture.md) §8 (аутентификация). Заменяет утверждение §8 «валидный токен даёт полный доступ» — теперь так только для JWT владельца. Согласовано с #166 (вход через Google): JWT владельца — отдельная схема `OwnerJwt`, имена схем — `Auth/AuthSchemes.cs`.

## Контекст

Приватному ChatGPT Plugin (#169) нужен машинный доступ на чтение к однопользовательскому Wallet. До решения группа `/api/v1` требовала лишь `RequireAuthorization()` — любой валидный bearer получал всё, включая запись и `POST /maintenance/prod-copy`. Выдавать интеграции пароль или JWT владельца нельзя; новые пользователи, роли, таблицы токенов, UI управления и отдельный модуль не вводятся; бизнес-логика и расчёты не дублируются.

## Решение

### 1. Учётные данные интеграции

- Техническая идентичность (например, `WalletChatGPT`), не пользователь. Токен — `lwi_<clientId>_<secret>` (`clientId` — `[A-Za-z0-9-]{1,64}`, секрет — 32 случайных байта base64url).
- Только конфигурация окружения (Railway variables), без БД и миграций: `Integrations:Enabled` (по умолчанию `false`), `Integrations:Clients:<n>:{Id, Name, SecretSha256, ExpiresAt, Enabled}`, `Integrations:RateLimit:{PermitLimit, WindowSeconds}` (по умолчанию 60 за 60 с). Хранится только SHA-256 секрета; сравнение — `CryptographicOperations.FixedTimeEquals` (для неизвестного id — с фиктивным хешем).
- Проверка: глобальный выключатель → формат → ровно один клиент с id → секрет → `Enabled` клиента → обязательный `ExpiresAt` (истёк по системным часам **или** по часам приложения — сдвиг часов e2e не «оживляет» токен).
- Любые учётные данные — только чтение: principal получает `sub=integration:<Id>`, `lw_integration_id`, `lw_integration_name` и единственный `scope=wallet.read`; субъекта владельца он не несёт никогда. Staging и production — разные клиенты и секреты.

### 2. Схемы и политика

- Схема по умолчанию `Bearer` — policy scheme: `Authorization: Bearer lwi_…` → `Integration`, иначе → `OwnerJwt` (прежний JwtBearer, поведение не изменилось).
- Группа `/api/v1` — политика `WalletApi` (она же `DefaultPolicy`, поэтому «голый» `RequireAuthorization()` тоже её применяет). По умолчанию она owner-only: владелец (идентичность `OwnerJwt` с `sub=lupex-wallet-user`) — любой маршрут, как раньше; интеграция — только если имя эндпоинта (`WithName` = `operationId`) есть в `Auth/Integration/IntegrationAllowlist.cs`, метод запроса совпадает и есть scope `wallet.read`; дополнительно в runtime сверяется шаблон маршрута эндпоинта с маршрутом allowlist (без ограничений параметров и завершающего `/`) — повторное использование имени на другом маршруте ничего не открывает. Всё остальное — `403` до обработчика, без побочных эффектов.
- Новый или непомеченный эндпоинт (без имени или не в allowlist) доступен только владельцу. `IntegrationRequestMiddleware` дополнительно отвечает интеграции `403` на любой эндпоинт вне allowlist, в том числе анонимный (`/api/v1/auth/*`), — интеграция не может получить JWT/права владельца через auth. Публичные auth-эндпоинты для остальных запросов сохраняют прежние проверки.
- Согласование с #166 (ADR-0033): единая проверка владельца `OwnerPrincipal.IsOwner` — идентичность схемы `OwnerJwt` с `sub=lupex-wallet-user`, не интеграция (её используют `WalletApi`, политика `Owner` и проверка `amr`/GoogleOnly в `OnTokenValidated`). Политика `Owner` на `/auth/google/identify/*` работает через схему по умолчанию, поэтому интеграция получает `403`, а не `401`; анонимные `/auth/login`, `/auth/config`, `/auth/google/start|callback|exchange` для аутентифицированной интеграции — тоже `403` (`IntegrationRequestMiddleware`). Через Google-вход интеграция JWT владельца не получает.
- Используются существующие маршруты, DTO и MediatR-обработчики: интеграция получает тот же JSON, что и владелец. Зеркального API `/integrations/*`, прокси и экспорта нет.

### 3. Allowlist (согласован с #169)

Только GET; никаких мутаций, auth, настроек, аудита, курсов, `maintenance/prod-copy`, часов e2e. Дублируется в `docs/api/openapi.yaml`: у каждой из 35 операций `x-integration-scope: wallet.read`, `security` — `BearerAuth` или `IntegrationBearer`, ответы `403`/`429` (глобальный `security` — только `BearerAuth`); тест `IntegrationAllowlistTests` сверяет.

| operationId | Метод и маршрут (`/api/v1`) | Ограничения для интеграции |
|---|---|---|
| `listWallets` | GET `/wallets` | limit ≤ 100 |
| `getWallet` | GET `/wallets/{walletId}` (счета — `accounts[]`) | — |
| `getWalletBalance` | GET `/wallets/{walletId}/balance` | — |
| `listWalletBalanceHistory` | GET `/wallets/{walletId}/balance-history` | from..to ≤ 366 дней, limit ≤ 100 |
| `listWalletDisplayBalanceHistory` | GET `/wallets/{walletId}/display-balance-history` | from..to ≤ 366 дней, limit ≤ 100 |
| `listOperations` | GET `/operations` | dateFrom и dateTo обязательны, ≤ 366 дней; search ≤ 100; limit ≤ 100 |
| `getOperation` | GET `/operations/{operationId}` | — |
| `listTransfers` | GET `/transfers` | limit ≤ 100 |
| `getTransfer` | GET `/transfers/{transferId}` | — |
| `listCurrencies` | GET `/currencies` | limit ≤ 100 |
| `listOperationTypes` | GET `/operation-types` | limit ≤ 100 |
| `getOperationTypeTree` | GET `/operation-types/tree` | — |
| `getTotalAmount` | GET `/reporting/total-amount` | — |
| `getFreeFunds` | GET `/reporting/free-funds` | — |
| `getDailyFinance` | GET `/reporting/daily-finance` | — |
| `getReportingDebtsSummary` | GET `/reporting/debts-summary` | — |
| `getFinancialPlan` | GET `/reporting/financial-plan` | период ≤ 366 дней (проверка обработчика); walletIds ≤ 20 |
| `getCashFlowForecast` | GET `/reporting/cash-flow-forecast` | months ∈ {1,3,6,12} (обработчик) |
| `getSpendingPlansSummary` | GET `/reporting/spending-plans` | — |
| `getSpendingPlanPacing` | GET `/reporting/spending-plans/{id}` | — |
| `listSavedFinancialPlans` | GET `/financial-plans` | — |
| `getSavedFinancialPlan` | GET `/financial-plans/{id}` | — |
| `getFinancialPlanMatrix` | GET `/reporting/financial-plans/{id}/matrix` | — |
| `getFinancialPlanRollingForecast` | GET `/reporting/financial-plans/{id}/rolling-forecast` | — |
| `listFunds` | GET `/funds` | limit ≤ 100 |
| `getFund` | GET `/funds/{fundId}` | — |
| `listWalletReservations` | GET `/funds/wallet-reservations` | — |
| `getWalletReservation` | GET `/funds/wallet-reservations/{walletId}` | — |
| `listLoans` | GET `/loans` | limit ≤ 100 |
| `getLoan` | GET `/loans/{id}` (график и платежи) | — |
| `listBudgets` | GET `/budgets` | limit ≤ 100 |
| `getBudget` | GET `/budgets/{id}` | — |
| `getBudgetExecution` | GET `/budgets/{id}/execution` | — |
| `listExpenseCategories` | GET `/expense-categories` | limit ≤ 100 |
| `getExpenseCategory` | GET `/expense-categories/{id}` | — |

Инструменты #169 → операции: финансовая позиция (общая сумма / свободный остаток) — `getTotalAmount`, `getFreeFunds`; дневной лимит — `getDailyFinance`; кошельки и счета — `listWallets`, `getWallet`, `getWalletBalance`, история балансов; операции за период с фильтрами и пагинацией — `listOperations`, `getOperation`, переводы; типы операций и валюты — `listOperationTypes`, `getOperationTypeTree`, `listCurrencies`; бюджеты и исполнение — `listBudgets`, `getBudget`, `getBudgetExecution`, `listExpenseCategories`; план и прогноз — `getFinancialPlan`, `getCashFlowForecast`, сохранённые планы, матрица, rolling forecast, планы расходов; долги — `listLoans`, `getLoan`, `getReportingDebtsSummary`; фонды и резервы — `listFunds`, `getFund`, `listWalletReservations`, `getWalletReservation`.

Allowlist ссылается на operationId, а не на DTO: после #156–#161 (ADR-0032) те же операции отдают актуальные контракты.

Эталонное сопоставление инструментов адаптера #169 (проверка связи и четыре обязательных чтения: остаток, дневной лимит, расходы за период, план) хранится в `docs/integrations/chatgpt-site/tool-mapping.json`. Это единственный источник для сверки Site владельца, инструкция — `docs/integrations/chatgpt-site/verify.md`. Unit-тест `ChatGptSiteToolMappingTests` падает, если инструмент ссылается на operationId вне allowlist, меняет метод или маршрут либо отдаёт вычисленное поле вместо JSON Pointer. Интеграционный `ChatGptSiteAdapterMappingTests` исполняет сопоставление синтетическим клиентом `lwi_`. Расходы за период берутся из `getFinancialPlan` (`totals.actual.expenseHistorical`), а не суммой `listOperations`.

### 4. Ограничения, ошибки, журнал

- **Только для интеграции** (`IntegrationRequestGuards`): `limit` 1–100, `cursor` ≤ 512, `search` ≤ 100, `walletIds` ≤ 20, строка запроса ≤ 2048, периоды из таблицы ≤ 366 дней → иначе `400` (`https://lupexwallet/errors/integration-request-limit`). Даты периода разбираются так же, как binder маршрута (`DateOnly.TryParse`, InvariantCulture): повторённый или неразбираемый параметр периода — тоже `400`, поэтому другой формат даты не обходит ограничение. Прочие неразбираемые значения остаются маршруту — тот же `400`, что у владельца.
- **Коды:** `401` — нет/неверные/отозванные/просроченные/чужого окружения учётные данные или интеграции выключены (тело без причины и токена, `WWW-Authenticate: Bearer error="invalid_token"`); `403` — вне allowlist; `429` — лимит частоты (`Retry-After`).
- **Лимит частоты:** фиксированное окно на `lw_integration_id`; владелец и анонимные запросы глобально не ограничиваются (лимит `/auth/login` прежний). `UseRateLimiter` перенесён после `UseAuthentication`.
- **Журнал доступа** (технический, не аудит и не финансовая операция; отклонённые `401`-попытки `lwi_…` — уровень Debug, чтобы невалидные токены не засоряли журнал, метрика их считает): id и имя интеграции, operationId, метод, шаблон маршрута, статус, длительность, correlation id (`X-Correlation-Id` = `traceId` problem details), для `401` — причина. Токен, строка запроса, значения пути и тело не пишутся. Метрика `lupexwallet.integration.requests`.
- **Аудит не меняется:** `AuditActorAccessor`, схема `audit` и UI аудита не затронуты; чтения аудит не пишут.
- HTTPS — как у всего API; CORS не расширяется (вызовы server-to-server).

### 5. Жизненный цикл (оператор, без UI)

Выпуск — `node backend/scripts/new-integration-credential.mjs <clientId> [index] [expiresAt]` (токен показывается один раз) или openssl; включение — переменные `Integrations__*` на стенде; отзыв — `Integrations__Clients__<n>__Enabled=false` или `Integrations__Enabled=false`; ротация — новый `SecretSha256` (без простоя — второй клиент с другим id). Подробно — `backend/README.md`.

## Последствия

- Владелец работает как раньше; интеграции закрыто всё, что явно не перечислено. Расширение среза — осознанное изменение allowlist + `openapi.yaml` + тест + этот ADR.
- Учётные данные не в БД → не копируются `prod-copy` (ADR-0016), миграций нет.
- Лимит частоты в памяти процесса (один экземпляр backend, ADR-0001 §8).

## Этап 2 (отложен, #168)

Запись через интеграцию (черновики, подтверждение владельца, идемпотентность, аудит с актором `Integration`) — только в #168 отдельным решением. На этапе 1 ничего для записи не подготавливается.

## Отклонённые варианты

- **JWT/пароль владельца для интеграции** — нет отзыва и разграничения.
- **Зеркальный `/api/v1/integrations/*`** — дублирование маршрутов и маппинга, риск расхождения JSON; allowlist на существующих маршрутах даёт эквивалентную изоляцию.
- **Таблица токенов / UI управления** — миграции, prod-copy, похоже на управление пользователями; запрещено issue.
- **Разрешить все GET** — GET не означает безопасность (настройки, аудит, служебные маршруты).

## Связанные материалы

Issues #166, #167, #168 (отложен), #169; [high-level-architecture.md](../high-level-architecture.md) §8; [ADR-0016](./0016-prod-copy-to-staging.md); [ADR-0008](./0008-deployment.md); `docs/api/api-design.md` («Интеграционный доступ»); `docs/api/openapi.yaml` (`IntegrationBearer`, `x-integration-scope`); `backend/README.md`; `docs/integrations/chatgpt-site/` (сопоставление инструментов #169 и инструкция сверки).
