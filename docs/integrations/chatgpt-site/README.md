# Адаптер ChatGPT Site (#169): инструменты → разрешённые операции Wallet API

Комплект для проверки адаптера без секретов. Сам адаптер живёт в приватном ChatGPT Site владельца, его кода в репозитории нет. Здесь лежит эталон, с которым этот Site сверяют:

- `tool-mapping.json` — два раздела, которые не смешиваются:
  - `observedSite` — **наблюдаемый интерфейс** подключённого Site (имена и параметры, как их показал ChatGPT 02.01.2027). Операции и маршруты там — кандидаты, статус `unconfirmed`;
  - `tools` — **предлагаемый эталон** «инструмент → operationId → параметры → поля ответа → ошибки».

  Это единственный источник: таблицы ниже его пересказывают, тесты читают сам файл.
- `verify.md` — инструкция для владельца: как сверить Site с эталоном и как проверить стенд по журналу Railway.
- Тесты на синтетических данных:
  - `backend/tests/LupexWallet.UnitTests/Host/Integration/ChatGptSiteToolMappingTests.cs` — статические правила. Каждый operationId есть в allowlist (ADR-0034 §3), метод и маршрут совпадают, только GET. Вывод — только JSON Pointer, без вычислений. Схемы входа строгие. Инструмент с операцией вне allowlist тест роняет. Для `observedSite`: mock без operationId и не доказательство HTTP-успеха; параметры реальных инструментов (включая `walletIds` у `wallet_financial_plan`) есть в `docs/api/openapi.yaml` у операции-кандидата; четыре чтения эталона сводятся к двум реальным инструментам.
  - `backend/tests/LupexWallet.IntegrationTests/Auth/ChatGptSiteAdapterMappingTests.cs` + `ReferenceSiteAdapter.cs` — тестовый адаптер по `tool-mapping.json`. Синтетический клиент `lwi_` вызывает разрешённые маршруты реального Host на PostgreSQL. Тесты проверяют значения, ошибки, журнал доступа и то, что данные не меняются.

Всё ниже только для чтения. Write-инструментов нет (#168 отложен). Второй Site не публикуется.

## Наблюдаемый интерфейс Site (не подтверждён)

Записан по вызову в ChatGPT 02.01.2027 17:20:04 UTC (GPT_FIX 0201 к #169). Site, ключи и разрешения не менялись. **Фактические маршруты, окружение (staging/production) и клиент не подтверждены** до сверки по журналу Railway (`verify.md`, разделы 2–3).

| Инструмент Site | Параметры | Что делает | Операция-кандидат (маршрут) | Покрывает чтения эталона | Доказательство HTTP-успеха |
|---|---|---|---|---|---|
| `wallet_connection_test` | нет | **Mock**: `sample=true`, Wallet не вызывает | нет operationId | — | **нет**, не засчитывается |
| `wallet_currencies` | `cursor?`, `limit?` | Список валют | `listCurrencies` (`/api/v1/currencies`) | `wallet_currencies` | да, после сверки журнала |
| `wallet_daily_finance` | `currencyId?` | Баланс и дневной лимит | `getDailyFinance` (`/api/v1/reporting/daily-finance`) | `wallet_get_balance`, `wallet_get_daily_limit` | да, после сверки журнала |
| `wallet_financial_plan` | `from?`, `to?`, `scope?`, `currencyId?`, `walletIds?` | Расходы и план | `getFinancialPlan` (`/api/v1/reporting/financial-plan`) | `wallet_get_expenses`, `wallet_get_plan` | да, после сверки журнала |

- Четыре чтения #169 соответствуют двум реальным инструментам. Это не расхождение: сверяется, что значения совпадают с полями эталона (тест `The_four_reads_are_answered_by_the_two_real_site_tools_with_the_same_values`).
- Для сверки `wallet_financial_plan` вызывается с `scope=SpendableIncluded` и одинаковыми `from`/`to` в ChatGPT и в UI. `walletIds` не задаётся: API принимает его только при `scope=Wallets`, иначе 400.
- Ответ `wallet_connection_test` ничего не говорит о связи со стендом. Строки журнала Railway, близкие по времени к его вызову, источник не устанавливают.

## Предлагаемый эталон

### Общие правила

- Адрес запроса = фиксированный HTTPS origin Wallet API стенда из настроек Site + `route`. Ввод пользователя не попадает ни в хост, ни в путь. Query собирается только из перечисленных параметров.
- `Authorization: Bearer lwi_…` — read-credential из секрета Site. Он не пишется в журнал Site и не возвращается в ответе инструмента.
- Значения копируются без пересчёта: без арифметики, округления, конвертации валют и переформатирования сумм (суммы остаются строками). `null`, `Partial`, `RateMissing`, `reasons`, `exclusions` передаются как есть.
- Ответ инструмента: `{ tool, operationId, httpStatus, correlationId, sample: false, data | error }`. `correlationId` берётся из заголовка `X-Correlation-Id`, по нему ищется строка журнала Railway.

### Таблица инструментов

Все маршруты — `GET`, scope `wallet.read`, все входят в allowlist (`IntegrationAllowlist.cs` = `x-integration-scope` в `docs/api/openapi.yaml`).

| Инструмент | Что отвечает | operationId | Маршрут | Параметры (вход → query) | Поля ответа (вывод ← JSON Pointer) | Ошибки |
|---|---|---|---|---|---|---|
| `wallet_currencies` | Список валют; реальный запрос, заменяет mock-проверку связи | `listCurrencies` | `/api/v1/currencies` | `cursor?` (string) → `cursor`; `limit?` (1–100) → `limit` | `currencies` ← `/data`, `pagination` ← `/pagination` | 401, 429, timeout |
| `wallet_get_balance` | Остаток: общий, фактический, резерв, свободный | `getDailyFinance` | `/api/v1/reporting/daily-finance` | `currencyId?` (uuid) → `currencyId` | `asOf`, `currencyId`, `total` ← `/balances/total`, `totalCoverage`, `cash`, `reserved`, `free`, `deficit`, `freeCoverage` ← `/balances/*`; `ratesAsOfDate`; `conversion` (`Native`/`Converted`/`RateMissing`) | 401, 404 (нет основного кошелька), 400 (неизвестная валюта), 429, timeout |
| `wallet_get_daily_limit` | Дневной лимит | `getDailyFinance` | `/api/v1/reporting/daily-finance` | `currencyId?` → `currencyId` | `dailyLimit` ← `/dailyLimit/amount` (**может быть `null`**), `dailyLimitCoverage`, `limitingFactor`, `limitingDate`, `dailyLimitDeficit`; `daysLeft`, `monthEnd`, `availableToMonthEnd` (nullable), `availableCoverage`, `conversion` | как у `wallet_get_balance` |
| `wallet_get_expenses` | Расходы за период — готовая сумма | `getFinancialPlan` | `/api/v1/reporting/financial-plan` | `from`, `to` (date, обязательны) → `from`, `to`; фиксировано `scope=SpendableIncluded`; `currencyId?` | `expense` ← `/totals/actual/expenseHistorical` (по курсу даты операции); `expenseAtLatestRates` ← `/totals/actual/expense`; `coverage` ← `/totals/coverage`; `exclusions`; `from`, `to`, `asOf`, `currencyId` | 400 (период > 366 дней, `to` > сегодня + 731), 401, 404, 429, timeout |
| `wallet_get_plan` | План текущего месяца | `getFinancialPlan` | `/api/v1/reporting/financial-plan` | фиксировано `scope=SpendableIncluded` (период по умолчанию — текущий месяц); `currencyId?` | `schedule`, `forecast`, `balances` (`cashEnd`, `freeEnd`, `minFree`, `firstNegativeFreeDate`; nullable), `coverage` ← `/totals/*`; `assumptions`; `from`, `to`, `asOf`, `currencyId` | 401, 404, 429, timeout |

Почему расходы берутся из плана, а не из списка операций: сумма `listOperations` на стороне адаптера — это пересчёт, который #169 запрещает. Такая сумма складывала бы разные валюты и теряла операции без курса. Тест показывает это на синтетических данных: 10 USD по курсу даты операции дают 9 EUR в `expense`, а «сумма списка» даёт другое число.

Проверяемые инварианты для сверки без токена: `wallet_get_plan.balances.freeEnd` = `freeEnd` главной (`getDailyFinance`) при той же валюте и дате. Значения инструментов совпадают с тем, что владелец видит в UI того же стенда: UI читает те же операции.

### Полнота прогноза (если в Site появится инструмент прогноза)

`getCashFlowForecast` входит в allowlist, но в эталоне инструмента для него нет. `getUpcomingPayments` в allowlist не входит. Если инструмент прогноза добавят, `coverage` (`ReportCoverage`) в нём узкий: `Partial` только при паре Pending «план ↔ кредит» (#95, ADR-0020 §2). Исключения из-за отсутствия курса передаются только в `excludedWallets[]` и `missingRates[]`, при этом `coverage` остаётся `Complete`. Правило полноты: прогноз неполный, если `coverage.status = Partial` **или** `excludedWallets`/`missingRates` не пусты. `reason` передаётся как есть (`tool-mapping.json`, `rules.legacyReportCoverage`).

### Ошибки инструмента

| HTTP | `error.code` | Что передаётся | Смысл |
|---|---|---|---|
| — (до запроса) | `invalid_input` | текст ошибки | Неизвестный параметр, нет обязательного, дата не `yyyy-MM-dd`, не uuid. Запрос не отправляется |
| 400 | `invalid_request` | `type`, `detail`, `traceId` (если есть) | Период длиннее 366 дней, лимиты интеграции (`integration-request-limit`) |
| 401 | `unauthorized` | ничего | Credential нет, неверна, отозвана, просрочена, чужого стенда. Причина сервером не раскрывается |
| 403 | `operation_not_allowed` | `traceId` | Операция вне allowlist. Для инструментов таблицы не ожидается и указывает на расхождение адаптера |
| 404 | `not_found` | `detail`, `traceId` (если есть) | Нет основного кошелька. Нули не подставляются |
| 429 | `rate_limited` | `retryAfterSeconds` из `Retry-After` | Лимит частоты интеграции |
| 5xx | `upstream_error` | `traceId` | Ошибка Wallet API |
| нет ответа | `timeout` | — | Данные не подставляются |

При любой ошибке `data` отсутствует: адаптер не выдумывает значения.

### Другие инструменты Site

Если в Site есть инструменты сверх таблицы (кошельки, операции, бюджеты, долги, фонды — начальный набор #169), каждый должен вызывать только операции из allowlist (35 GET-операций с `x-integration-scope: wallet.read` в `docs/api/openapi.yaml`, список инструментов → операций — ADR-0034 §3). Такой инструмент добавляется в `tool-mapping.json`, после чего unit-тест проверяет его автоматически.
