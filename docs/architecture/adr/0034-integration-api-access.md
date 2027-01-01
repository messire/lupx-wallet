# ADR-0034: Интеграционный доступ к API (машинные учётные данные, scopes, allowlist)

## Статус

Принято (2027-01-01), issue #167. Реализовано: чтение (scope `wallet.read`). Запись (`wallet.write`) — только через черновики и подтверждение владельца, issue #168; до его приёмки scope `wallet.write` не даёт ни одной операции.

Дополняет [high-level-architecture.md](../high-level-architecture.md) §8 (аутентификация) и [ADR-0006](./0006-audit.md) (актор аудита). Согласовано с #166 (вход через Google): JWT владельца остаётся отдельной схемой `OwnerJwt`.

## Контекст

Приватному ChatGPT Plugin (#169) нужен машинный доступ к однопользовательскому Wallet. До решения `Program.cs` регистрировал единственную схему JwtBearer, группа `/api/v1` требовала лишь `RequireAuthorization()`, JWT выдавался с `sub=lupex-wallet-user` без разграничений — любой валидный bearer получал всю запись и даже `POST /maintenance/prod-copy` на staging. Выдать интеграции JWT владельца или пароль запрещено. Аудит различал только `User` и `System`.

Ограничения владельца: приложение остаётся однопользовательским (без регистрации, пользователей, ролей, ASP.NET Identity); бизнес-логика и расчёты не дублируются; интеграция не получает полного доступа; отзыв, разграничение полномочий, аудит; секреты не хранятся в репозитории.

## Решение

### 1. Интеграция — техническая идентичность, не пользователь

Учётные данные интеграции (например, `WalletChatGPT`) — это источник запросов с собственным идентификатором и scopes. Сущности «пользователь», регистрации, ролей и UI управления пользователями нет. Владелец по-прежнему один — principal схемы `OwnerJwt`.

### 2. Схемы аутентификации и учётные данные

- Схема по умолчанию `Bearer` — policy scheme. `ForwardDefaultSelector`: заголовок `Authorization: Bearer lwi_…` → схема `Integration`, иначе → `OwnerJwt` (прежний JwtBearer с проверкой срока по двум часам, ADR-0017 §2). Имена — `Auth/AuthSchemes.cs`.
- Токен — непрозрачная строка `lwi_<clientId>_<secret>`: `clientId` — `[A-Za-z0-9-]{1,64}`, `secret` — не меньше 32 случайных байт в base64url.
- Хранение — только конфигурация окружения (Railway variables / secret manager), без таблицы и миграции: `Integrations:Enabled` (по умолчанию `false`), `Integrations:Clients:<n>:{Id, Name, SecretSha256, Scopes[], ExpiresAt, Enabled}`, `Integrations:RateLimit:{PermitLimit, WindowSeconds}` (по умолчанию 60 за 60 с). Хранится только SHA-256 секрета (hex); секрет высокой энтропии, поэтому медленный KDF не нужен. Сравнение — `CryptographicOperations.FixedTimeEquals`; для неизвестного id сравнение с фиктивным хешем тоже выполняется.
- Проверка: глобальный выключатель → формат → ровно один клиент с таким id (дубли id — ошибка конфигурации, не принимается ни один) → секрет → `Enabled` клиента → обязательный `ExpiresAt` (истёк по системным часам **или** по часам приложения — сдвиг часов e2e-стенда не «оживляет» истёкшие данные) → хотя бы один известный scope.
- Principal интеграции: `sub=integration:<Id>`, `lw_integration_id`, `lw_integration_name`, по одному `scope` на scope; `AuthenticationType = Integration`. Он никогда не несёт субъект владельца; проверка «владелец» требует идентичность схемы `OwnerJwt` с `sub=lupex-wallet-user`.
- Каждое окружение имеет свои учётные данные: staging и production конфигурируются независимо и не принимают токены друг друга (другой хеш).

### 3. Scopes

| Scope | Что даёт |
|---|---|
| `wallet.read` | операции allowlist только для чтения (таблица §4) |
| `wallet.write` | до приёмки #168 — ничего. После #168 — только эндпоинты черновиков/статуса интеграции; прямые маршруты записи владельца не открываются |

Наборы независимы: `wallet.write` не включает `wallet.read` и не даёт прав владельца.

### 4. Авторизация: существующие маршруты + центральный allowlist (deny-by-default)

Группа `/api/v1` требует политику `WalletApi` (она же `DefaultPolicy` — «голый» `RequireAuthorization()` тоже её применяет). Обработчик:

- владелец — любой маршрут, как раньше;
- интеграция — только если имя эндпоинта (`WithName`, он же `operationId` OpenAPI) есть в `Auth/Integration/IntegrationAllowlist.cs`, метод запроса равен указанному и у principal есть нужный scope;
- всё остальное — `403`. Новый эндпоинт без записи в allowlist автоматически доступен только владельцу; эндпоинт без имени (например, часы e2e) — тоже.

Решение принимается до обработчика, поэтому отказ не имеет побочных эффектов. Дополнительно `IntegrationRequestMiddleware` после авторизации отвечает `403` интеграции на любой эндпоинт вне allowlist, в том числе анонимный (`/api/v1/auth/*`). `/health` остаётся независимым и анонимным.

**Почему не отдельная группа `/api/v1/integrations`.** Issue допускает «явные endpoint policies на существующих routes с эквивалентной изоляцией». Повторное использование маршрутов даёт байт-в-байт тот же JSON, что видит владелец (issue требует совпадения), без второго набора маршрутов, DTO-маппинга и риска расхождения; обработчики, MediatR, маппинг ошибок не дублируются. Изоляция эквивалентна: deny-by-default по имени операции + метод + scope, отдельная схема аутентификации, отдельные лимиты. Отдельная группа `/api/v1/integrations` вводится в #168 только для черновиков записи (там нет соответствующих маршрутов владельца).

HTTP GET не считается разрешением автоматически: в allowlist только явно перечисленные операции; не включены, например, `getUserSettings`, `listAuditEntries`, `getLatestExchangeRates`, `listOperationDescriptionSuggestions`, `getProdCopyStatus`, `getUpcomingPayments`, `getBudgetMonthSelection`, плановые операции.

**Allowlist (первый read-only срез)** — источник для инструментов #169; в `docs/api/openapi.yaml` помечен расширением `x-integration-scope` (тест `IntegrationAllowlistTests` сверяет их):

| operationId | Метод и маршрут (`/api/v1`) | Scope | Ограничения для интеграции |
|---|---|---|---|
| `listWallets` | GET `/wallets` | wallet.read | limit ≤ 100 |
| `getWallet` | GET `/wallets/{walletId}` (счета — `accounts[]`) | wallet.read | — |
| `getWalletBalance` | GET `/wallets/{walletId}/balance` | wallet.read | — |
| `listWalletBalanceHistory` | GET `/wallets/{walletId}/balance-history` | wallet.read | from..to ≤ 366 дней, limit ≤ 100 |
| `listWalletDisplayBalanceHistory` | GET `/wallets/{walletId}/display-balance-history` | wallet.read | from..to ≤ 366 дней, limit ≤ 100 |
| `listOperations` | GET `/operations` | wallet.read | dateFrom и dateTo обязательны, ≤ 366 дней; search ≤ 100; limit ≤ 100 |
| `getOperation` | GET `/operations/{operationId}` | wallet.read | — |
| `listTransfers` | GET `/transfers` | wallet.read | limit ≤ 100 |
| `getTransfer` | GET `/transfers/{transferId}` | wallet.read | — |
| `listCurrencies` | GET `/currencies` | wallet.read | limit ≤ 100 |
| `listOperationTypes` | GET `/operation-types` | wallet.read | limit ≤ 100 |
| `getOperationTypeTree` | GET `/operation-types/tree` | wallet.read | — |
| `getTotalAmount` | GET `/reporting/total-amount` | wallet.read | — |
| `getFreeFunds` | GET `/reporting/free-funds` | wallet.read | — |
| `getDailyFinance` | GET `/reporting/daily-finance` | wallet.read | — |
| `getReportingDebtsSummary` | GET `/reporting/debts-summary` | wallet.read | — |
| `getFinancialPlan` | GET `/reporting/financial-plan` | wallet.read | период ≤ 366 дней (проверка обработчика); walletIds ≤ 20 |
| `getCashFlowForecast` | GET `/reporting/cash-flow-forecast` | wallet.read | months ∈ {1,3,6,12} (обработчик) |
| `getSpendingPlansSummary` | GET `/reporting/spending-plans` | wallet.read | — |
| `getSpendingPlanPacing` | GET `/reporting/spending-plans/{id}` | wallet.read | — |
| `listSavedFinancialPlans` | GET `/financial-plans` | wallet.read | — |
| `getSavedFinancialPlan` | GET `/financial-plans/{id}` | wallet.read | — |
| `getFinancialPlanMatrix` | GET `/reporting/financial-plans/{id}/matrix` | wallet.read | — |
| `getFinancialPlanRollingForecast` | GET `/reporting/financial-plans/{id}/rolling-forecast` | wallet.read | — |
| `listFunds` | GET `/funds` | wallet.read | limit ≤ 100 |
| `getFund` | GET `/funds/{fundId}` | wallet.read | — |
| `listWalletReservations` | GET `/funds/wallet-reservations` | wallet.read | — |
| `getWalletReservation` | GET `/funds/wallet-reservations/{walletId}` | wallet.read | — |
| `listLoans` | GET `/loans` | wallet.read | limit ≤ 100 |
| `getLoan` | GET `/loans/{id}` (график и платежи) | wallet.read | — |
| `listBudgets` | GET `/budgets` | wallet.read | limit ≤ 100 |
| `getBudget` | GET `/budgets/{id}` | wallet.read | — |
| `getBudgetExecution` | GET `/budgets/{id}/execution` | wallet.read | — |
| `listExpenseCategories` | GET `/expense-categories` | wallet.read | limit ≤ 100 |
| `getExpenseCategory` | GET `/expense-categories/{id}` | wallet.read | — |

Allowlist ссылается на операции, а не на DTO: после #156–#161 (ADR-0032) те же operationId отдают актуальные реализации, allowlist не замораживает старые контракты. Финальные контрактные тесты — на объединённом staging.

### 5. Ограничения запросов, ошибки, журнал доступа

- **Только для интеграции** (`IntegrationRequestGuards`, владелец не затронут): `limit` 1–100 (одно значение), `cursor` ≤ 512, `search` ≤ 100 символов, `walletIds` ≤ 20, строка запроса ≤ 2048, периоды из таблицы §4 ≤ 366 дней; нарушение — `400`, `type` `https://lupexwallet/errors/integration-request-limit`. Значение, которое маршрут сам не разбирает, остаётся на маршрут — интеграция получает тот же `400`, что и владелец. Выгрузить «всю БД» одним запросом нельзя; постраничный обход ограничен лимитом частоты.
- **Коды:** `401` — нет/неверные/отозванные/просроченные/чужого окружения учётные данные, выключенные интеграции (тело без причины и без токена, `WWW-Authenticate: Bearer error="invalid_token"`); `403` — валидные учётные данные без scope или вне allowlist; `429` — лимит частоты.
- **Problem details** — RFC 7807 с `traceId`; ответы интеграции несут заголовок `X-Correlation-Id` с тем же значением. Токен, хеш, причина отказа и параметры запроса в тело не попадают.
- **Журнал доступа** (`IntegrationAccessLogMiddleware`, оборачивает лимит частоты, авторизацию и эндпоинт — отказы тоже пишутся): id и имя интеграции, operationId, метод, шаблон маршрута (без значений и строки запроса), статус, длительность, correlation id, для `401` — причина (`Expired`, `ClientDisabled`, …). Метрика `lupexwallet.integration.requests` (Meter `LupexWallet.Integrations`) с тегами integration_id/operation/status. Токен, тело и финансовые данные не логируются.
- **HTTPS** — как у всего API (`UseHttpsRedirection`, Railway edge). **CORS** не является авторизацией и не расширяется: вызовы интеграции — server-to-server.

### 6. Лимит частоты

Глобальный partitioned limiter: для интеграции — фиксированное окно на `lw_integration_id` (`Integrations:RateLimit`), владелец и анонимные запросы глобально не ограничиваются (лимит входа — прежний). `UseRateLimiter` перенесён после `UseAuthentication`, чтобы разделять по аутентифицированному id. Отказ — `429` с `Retry-After` и problem details.

### 7. Аудит: актор Integration

- `AuditActorContext` (BuildingBlocks) получает `IntegrationId`, `IntegrationName`, `CorrelationId`; `IAuditActorAccessor.SetIntegrationActor(...)`. Host выставляет его для аутентифицированной интеграции до эндпоинта — каскадные обработчики того же DI-scope наследуют источник (как `User`/`System`, ADR-0006).
- `Audit.Domain`: `AuditActorKind.Integration`, `AuditActor.Integration(id, name, correlationId)`; запись интеграции никогда не маскируется под `User`/`System`.
- БД (миграция `AddIntegrationActor`, только добавление): nullable `actor_integration_id varchar(64)`, `actor_integration_name varchar(128)`, `correlation_id varchar(128)`; `ck_audit_entries_actor_kind` расширен `Integration`; новый `ck_audit_entries_actor_integration` — у строки Integration всегда есть id интеграции, у User/System — нет. Существующие строки и правила `audit_entries_no_update/no_delete` не меняются.
- API: `AuditEntry` аддитивно получает `actorIntegrationId`, `actorIntegrationName`, `correlationId` (null для прежних записей); UI аудита показывает «Интеграция: WalletChatGPT (id)», «Пользователь», «Система (…)».
- Чтения не пишут аудит. Для #168 correlation id — идентификатор черновика.

### 8. Жизненный цикл учётных данных (оператор, без UI)

- **Выпуск:** `node backend/scripts/new-integration-credential.mjs <clientId> [index] [scopes] [expiresAt]` печатает токен один раз и переменные `Integrations__…` для Railway. Ничего не пишет на диск; вывод не коммитится. Токен кладётся только в секреты клиента (runtime secret Site #169).
- **Включение:** `Integrations__Enabled=true` + переменные клиента на нужном стенде (staging и production — разные клиенты и секреты), перезапуск сервиса.
- **Отзыв:** `Integrations__Clients__<n>__Enabled=false` (или удалить клиента); всё сразу — `Integrations__Enabled=false`. Следующий запрос — `401`.
- **Ротация:** выпустить новый секрет и заменить `SecretSha256` (при необходимости временно держать второго клиента с другим id); старый токен — `401`. JWT владельца при этом не меняется.
- **Срок:** `ExpiresAt` обязателен; по истечении — `401`, продление — новое значение переменной.

## Последствия

- Владелец работает как раньше; все существующие маршруты для интеграции закрыты, пока явно не перечислены.
- Добавление операции в allowlist — осознанное изменение кода + `openapi.yaml` (`x-integration-scope`) + тест; ADR обновляется при расширении среза.
- Конфигурация учётных данных — не часть БД, поэтому не копируется `prod-copy` (ADR-0016) и не требует миграции; audit-колонки копируются вместе со схемой `audit`.
- Ограничение «один экземпляр backend» (ADR-0001 §8) распространяется на лимит частоты: он в памяти процесса.

## Отклонённые варианты

- **Выдать интеграции JWT владельца / пароль** — запрещено issue; нет отзыва без смены доступа владельца, нет разграничения.
- **Отдельная группа `/api/v1/integrations` с копиями read-маршрутов** — дублирование маршрутов и маппинга, риск расхождения JSON с владельцем; изоляция allowlist эквивалентна (см. §4).
- **Хранение учётных данных в БД / UI управления** — требует схемы и миграций, попадает в вопрос prod-copy, похоже на управление пользователями; issue предпочитает environment/secret manager.
- **Роли/claims владельца с флагами** — ввели бы модель пользователей и ролей.
- **Разрешать все GET** — GET не считается разрешением (настройки, аудит, служебные маршруты).

## Связанные материалы

- Issues #166 (Google-вход), #167 (этот ADR), #168 (запись через черновики), #169 (ChatGPT Plugin).
- [high-level-architecture.md](../high-level-architecture.md) §8; [ADR-0006](./0006-audit.md); [ADR-0016](./0016-prod-copy-to-staging.md); [ADR-0008](./0008-deployment.md).
- `docs/api/api-design.md` («Интеграционный доступ»), `docs/api/openapi.yaml` (`IntegrationBearer`, `x-integration-scope`), `backend/README.md` (руководство оператора).
