# 06. Frontend и контракты данных

## Текущий фундамент

В `master` на момент анализа: standalone Angular components, OnPush, signals в feature, lazy routes, общие controls и `--lw-*` в `frontend/src/styles.scss`, `layout/shell`, `shared/ui`, HTTP-клиенты и DTO в `data-access`. Существующие E2E в `frontend/e2e/`, Playwright config; правила зависимостей в `docs/conventions/frontend.md`. Не утверждать версию Angular или набор команд без сверки `package.json`. Не переписывать приложение на React/Material; не внедрять новый state manager только для редизайна.

## Предлагаемая структура

```text
frontend/src/app/
  core/theme/                     # theme state, persistence, bootstrap
  layout/shell/                   # shell, responsive sidebar, top/bottom nav
  layout/quick-actions/           # orchestration of global creation
  features/dashboard/pages/dashboard-page/
  features/dashboard/components/  # dashboard-only widgets
  features/{wallets,operations,transfers,planning,budgeting,debts,funds,reporting,...}/
  data-access/{reporting,operations,...}/
  shared/ui/                      # extend existing primitives; reusable page/header/overlay/list
  shared/money/                   # existing exact decimal handling
  shared/financial-ui/            # only genuine shared presentation, no feature services
```

Существующие папки bounded contexts сохраняются, даже если route group называется иначе. `features/debts` и `features/planning` не импортируют соседние features. Для глобальных действий использовать orchestrator через маршруты/typed intent или выделить переиспользуемую форму в shared feature-independent layer; не нарушать `check:boundaries`. `shared` не знает про feature; `data-access` не зависит от UI. Общий shell не импортирует страницы напрямую. Не переносить бизнес-расчёты в `shared/financial-ui`.

### Data fetching

Dashboard read facade в `features/dashboard` вызывает существующие services параллельно, хранит независимые состояния (`idle/loading/success/empty/error/stale`), отменяет устаревшие запросы при смене параметров через текущий RxJS/signal pattern. Не делать `forkJoin` с общей ошибкой для всех виджетов; обработка ошибок на уровне источника. Cache/refresh по реальной необходимости, не persistent cache с финансовыми сведениями. После успешной мутации инвалидировать затронутые queries (wallet balances, reserves, budget execution, journal, obligations, plan occurrences, reporting/forecast as appropriate); сервер остаётся авторитетным. При refresh показывать последнее значение с признаком обновления; stale не выдавать как актуальное. Не запускать N+1 запросов для каждого кошелька при наличии `FreeFunds.wallets`. Подписи по полным справочникам или read-model IDs; не считать первый page 100 записей полным списком.

## Существующие API (проверены по Angular models/services)

| Возможность | Контракт | Примечание |
|---|---|---|
| Текущий/исторический итог | `GET /reporting/total-amount?date=` | `TotalAmount`; current amount = free, historical amount = actual; резервы history null |
| Свободные средства | `GET /reporting/free-funds` | `FreeFunds`, per wallet, exclusions, applied rates |
| Платежи | `GET /reporting/upcoming-payments?days=30` | `UpcomingPayments`; days 1..366, overdue включены |
| Обязательства | `GET /reporting/debts-summary` | `DebtsSummaryReport`, debt/loan отдельно, missing rates |
| Прогноз (главная, D05) | `GET /reporting/financial-plan` (параметры по умолчанию — текущий месяц) | `FinancialPlan`: `totals.balances` (cash/free на конец месяца, `minCash`, `firstNegativeCashDate`), `forecast.days`, `coverage`; ADR-0017 §10. `GET /reporting/cash-flow-forecast` — для совместимости |
| История кошелька | `GET /wallets/{id}/balance-history?from=&to=` | cursor-based; `GET /wallets/{id}/balance?date=` для точки |
| Бюджет | `BudgetExecution` из budgeting service | limit, budgetedActual, actual, remaining, unbudgeted, applied/excluded |
| Кошельки | `Wallet`, `WalletFreeFunds` | join по walletId, валюта по currencyId |
| Операции | `Operation` / `Transfer` и отдельные клиенты | transferId на ногах; корректировка read-only; isDeleted |
| Планы | `PlannedOccurrence` / `PlannedTransaction` | occurrenceDate — идентификатор, effectiveDate — дата отображения |
| Фонды | `Fund` / `FundAllocation` | progress decimal, deficit, links |

Точные пути/параметры всех остальных endpoints брать из актуального `docs/api/openapi.yaml` и `data-access`. Отчётные endpoints без основного кошелька могут возвращать 404; не превращать этот ответ в ноль. Определить отличие no-primary от настоящего not-found по реальному ProblemDetails. При missing FX отображать неполноту. Обновление курсов не инициировать на каждый dashboard render.

## Read-model gaps и этапы расширения

Эти контракты — предложения, не существующие endpoints. В W0 проверить backend/OpenAPI: если эквивалент уже есть, использовать его. Если нет, W3/W5 реализовать в Reporting или соответствующем owning context. Обязательный минимум нового UI может работать на существующих раздельных вкладках и виджетах, но полноценный единый feed и новая аналитика требуют корректного серверного источника. Обновлять OpenAPI и DTO синхронно. Не добавлять новый write workflow, если существует текущий.

### R1. Единый журнал (приоритет P1)

Предлагаемый `GET /reporting/movements?from=&to=&walletId=&kind=&cursor=&limit=`. Read-only cross-context query. DTO: discriminated `kind=Income|Expense|Adjustment|Correction|Transfer`, stable id, entity type, effective date, createdAt, amount Money, wallet or source/target wallet IDs, operationTypeId (если есть), isDeleted/deletedAt, relation IDs только если реально известны. Стабильный total order: согласовать по дате движения, createdAt, kind/id tie-breakers; opaque cursor соответствует этому порядку и фильтрам. Transfer представлен одним событием, legs исключаются из all feed; в wallet-filtered view показывать участие и signed local effect, не менять transfer amount. Операции погашения — Expense один раз. Не рассчитывать net income по корректировкам/переводам. Deleted доступны в журнале по явному режиму; не входят в активную аналитику. Если пользователь фильтрует по типу операции, определить совместимость с Transfer. API должен гарантировать отсутствие дублей/потерь на одинаковой дате и границе page. Не склеивать independently paginated results на frontend, если порядок и полнота не доказаны.

### R2. Фактическая история общего баланса (P2)

Предлагаемый `GET /reporting/balance-series?from=&to=&granularity=day` с точками date/actualAmount, currency, rate metadata, excludedWallets и completeness per point. Семантика выбора кошельков и курсов должна совпадать с историческим total endpoint и ADR-0003/0004. Учитывать accountingStartDate, существующий lifecycle и исторические данные. История резервов не хранится — никаких retrospective freeAmount/reservedAmount. Если API выдаёт ряд точек с дырками, не interpolate как факт. Пагинация/лимит диапазона и производительность — проверить на реальных объёмах. Пока R2 отсутствует, показывать историю выбранного кошелька и сумму на дату, не строить фиктивный sparkline.

### R3. Доходы и расходы (P2)

Предлагаемый `GET /reporting/cash-flow-summary?from=&to=&walletId=` с period, primary currency, exact `income`, `expense`, `netFlow`, breakdown by type/category (category ID null → unclassified), counts, rate metadata and exclusions. Уточнить scope кошельков (явный, не смешивать «в общей сумме» и все), историческую политику FX, сопоставление категорий на дату/сегодня согласно текущей бюджетной семантике, расходы со знаком в API, правила округления. Include active fact only, исключить legs/adjustments/corrections, погашение считается расходом. Не суммировать FX разных дат без политики. Breakdown и total должны сходиться или объяснять исключения. Сравнение с предыдущим периодом — только при согласованной длительности и семантике.

### R4. Детальные read endpoints и ссылки (P1)

Проверить получение по ID всех сущностей, детали расписания/связей, переход к созданной операции (известный пробел v0.4). Если не поддержано — добавить get-by-id/read projections по owning module, вернуть 404 корректно. Не менять доменные связи ради UI. Для календаря объединение occurrence и loan schedule возможно только при полном и однозначном range query; `/upcoming-payments` содержит лишь ожидаемые расходы/кредиты, не полную историческую сетку. Полный календарь кредитов требует read endpoint по периоду при отсутствии эквивалента; пока показывать кредитные события в отдельном списке ближайших платежей с маркировкой scope. Не дублировать источник кредитного графика.

### R5. Dashboard aggregation (P2, optional)

Если параллельные существующие endpoints создают заметное время загрузки/несогласованность snapshot, рассмотреть `GET /reporting/dashboard` с `asOf`, секциями, независимым состоянием/metadata и явной консистентностью. Не объявлять атомарным snapshot без серверной гарантии. Не дублировать формулы из отдельных отчетов; переиспользовать query services. Сначала измерить запросы и задержки.

## Инварианты, которые тестировать

- Money хранится/передаётся строками decimal; UI форматирует через текущую библиотеку. JS Number допустим для визуальной координаты chart после проверенного преобразования, не для учёта или суммирования.
- Факт изменяют только операции; reserve/release не меняет факт; дефицит не блокирует разрешённый расход. Погашение учитывается один раз; linked allocation release выполняет backend.
- Бюджеты ≠ типы операций; планы ≠ факты; график кредита ≠ PlannedTransaction.
- Soft-deleted operation/transfer не входят в баланс и аналитику; восстановление возвращает эффект. Коррекции и legs управляются только разрешённым workflow. Не ослаблять проверки.
- Primary wallet и FX определяют сводку; отсутствующие конвертации не нули. Дата/источник курса доступны. Исторический итог != текущие свободные средства.
