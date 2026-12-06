# ADR-0017: Единый финансовый план — read model `FinancialPlanProjection` в Reporting

## Статус

**Предложено — 2026-12-06** (этап P0 [issue #58](https://github.com/messire/lupx-wallet/issues/58) «единое финансовое планирование»). Базовый режим «Подтверждённые планы» описывает постановку issue #58 (§0.1, §1–§3, §6) в терминах текущего кода; новых бизнес-правил сверх постановки не вводит. Расширенный режим (B1–B3) и найденные варианты B4a/B4b **не приняты** — раздел «Ожидает решения владельца». Открытые вопросы, которые постановка и действующие ADR не закрывают (Q2–Q4 независимого ревью; Q1 снят 2026-12-06 — курс USDT есть в сервисе курсов), — раздел «Открытые вопросы»: до ответа владельца реализуется вариант A каждого вопроса, это не принятое решение.

Учтено независимое ревью постановки [reviews/issue58-spec-review.md](../../reviews/issue58-spec-review.md) (C1–C3, R1–R18); соответствие находок разделам этого ADR — там же, раздел «Ответ исполнителя (P0)».

Дополняет [ADR-0010](./0010-financial-planning.md) §7 (Reporting — прогноз и свободные средства): `CashFlowForecast` остаётся, рядом появляется сводка финансового плана. Опирается на [ADR-0001](./0001-modular-monolith.md) (порты, способ 3), [ADR-0004](./0004-currencies-and-exchange-rates.md) §8–§9 (курсы, исключения), [ADR-0005](./0005-money-precision.md) (строки), [ADR-0012](./0012-multi-currency-wallets.md)/[ADR-0013](./0013-accounts-implementation.md) §6 (счета, кросс-курсы), [ADR-0014](./0014-unified-transaction-with-postings.md) §4 (смысл факта — `Kind`), [ADR-0015](./0015-ui-v3-theme-system.md) (слоты тем). Контракт — [openapi.yaml](../../api/openapi.yaml) `GET /reporting/financial-plan`, правила — [api-design.md](../../api/api-design.md) «Финансовый план». План работ — [PROGRESS.md](../../PROGRESS.md), «Issue #58».

## Контекст

Раздел «Планирование» сейчас — редактор расписания. Суммы периода на клиенте (`planning-page.component.ts`, `periodTotals`, стр. 224) складывают только `expectedAmount` (остаток к исполнению) отдельно по каждой исходной валюте; пункты графиков кредитов в календаре показываются, но в итоги не входят. Прогноз (`/analytics/forecast`, `GET /reporting/cash-flow-forecast`) показывает только начальный, конечный и минимальный остаток от сегодняшнего дня, без доходов/расходов, плана/факта и календарного периода. Пользователь не может без калькулятора ответить «сколько запланировано на месяц, сколько исполнено, сколько ещё будет и сколько денег останется».

Инвентаризация кода (staging `237156f`, 2026-12-06) подтвердила все ссылки раздела «Основание» issue:

| Ссылка issue | Что в коде | Вывод |
|---|---|---|
| `GetCashFlowForecastQuery` | от `DateTime.UtcNow` до `today.AddMonths(months)`; старт — `IWalletTotalsSource` (кошельки «в общей сумме»); движения — `IPlannedOccurrencesSource.ListExpectedAsync(today − 366, to)` и `IDebtObligationsLookup.ListUnpaidScheduleItemsAsync(to)`; резервов, факта, бюджетов нет | подтверждено |
| `CashFlowForecastCalculator` | чистая функция: движения по датам, сегодня — всегда точка, минимум по остаткам на конец дня, отрицательные периоды | подтверждено, переиспользуется |
| `LatestRateConverter` | последний курс на запрос; нет курса — счётчик `MissingRateDto(CurrencyId, Reason, ItemCount)` без исходных сумм и идентификаторов | подтверждено; для новой проекции нужен свой учёт исключений |
| `PlannedOccurrencesSource` | только активные планы, только `ExpectedAmount > 0` | подтверждено; для полного расписания нужен новый порт |
| `PlannedOccurrenceReader` / `OccurrenceProjector` | `Today` — статическое `DateTime.UtcNow`; `OccurrenceProjector.Project(plan, from, to, today, facts)` принимает дату снаружи; завершённый план отдаёт только наступления с исполнениями | подтверждено; источник правил расписания |
| `DebtObligationsLookup` | только не отменённые и `Status == Active` кредиты; неоплаченные пункты; `OutstandingAmount = min(item.Outstanding, неразнесённый остаток)`; оплаченные пункты и погашенные кредиты не отдаются | подтверждено |
| `LoanScheduleCalculator` | оплаты (сумма) — на ранние пункты в порядке `(DueDate, Position)`; при оплате больше графика излишек теряется | подтверждено |
| `Loan.ReplaceSchedule` | сумма графика может отличаться от суммы кредита | подтверждено |
| `PaymentFacts` | оплата засчитывается, если операция есть, не удалена, `Kind == Expense` и в валюте кредита | подтверждено |
| `IFundReservationsLookup` | резерв активных фондов по счёту, без фондов и связей | подтверждено |
| `ReleaseLinkedReserveCommand` | освобождение по долям счетов операции, не больше аллокации; несколько фондов — `OrderBy(CreatedAt)` (oldest-first) | подтверждено |
| `GetBudgetExecutionQuery` | бюджет на (месяц, валюта) уникален; факт — расходы `Kind == Expense` всех кошельков по курсу на дату операции | подтверждено; у Budgeting нет порта для других модулей |
| `IOperationFactsLookup.ListInRangeAsync` | исключает `Transfer` и `StatedBalanceCorrection`, удалённые не отдаёт | подтверждено; для сверки нужен новый порт |
| `OperationDateValidator` | дата операции и заявленного баланса ≤ сегодня UTC | подтверждено; инвариант сохраняется |
| `AccountBalanceOnDateCalculator` | до `AccountingStartDate` — 0, с этой даты — `InitialBalance` + дельты | подтверждено |
| `ExecutePlannedOccurrenceCommand` | создаёт новую операцию через `IOperationRecorder` и связывает её | подтверждено; привязки существующего факта нет |
| frontend: `app.routes.ts`, `theme-slots.ts`, `forecast-page` | прогноз — `/analytics/forecast`, планирование — `/planning` (вкладки «Календарь и планы», «Бюджеты»); слоты `planning.calendar`, `planning.list`, `analytics.forecast` | подтверждено |

Дополнительно установлено:
- **Границы модулей в backend проверяются только графом `ProjectReference`** (Application-проекты потребителя ссылаются на Application-проекты владельца порта, ADR-0001 способ 3) и тестом регистрации портов `CrossModuleContractsRegistrationTests`. Отдельных архитектурных тестов (NetArchTest и т. п.) нет. Во фронтенде — `scripts/check-feature-boundaries.mjs`.
- **Запросы (`IQuery`) выполняются без транзакции** (`TransactionBehavior` — только для `ICommand`, `ReadCommitted`): каждый модуль читает своим `DbContext` в своём снимке.
- **Единых часов нет**: «сегодня» вычисляется в каждом модуле (`DateTime.UtcNow`, 19 вызовов в `backend/src/Modules`: `PlannedOccurrenceReader.Today`, `DebtsDtoMapper.Today()`, `OperationDateValidator`, `LatestRateConverter` и др.), `TimeProvider` не зарегистрирован (backend — `net8.0`, класс `TimeProvider` есть в BCL).
- **История резервов не хранится**: у аллокации — только текущая сумма (события `FundReleased`/аудит — не модель для расчёта). Поэтому `GET /reporting/total-amount?date=` уже отдаёт `reservedAmount = null`.
- **Плановая операция не связана с фондом**, у кредита нет кошелька (кошелёк платежа берётся из операции). Значит, при текущей модели ни одно прогнозное движение не имеет одновременно определённых фонда и счёта списания (см. §7).
- Расход и его части добора — всегда в одном кошельке (ADR-0012 §2); границу области по кошелькам пересекают только переводы.

## Решение

### 1. Read model без хранения

`FinancialPlanProjection` — вычисляемая read model модуля Reporting (Application), отдаётся `GET /reporting/financial-plan`. Нет агрегата `FinancialPlan`, нет таблиц итогов, материализованных наступлений и нового модуля. Источники истины не меняются: Wallets (счета, признак «в общей сумме»), Operations (транзакции и проводки), Planning (правила и наступления), Debts (графики и оплаты кредитов), Funds (аллокации), Budgeting (лимиты, категории), ExchangeRates (курсы), BalanceHistory (остатки на дату). Правила расписания, кредита, исполнения и фонда считаются **в модулях-владельцах** и приходят готовыми через новые узкие read-only порты (§8); Reporting их не дублирует, а только оценивает в валюте расчёта, распределяет по датам и складывает. Вся финансовая математика — на backend; UI форматирует ответ (ADR-0011 п. 9 действует).

Три измерения считаются раздельно и не подменяют друг друга:
1. **Расписание** — что назначено на период по дате наступления (`effectiveDate` плана, `dueDate` пункта графика).
2. **Факт денежного потока** — реальные транзакции по `operationDate`.
3. **Прогноз остатка** — сегодняшний фактический баланс плюс ещё не учтённые будущие движения по кассовой дате.

### 2. Период, даты и часы

- **`asOf`** — одна дата на запрос: сегодня UTC, взятое один раз из `TimeProvider` (`TimeProvider.System` регистрируется в Host как singleton; в интеграционных тестах подменяется через `WebApplicationFactory`, в unit-тестах калькулятор получает `asOf` параметром). Это работа P1 (P1.7), а не готовое свойство кода.
  - Все **новые** порты (§8) получают `asOf` параметром и не обращаются к `DateTime.UtcNow` и к статическим «сегодня» модулей: просрочка (`IsOverdue`), статус наступления, «ожидаемо/просрочено» пункта графика считаются относительно переданного `asOf`. Для Planning — перегрузка `PlannedOccurrenceReader` с `asOf` (`OccurrenceProjector.Project` уже принимает дату снаружи); для Debts — новый метод калькулятора с `asOf`.
  - **Существующие** порты и обработчики (`ListExpectedAsync`, `ListUnpaidScheduleItemsAsync`, `DebtsDtoMapper.Today()`, `LatestRateConverter`, `OperationDateValidator`) сигнатуры и своё «сегодня» не меняют; новая проекция их не вызывает. Поэтому около полуночи UTC признаки разных источников в одном ответе не расходятся: все они считаются от одного `asOf`.
  - Оракулы интеграционных тестов задают `asOf` явно (подменённое время), не зависят от даты прогона.
- **Период** `[from, to]`, обе границы включительно. По умолчанию — текущий календарный месяц. Длина не больше 366 дней (12 календарных месяцев с високосным годом); `to` не позже `asOf + 731` дня (тот же предел, что у `GET /planned-occurrences`). Нарушение — `400`.
- **Месяцы матрицы** — календарные месяцы, пересекающиеся с периодом; крайние обрезаются по `from`/`to`.
- **Положение периода** (`timeframe`): `Past` (`to < asOf`), `Current` (`from ≤ asOf ≤ to`), `Future` (`from > asOf`). То же — у каждого месяца.
- **Дата наступления и кассовая дата.** Позиция расписания относится к месяцу по `effectiveDate` (перенос 31.12 → 02.01 переносит наступление в январь; ключ `(plannedTransactionId, occurrenceDate)` прежний). В прогнозе ещё не исполненная позиция с датой раньше `asOf` (просрочка) получает `projectionDate = asOf` ровно один раз; в расписании она остаётся в месяце своей `effectiveDate` и отдельно показывается как просрочка. В прошедший месяц сегодняшняя просрочка не попадает.
- **Окно просрочки.** Совместимая политика базового режима: окно 366 дней действует **только для плановых наступлений** — в кассовую траекторию они входят, если `effectiveDate ≥ asOf − 366` (как в `cash-flow-forecast`, `GetCashFlowForecastQuery`: нижняя граница только у планов); неоплаченные пункты графиков кредитов — **без окна**, как сейчас (`ListUnpaidScheduleItemsAsync(to)`). Более старые ожидаемые плановые позиции **не теряются**: они в `forecast.overdueBeyondWindow` (сумма, число, позиции).
- **Старая просрочка одинаково для всех показателей прогноза.** Плановая позиция старше окна **не входит** ни в траекторию (`cashEnd`, `minCash`, `forecast.days`), ни в `forecast*`, ни в ожидаемый итог периода `expected*`; она показывается только отдельной суммой `forecast.overdueBeyondWindow`, а метрика `Forecast` (и производные `CashBalance`/`FreeBalance` конца периода) получает `Partial` с причиной. Поэтому `expectedExpense − expectedIncome` и изменение `cash` по траектории считаются на одном наборе движений. В расписании (`schedule.*`) такая позиция остаётся в месяце своей `effectiveDate`, если он входит в период. Включение всей старой просрочки в траекторию — вариант B4b, не default.
- **Факт** — `operationDate ∈ [from, min(to, asOf)]`. Будущих фактов не бывает (`OperationDateValidator`), новая проекция этот инвариант не ослабляет.

### 3. Область кошельков (`scope`)

- **`IncludedInTotal` (по умолчанию)** — кошельки с признаком «в общей сумме», архивные счета включаются (К8). Плановые операции без кошелька и платежи по кредитам входят в траекторию, как в `cash-flow-forecast` (у кредита нет кошелька), и помечаются «кошелёк не задан». Планы, привязанные к кошелькам вне области, в траекторию не входят и показываются отдельным подытогом `outsideScope` расписания.
- **`AllWallets`** — все кошельки.
- **`Wallets`** + `walletIds[]` — выбранные кошельки. Плановые операции без кошелька и платежи по кредитам **не приписываются** выбранным кошелькам: они в отдельной сумме `unassigned` (расписание и прогноз), в траекторию области не входят; дефицит по ним — «не определено».
- Для прошедших периодов область строится по **текущим** признакам включения; ответ помечает это (`scope.usesCurrentInclusionFlags`), прежний состав не восстанавливается.
- Принадлежность позиции области: план — по `walletId` плана; факт — по кошельку проводок (расход с добором целиком в одном кошельке); исполнение плана засчитывается по связи независимо от кошелька, а денежный факт относится к реально затронутым счетам.

### 4. Валюта, курсы, полнота

- **Валюта расчёта** — `currencyId` запроса (активная валюта) или, по умолчанию, валюта отображения основного кошелька. Нет основного кошелька — `404` (как у остальных отчётов).
- **Две базы оценки.**
  - **Текущая (`Latest`)** — последний известный курс (кросс-курс через основную валюту по ADR-0013 §6) на момент `asOf`, то есть курс с наибольшей датой `≤ asOf`. Это тот же курс, что историческая оценка на дату `asOf` (ближайший более ранний или равный), поэтому историческое закрытие дня `asOf` и `cashNow` совпадают — на этом стыке строится мост остатков (§5). Применяется к будущим движениям, текущим остаткам, резервам, расписанию и **сопоставимой оценке факта** (план/факт и ожидаемый итог месяца считаются на одном наборе курсов).
  - **Историческая (`Historical`)** — курс на дату (или ближайший более ранний, `GetHistoricalRateAsync`/`GetHistoricalRatesAsync`): фактический денежный поток (`actual.*Historical`), исторические остатки (на дату остатка), сверка. Разница баз — отдельная статья «переоценка», не доход/расход.
  - Никаких зашитых в код допущений «USDT = USD» или 1:1 — только курсы сервиса.
- **Криптовалюты (USDT и др.).** Сервис курсов Frankfurter v2 (`https://api.frankfurter.dev/v2/`) отдаёт в списке валют и криптовалюты (USDT, BTC, ETH), приложение их не фильтрует (ADR-0004 §7, уточнение 2026-12-06). Поэтому суммы в USDT и других криптовалютах сервиса пересчитываются как суммы в любой другой валюте — по курсам сервиса, по тем же базам `Latest`/`Historical`; отдельного правила для них нет (проверено 2026-12-06: `/rates?base=USDT&quotes=USD,EUR` — 1 USDT = 0.99861 USD на 2026-12-05, 0.92284 EUR на 2026-12-06).
- **Валюта без курса на нужную дату.** Общее правило для любой валюты: если курса для пересчёта на нужную дату фактически нет (ни на дату, ни ближайшего более раннего), сумма попадает в `exclusions[]`, а затронутые метрики — `Partial`; итог не равен ни сумме с этой позицией, ни сумме «как будто позиции нет» без пометки.
- **Каждая сумма позиции** — `amount` (исходная валюта), `convertedAmount` (валюта расчёта или `null`), `valuationDate` (дата применённого курса), `rateBasis` (`Identity`/`Latest`/`Historical`).
- **Исключения.** Позиция без курса не входит в итоги и попадает в `exclusions[]` с исходной суммой, валютой, идентификаторами, датой оценки, причиной и списком затронутых метрик. Агрегированный счётчик не используется как доказательство полноты. Для этого Reporting получает новый внутренний оценщик (`PlanValuation`: кэш курсов по (валюта, база, дата), журнал применённых курсов и исключений); `LatestRateConverter` и старые отчёты не меняются.
- **Полнота по метрике.** У итогов периода и каждого месяца — `coverage[]`: `Complete` / `Partial` (есть исключения, недатированные обязательства, нераспределённые суммы, просрочка вне окна, допущение «резерв не высвобожден») / `Unavailable` (например, исторический резерв). Недостающая сумма ≠ 0; при `Partial` UI не показывает «денег хватает».
- **Деньги** — строки произвольной точности (ADR-0005); округление только при показе; сверка — по неокруглённым значениям.

### 5. Формулы базового режима

Обозначения: суммы — в валюте расчёта на базе `Latest`, если не сказано иное; позиции — в области (§3) и в периоде по своей дате.

**Расписание** (позиция = наступление плана или пункт графика кредита; `effectiveDate`/`dueDate ∈ [from, to]`):

Единственное определение (одно и то же в ADR, OpenAPI, api-design и UI):

| Показатель | Формула |
|---|---|
| `originalAmount` (исходная сумма) | наступление — `plannedAmount` (сумма с отклонением); пункт графика — исходная сумма пункта `amount_i`. **Вне тождества**, только для пояснения |
| `overLimit` (сверх суммы кредита) | только пункт графика: `amount_i − payable_i` (§6), не подлежит оплате. **Вне тождества**; у наступления — 0 |
| `assigned` (назначено, «полное расписание») | наступление — `plannedAmount`; пункт графика — **ограниченная** сумма `payable_i` (§6). Включает исполненную и отменённую части. Поэтому `originalAmount = assigned + overLimit` |
| `executed` (исполнено по связи) | сумма валидных связанных исполнений позиции, где бы ни была дата операции; для пункта графика — оплаты, распределённые на пункт (§6) |
| `overpaid` (переплата) | `max(0, executed − assigned)`; у пункта графика всегда 0 (оплата сверх `payable` идёт в следующие пункты и в обязательство без даты, §6) |
| `cancelled` (отменённая часть) | наступление `Skipped` или план `Finished`: `max(0, assigned − executed)`; пункт отменённого кредита: `assigned − executed`; иначе 0 |
| `remaining` (осталось по расписанию) | наступление активного плана `Expected`/`PartiallyExecuted`: `assigned − executed` (= `expectedAmount` Planning); пункт графика неотменённого кредита: `assigned − executed`; иначе 0 |
| `active` (активный план) | `assigned − cancelled` |
| `netPlannedFlow` | `activeIncome − activeExpense` |

**Тождество каждой позиции и любых итогов** (для всех источников): `assigned + overpaid = executed + remaining + cancelled`. Итоги — суммы позиций, поэтому тождество выполняется и для итогов месяца/периода. `overLimit` и `originalAmount` в тождество не входят; итоги их показывают отдельно (`loanOverLimit`). Назначенная сумма и факт искусственно не меняются; переплата — отдельно, не отрицательный остаток.

Проверка на примере ревью (кредит 1000, график 2 × 700, оплачено 1000): пункт 1 — `original` 700, `assigned` 700, `executed` 700, `overLimit` 0 → 700 + 0 = 700 + 0 + 0; пункт 2 — `original` 700, `assigned` 300, `executed` 300, `overLimit` 400 → 300 + 0 = 300 + 0 + 0. Итог: `assigned` 1000 + 0 = `executed` 1000 + 0 + 0; `active` = 1000 (к оплате было 1000, а не 1400); `loanOverLimit` = 400 показывается отдельно. С оплатой 700: пункт 2 — `assigned` 300, `executed` 0, `remaining` 300 → ожидается 300, как в оракуле issue.

**Что показывается где.** Карточка первого уровня Обзора «Запланировано доходов/расходов» и оракул «план расходов 1815» — `active` (вопрос владельцу Q2, до ответа — вариант A); `assigned`, `cancelled`, `loanOverLimit` — в детализации («полное расписание», «отменено», «сверх суммы кредита»). Совпадает с `netPlannedFlow`.

Отменённые повторы завершённых планов **не реконструируются**: завершённый план даёт только наступления с исполнениями (действующее поведение `OccurrenceProjector`) и сохранённые пропуски; прошлые неисполненные наступления до `FinishedAt` — вопрос владельцу Q3 (до ответа — вариант A, не показываются).

**Факт** (`operationDate ∈ [from, min(to, asOf)]`, неудалённые транзакции, кошелёк проводок в области):

| Показатель | Формула |
|---|---|
| `actualIncome` / `actualExpense` | сумма транзакций `Kind = Income` / `Expense` — сумма транзакции один раз (`OperationId`), не сумма проводок; база `Latest` (сопоставимо с планом) |
| `actualIncomeHistorical` / `actualExpenseHistorical` | то же по курсу на дату операции |

Переводы, `DeltaAdjustment`, `StatedBalanceCorrection` — не доход/расход (ADR-0014). Операция, связанная одновременно с планом, кредитом и фондом, — один факт. Расход без плана входит в факт, но не в исполнение чужого плана. Совпадение названия или суммы ничего не связывает.

**Прогноз** (движения с `projectionDate ∈ [max(from, asOf), to]`):

| Показатель | Формула |
|---|---|
| `forecastIncome` / `forecastExpense` | сумма `remaining` позиций по `projectionDate` (просрочка в окне — на `asOf`), включая плановые операции без кошелька при `IncludedInTotal`/`AllWallets` и пункты графиков кредитов |
| `expectedIncome` / `expectedExpense` (ожидаемый итог периода) | `actual* + forecast*` (база `Latest`) |

`forecast*` не содержит уже исполненного: исполнение уменьшает `remaining` по связи, поэтому полученный доход не прибавляется второй раз, оплаченный расход не вычитается второй раз. Ручная операция без связи план не закрывает (лишнее ожидаемое движение объясняется в UI, эвристического сопоставления нет). Разница `expectedIncome − expectedExpense` не равна изменению остатка при переводах через границу области, переоценке и корректировках.

**Остатки:**

| Показатель | Формула |
|---|---|
| `cashNow` | Σ текущих балансов счетов области × `Latest` |
| `cashStart` | `Past`/`Current`: историческое закрытие дня `from − 1` (по курсам этой даты; счёт до `AccountingStartDate` — 0). `Future`: прогнозное закрытие `from − 1` = `cashNow` + движения `[asOf, from − 1]` на базе `Latest` |
| `cashEnd` | `Past`: историческое закрытие `to`. `Current`/`Future`: `cashNow + Σ forecast inflows − Σ forecast outflows` за `[asOf, to]` (+ явные прочие изменения прогноза; в базовом режиме их нет) |
| `minCash`, `minCashDate`, `firstNegativeCashDate` | по остаткам на **конец дня** траектории начиная с точки `asOf` (не внутридневная гарантия); старт траектории показывается |
| `reservedNow` | Σ аллокаций активных фондов на счетах области × `Latest` — **та же область и те же исключения счетов, что у `cashNow`**: счёт без курса исключается вместе со своим резервом (как в `GetTotalAmountQuery`), счета кошельков вне области не учитываются. Поэтому при `scope = IncludedInTotal` `freeNow = GET /reporting/total-amount → freeAmount` (без `date`) |
| `reservedStart` / `reservedEnd` | `Future`/`Current` конец: `reservedNow − Σ смоделированных освобождений` (§7); историческое значение — `null` (`Unavailable`), история резервов не хранится |
| `freeNow`, `freeStart`, `freeEnd`, `minFree` | `cash − reserved` в той же точке; `null`, если `reserved` недоступен |

Соседние месяцы сходятся по границам: `cashStart` месяца = `cashEnd` предыдущего на одной базе; для границы «прошлое → текущее» разница баз — переоценка в сверке.

**Мост остатков для периода, пересекающего `asOf`** (`Current` и матрица через сегодня). Старт — историческое закрытие по курсам дня `from − 1`, конец — прогноз по `Latest`; формулу одной базы `cashEnd = cashStart + inflows − outflows` к такому периоду не применяют. Вместо неё — явная цепочка:

`cashStart (Historical, курсы from − 1)` → `+ actualIncomeHistorical − actualExpenseHistorical + Σ строк сверки [from, asOf]` (включая `Revaluation` до курсов `asOf`) `= historicalClose(asOf) = cashNow (Latest)` → `+ forecastIncome − forecastExpense` (`[asOf, to]`, `Latest`) `= cashEnd`.

Равенство `historicalClose(asOf) = cashNow` следует из определения `Latest` (§4). `otherCashChanges` текущего периода = Σ строк сверки, переоценка в нём видна отдельной строкой. `Revaluation` по каждой валюте `c` считается как остаток тождества: `close_c × r_c(asOf) − open_c × r_c(from − 1) − Σ движений_c × r_c(дата движения)`; поэтому необъяснённое расхождение остаётся только в валюте счёта (`Unexplained`). Для `Future` старт и конец — на одной базе `Latest`, формула одной базы верна (явных прочих изменений в базовом режиме нет). Оракул — §12, п. 12.

**Сверка** (часть периода `[from, min(to, asOf)]`, база `Historical`): для каждого счёта в его валюте точно `close(to') = close(from − 1) + Σ проводок неудалённых транзакций [from, to'] + InitialBalance счёта, если AccountingStartDate ∈ [from, to']`. В валюте расчёта:

`cashClose = cashOpen + actualIncomeHistorical − actualExpenseHistorical + transfersAcrossScope + transferConversionDifference + deltaAdjustments + statedBalanceCorrections + openingBalancesOfNewAccounts + postingValuationDifference + revaluation + unexplained`.

- `transfersAcrossScope` — ноги переводов, одна сторона которых вне области; перевод внутри области даёт 0, кроме `transferConversionDifference` (оценка списания ≠ оценка зачисления).
- `postingValuationDifference` — оценка проводок расхода/дохода (в т. ч. добор по ручному курсу) минус оценка суммы транзакции.
- `revaluation` — изменение оценки остатков из-за смены курса (по каждой валюте: остаток × разница курсов дат).
- `unexplained` — расхождение исходного тождества в валюте счёта (например, несогласованный слепок), показывается как есть, не прячется в «прочее».
- Пример issue: закрытие 1000, новый счёт 200, доход 100, расход 50, корректировка −20, внутренний перевод → закрытие 1230, доходы 100, расходы 50, прочие объяснённые +180.

### 6. Кредиты

Правило — в Debts (новый чистый метод `LoanScheduleCalculator`, рядом с `Evaluate`; существующие методы и `ListUnpaidScheduleItemsAsync` не меняются):
1. Пункты в порядке `(DueDate, Position)` текущей версии графика. `payable_i = min(amount_i, AmountToRepay − Σ payable_{<i})` — это `assigned` пункта (§5); `overLimit_i = amount_i − payable_i` (не подлежит оплате, вне тождества; исходная сумма `amount_i` сохраняется как `originalAmount` для пояснения).
2. Засчитанные оплаты (`PaymentFacts.CountedTotal`) распределяются на ранние пункты по `payable` — `executed_i = min(payable_i, оплата, оставшаяся после пунктов < i)`. Для `paid ≤ AmountToRepay` это совпадает с действующим правилом (`Evaluate` + ограничение остатком в `DebtObligationsLookup`).
3. `unscheduled = AmountToRepay − Σ payable` — обязательство без даты. Оплаты сверх `Σ payable` покрывают его (`unscheduledPaid`), остаток `unscheduledRemaining` — в сводке отдельно, не 0, в траекторию не входит (нет даты), метрики прогноза получают `Partial`. В ответе это позиция `LoanUnscheduled` с тем же тождеством: `assigned = unscheduled`, `executed` = вся оплата сверх `Σ payable`, `overpaid = max(0, executed − assigned)`, `remaining`/`cancelled` — как у пункта. Позиция есть, если `unscheduled > 0` или есть переплата. У неё нет даты, поэтому она не входит в итоги месяцев и периода (`schedule.*`), а показывается в `scheduled.undatedLoanObligations`.
4. `overpaid = max(0, countedPaid − AmountToRepay)` (возможно после редактирования факта) — переплата позиции `LoanUnscheduled`, отдельно.
5. Отменённый кредит ожидаемых платежей не порождает: `remaining = 0`, неоплаченная часть — `cancelled`; оплаты остаются в ретроспективе. Полностью погашенный кредит со всеми оплаченными пунктами входит в расписание.
6. Идентификатор позиции — `(loanId, position)` текущей версии графика; два пункта одной даты не сливаются. Постоянный идентификатор пункта не вводится, стабильность после замены графика не обещается.
7. Пункт графика — событие кредита, а не копия плановой операции; плановую операцию нельзя связать с кредитом (ADR-0010 §7), поэтому пункт графика и плановая операция не задваиваются **автоматически**.
8. **Известное ограничение (двойной счёт по выбору пользователя).** Пользователь может сам завести плановую операцию «платёж по кредиту» параллельно с `Loan`. Связи нет, поэтому такой платёж войдёт в расписание и прогноз дважды. Эвристика (по названию, сумме, дате, типу операции) **не применяется**. В UI допустимо пояснение в детализации без автоматического исключения; отдельное правило — только по решению владельца.
9. **Статусы пункта — два набора.** Проекция считает статус пункта по ограниченной сумме (`executed_i ≥ payable_i` → оплачен; `payable_i = 0` → `OverLimit`, весь пункт сверх суммы кредита). Страница кредита по-прежнему показывает статусы `LoanScheduleCalculator.Evaluate` по исходной сумме (второй пункт 700 при оплаченных 1000 из 1000 там `Partial`/`Overdue`, в Планировании — оплачен, 400 сверх суммы). Поведение страницы кредита в рамках #58 **не меняется**; порт отдаёт оба статуса (`Status` по ограниченной сумме, `OriginalStatus` как в `Evaluate`), Планирование подписывает свой как «в пределах суммы кредита». Перевод страницы кредита на ограниченный статус — отдельное изменение поведения, не входит в P1–P3.

Примеры issue: кредит 1000, график 2 × 700, оплачено 700 → ожидается 300, `overLimit` 400. График 700 без оплат → 300 без даты. График 700, оплачено 850 → по графику 700, без графика оплачено 150, осталось 150.

### 7. Резервы и свободный остаток базового режима

- `cash` — деньги на счетах; `reserved` — активные аллокации; `free = cash − reserved`. Отложенное — не расход. Цель фонда, остаток долга, сумма кредита из `cash` не вычитаются (платежи кредита уже в графике). Цель, остаток до цели, зарезервировано, дефицит обеспечения показываются отдельно (`reserves.funds[]`).
- **Моделируемое освобождение** — только если для прогнозного платежа по существующим правилам определены связь с фондом (фонд расхода или фонд, связанный с кредитом) **и** счёт списания с суммой. Тогда: не больше остатка моделируемой аллокации этого фонда на этом счёте; виртуальная аллокация уменьшается последовательно по платежам в порядке `projectionDate`; несколько фондов — oldest-first (`CreatedAt`), как `ReleaseLinkedReserveCommand`. Один остаток не освобождается дважды (резерв 400, платежи 300 и 300 → 300 и 100). Расчёт — чистая функция Reporting над данными порта Funds; аллокации не меняются.
- **Правило базового режима (консервативный `free`).** Текущая модель данных такого прогнозного платежа **не даёт**: у `PlannedTransaction` нет `FundId`/`LoanId` (есть только `WalletId?`), у `Loan` и пунктов графика нет кошелька/счёта (кошелёк есть только у факта платежа), а `Fund.ReleaseForPayment` требует счёт. Поэтому **в базовом режиме при текущих данных моделируемое снятие резерва не выполняется никогда**, статус `Released` в ответе API не появляется, эвристики («счёт, где лежит резерв фонда», «основной кошелёк») запрещены:
  - платёж кредита, с которым связан активный фонд (`Fund.LinkedLoanId`), — `reserveRelease = UnknownSource`; резерв не уменьшается; `free` — консервативная сценарная оценка с допущением «резерв не высвобожден» (`reserves.reserveNotReleasedAssumption = true`, строка в `assumptions[]`, метрика `FreeBalance` — `Partial`);
  - в `reserves.uncertainReleases[]` — платёж, фонды и **верхняя граница** возможного освобождения: последовательно по платежам в порядке `projectionDate`, oldest-first, не больше суммы аллокаций фонда на счетах области и не больше суммы платежа. UI показывает её как диапазон `free … free + potentialRelease`, но не как гарантию;
  - обычный плановый расход резерв не трогает (`NotLinked`).
- **Где проверяется механизм освобождения.** Последовательное освобождение (не больше остатка виртуальной аллокации, oldest-first, без повторного освобождения) — чистая функция Reporting. Её оракулы («подтверждённый расход 200 из фонда → cash 800 / reserve 200 / free 600», «резерв 400, платежи 300 и 300 → 300 и 100») проверяются **unit-тестами чистого калькулятора на синтетических входах** (движение с заданными фондом и счётом), а не через API и не на реальных данных (§12). В API функция начнёт давать `Released` только когда у прогнозного платежа появится источник: план резервирования/выплаты с источником (B3) или иное решение владельца о счёте платежа (например, «кошелёк оплаты по умолчанию» у кредита — изменение модели данных, по умолчанию не делается).
- **Порт Funds в базовом режиме** (`IFundReservesSource`, §8) нужен для `reserves.funds[]` (цель, остаток до цели, резерв по счетам области) и для верхней границы `uncertainReleases`, а не для моделируемого снятия.
- Дефицит `cash` и `free` прогнозируется раздельно (`firstNegativeCashDate`, `firstNegativeFreeDate`).

### 8. Новые узкие read-only порты (способ 3 ADR-0001)

Порт объявляет модуль-владелец в `<Module>.Application/Abstractions/Integration/`, реализует в `<Module>.Infrastructure/Integration/`, регистрирует в своём `Add<Module>Module`; Reporting.Application получает ссылки на Application-проекты Operations и Budgeting (циклов нет: ни один модуль не ссылается на Reporting). Существующие порты и их поведение не меняются. Все методы пакетные (без N+1), принимают `asOf`.

| Порт (модуль) | Метод | Возвращает |
|---|---|---|
| `IPlanScheduleSource` (Planning) | `ListScheduleAsync(DateOnly from, DateOnly to, DateOnly asOf, CancellationToken)` | `PlanScheduleItem`: `PlannedTransactionId`, `OccurrenceDate`, `EffectiveDate`, `OperationTypeId`, `Direction`, `CurrencyId`, `WalletId?`, `PlanStatus` (`Active`/`Finished`), `OccurrenceStatus`, `PlannedAmount`, `ExecutedAmount`, `ExpectedAmount`, `CancelledAmount`, `OverpaidAmount`, `IsOverdue`, `IsMoved`, `IsAmountChanged`, `Executions[]` (`OperationId`, `Amount`, `IsCounted`). Все планы (активные и завершённые), все статусы, по `effectiveDate`; через `PlannedOccurrenceReader`/`OccurrenceProjector` с переданным `asOf` |
| | `ListOutstandingBeforeAsync(DateOnly before, DateOnly asOf, CancellationToken)` | те же записи активных планов с `ExpectedAmount > 0` и `EffectiveDate < before` без нижней границы (чтение от `StartDate` планов) — для `overdueBeyondWindow` |
| `ILoanScheduleSource` (Debts) | `ListLoanSchedulesAsync(DateOnly asOf, CancellationToken)` | `LoanScheduleView`: `LoanId`, `Name`, `CreditorId`, `CreditorName`, `CurrencyId`, `AmountToRepay`, `Status` (`Active`/`Repaid`/`Cancelled`), `CountedPaid`, `Payments[]` (`OperationId`, `Amount`, `IsCounted`), `Items[]` (`Position`, `DueDate`, `Amount` (исходная), `PayableAmount`, `OverLimitAmount`, `PaidAmount`, `RemainingAmount`, `CancelledAmount`, `Status` (по ограниченной сумме), `OriginalStatus` (как `Evaluate`), `IsOverdue` относительно `asOf`), `UnscheduledAmount`, `UnscheduledPaid`, `UnscheduledRemaining`, `OverpaidAmount` — все кредиты, включая погашенные и отменённые (§6) |
| `IFundReservesSource` (Funds) | `ListActiveFundReservesAsync(CancellationToken)` | `FundReserveView`: `FundId`, `Name`, `CurrencyId`, `TargetAmount`, `RemainingToTarget`, `LinkedLoanId?`, `CreatedAt`, `Allocations[]` (`WalletId`, `AccountId`, `CurrencyId`, `Amount`) — порядок `CreatedAt` |
| `IOperationLedgerLookup` (Operations) | `ListLedgerAsync(DateOnly from, DateOnly to, CancellationToken)` | `OperationFact` (существующая запись) всех видов, включая `Transfer` и `StatedBalanceCorrection`, неудалённые, `from ≤ OperationDate ≤ to`, с проводками |
| `IWalletScopeSource` (Wallets) | `GetWalletsWithAccountsAsync(CancellationToken)` | кошельки (`WalletId`, `Name`, `DisplayCurrencyId`, `IncludeInTotal`, `IsPrimary`, `IsArchived`) со счетами (`AccountId`, `CurrencyId`, `InitialBalance`, `CurrentBalance`, `AccountingStartDate`, `IsArchived`) |
| `IAccountClosingBalancesLookup` (BalanceHistory) | `GetClosingBalancesAsync(IReadOnlyCollection<AccountId> accountIds, IReadOnlyCollection<DateOnly> dates, CancellationToken)` | баланс на конец дня по (счёт, дата) в валюте счёта тем же алгоритмом `AccountBalanceOnDateCalculator` (до начала учёта — 0) |
| `IBudgetAnalyticsSource` (Budgeting) | `ListMonthExecutionsAsync(DateOnly fromMonth, DateOnly toMonth, CancellationToken)` | по каждому бюджету месяцев периода — исполнение в форме `GetBudgetExecution` (лимит, факт по историческому курсу, остаток, без бюджета, исключённые операции); общая политика выносится из обработчика без изменения его ответа |
| | `ListCategoryMembershipAsync(CancellationToken)` | `ExpenseCategoryId`, `Name`, `IsActive`, `OperationTypeIds[]` |

**Реализация `IPlanScheduleSource` (P1.1, инженерные уточнения):** `Direction`/`PlanStatus`/`OccurrenceStatus` — собственные перечисления порта (`PlanScheduleDirection`, `PlanScheduleStatus`, `PlanScheduleOccurrenceStatus`), доменные типы Planning наружу не отдаются; сохранённые пропуски завершённого плана включаются через перегрузки `OccurrenceProjector.Project(..., keepSkippedOfFinishedPlan)` и `PlannedOccurrenceReader.ProjectAsync(..., asOf, keepSkippedOfFinishedPlans, ...)` (прежние перегрузки — без изменений); нижняя граница `ListOutstandingBeforeAsync` — самая ранняя из `StartDate` и дат переноса активных планов; логика — `Planning.Application.PlanScheduleReader`.

Уточнение `ILoanScheduleSource` (P1.2, инженерное решение в рамках §6): у позиции без даты добавлено `UnscheduledCancelled` (неоплаченная часть отменённого кредита, чтобы тождество выполнялось без пересчёта у потребителя); `Status` пункта — `Paid`/`Partial`/`Overdue`/`Expected`/`OverLimit`/`Cancelled` (последний — непокрытая часть пункта отменённого кредита), `OriginalStatus` — значения `Evaluate` на дату `asOf`; `Payments[].Amount` — `null`, если операция неизвестна или не в валюте кредита; статусы — строки, как у `IDebtObligationsLookup`; чистая сборка записи — `LoanScheduleViewBuilder` (Debts.Application).

Уточнения реализации портов (инженерные решения в рамках этого раздела):
- `IFundReservesSource` (P1.3): `RemainingToTarget` считается как `remaining` фонда (`FundSpendingValuation`, текущий курс, трата удалённой операции не считается); добавлено `MissingRateCurrencyIds` — валюты трат без курса, не учтённых в остатке (ADR-0004 §9), чтобы потребитель пометил значение неполным; в `Allocations` — только ненулевые аллокации, порядок их создания.
- `IOperationLedgerLookup` (P1.4): порядок записей — `OperationDate`, затем время создания; при `from > to` — пустой список.
- `IWalletScopeSource` (P1.5): порядок кошельков — как `GET /wallets` (`DisplayOrder`, затем создание), счета — в порядке создания; архивные кошельки и счета включены; основной кошелёк — `IsPrimary` (расширение `Primary()`), его `DisplayCurrencyId` — валюта расчёта по умолчанию.
- `IAccountClosingBalancesLookup` (P1.6): `GetClosingBalancesAsync(accountIds, dates)` — по записи на известный счёт и различную дату (неизвестные счета пропускаются), порядок — дата, затем счёт; счета берутся из `IWalletScopeSource`, расчёт — `AccountBalanceOnDateCalculator.GetManyAsync` (то же правило, что `GetAsync`); фиксированное число запросов: слепки всех пар одним запросом и, только если для пары после начала учёта нет слепка, дельты этих счетов одним запросом — для этого в `IWalletOperationsLookup` аддитивно добавлен `GetDailyDeltasOfAccountsUpToAsync` (существующий метод не менялся).

Курсы — существующий `IExchangeRateLookup` (последний, исторический, пакет исторических за диапазон). Тест регистрации портов дополняется новыми портами; в P4 добавляется архитектурный тест графа ссылок Application-проектов (сейчас его нет).

### 9. Согласованное чтение

Один запрос — один `asOf` и один снимок данных всех модулей:
- обработчик помечается маркером `ISnapshotQuery`; новый `SnapshotQueryBehavior` (BuildingBlocks.Infrastructure) открывает `TransactionScope` с `IsolationLevel.RepeatableRead` (в PostgreSQL — снимок на первый оператор), только чтение; `DbContext` модулей подключаются к той же транзакции тем же механизмом, что и `TransactionBehavior` команд (ADR-0001 §4);
- в P1 интеграционный тест на реальной БД доказывает, что все чтения идут в одной транзакции (нет эскалации в распределённую, параллельная запись не видна посередине запроса). Если это не подтвердится — стратегия меняется на «один `asOf` + чтение с повтором при изменении версии», и ADR обновляется до реализации;
- чтения порта выполняются последовательно (не параллельно) — один `DbContext` на модуль в скоупе.

**Реализация (P1.7, подтверждено тестом).** `ISnapshotQuery<TResponse> : IQuery<TResponse>` — в SharedKernel (`Cqrs.cs`), `SnapshotQueryBehavior<,>` — в BuildingBlocks.Infrastructure, регистрируется в `Program.cs` после `TransactionBehavior<,>`. Фактическая стратегия и её границы:
- **Механизм.** Каждый `DbContext` открывает своё `NpgsqlConnection`, оно подключается к ambient-транзакции как volatile-участник (Npgsql не поддерживает распределённые транзакции и не просит эскалации). Когда EF Core закрывает соединение после оператора, Npgsql оставляет физическое соединение привязанным к транзакции и отдаёт его следующему соединению той же транзакции. Поэтому последовательные чтения всех модулей идут через один backend PostgreSQL и одну транзакцию `REPEATABLE READ` — один снимок с первого оператора.
- **Доказательство.** `IntegrationTests/Infrastructure/SnapshotQueryBehaviorTests.cs` через настоящий конвейер MediatR Host: два `DbContext` (ReferenceData, Wallets) в одном `ISnapshotQuery` показывают одинаковые `pg_backend_pid()`, `now()` (начало транзакции) и `transaction_isolation = repeatable read`; запись, зафиксированная другим соединением между чтениями, не видна; запрос без маркера (`read committed`) её видит.
- **Ограничение 1 — соединения строго по очереди.** Если обработчик держит соединение одного `DbContext` открытым (`OpenConnection`, недочитанный поток, `Task.WhenAll` по портам) и читает другим, Npgsql **не** бросает исключение и не эскалирует: второе соединение становится отдельной транзакцией PostgreSQL со своим, более поздним снимком. Согласованность теряется молча; это зафиксировано тестом. Поэтому правило «чтения последовательно, соединения не держать открытыми, только материализованные запросы (`ToListAsync`)» обязательно для обработчиков `ISnapshotQuery` и проверяется ревью, а не кодом.
- **Ограничение 2 — вложенность.** Если ambient-транзакция уже есть (запрос отправлен из команды или другого снимочного запроса), behavior к ней присоединяется без смены уровня изоляции: System.Transactions не допускает вложенный scope с другим уровнем. Снимок тогда — как у внешней транзакции (у команды — `read committed`).
- **Только чтение.** `scope.Complete()` не вызывается — транзакция откатывается; запись из такого запроса не фиксируется.
- **Одна БД.** Стратегия верна, пока все модули в одной базе PostgreSQL (ADR-0001: схема на модуль); при выносе модуля в отдельную базу нужен запасной вариант «один `asOf` + повтор при изменении версии».
- **Часы.** `TimeProvider.System` зарегистрирован в Host как singleton (§2); `LupexWalletApiFactory.Clock` (`TestTimeProvider`) подменяет его в интеграционных тестах и сбрасывается в `ApiTestFixture.ResetAsync`.

### 10. Совместимость

- `GET /reporting/cash-flow-forecast` — форма ответа, параметры (`months` ∈ {1, 3, 6, 12}), окно просрочки 366 дней и семантика не меняются. Внутри он может перейти на общие примитивы (`CashFlowForecastCalculator`, оценщик) только при зелёных прежних тестах. Пометка `deprecated` — после перевода всех клиентов, отдельным решением.
- `upcoming-payments`, `free-funds`, `total-amount`, `debts-summary`, `GET /planned-occurrences`, `GET /budgets/{id}/execution` — без изменений.
- Расширение контракта аддитивное (новый эндпоинт и схемы) — minor-версия по [versioning.md](../../conventions/versioning.md).
- **Dashboard.** Блок прогноза Dashboard (`dashboard.facade.ts`, `getCashFlowForecast(1)`, слот `dashboard.forecast`) и ближайшие платежи (`upcoming-payments`) — вопрос владельцу Q4. До ответа реализуется вариант A: Dashboard остаётся на старом `cash-flow-forecast`, в P3 получает явную подпись горизонта («прогноз на 1 месяц от сегодня, до ДД.ММ») и ссылку «Подробнее» на `/planning`. Числа Dashboard и Обзора Планирования (конец календарного месяца) могут различаться, и подписи это объясняют; требование согласованности итогов (issue §6) относится к представлениям внутри «Планирования».

### 11. Маршруты и представления фронтенда

- Вход в «Планирование» — **Обзор**: `/planning` (вкладка по умолчанию). Вкладки: Обзор (`''`), Финансовый план (`plan`, матрица), Календарь (`calendar`), Планы (`plans`, разовые и повторяющиеся), Бюджеты (`budgets`).
- Общие параметры всех вкладок в URL: `month=YYYY-MM`, `horizon=1|3|6|12` (матрица; по умолчанию 3 — проектное решение по аналогии с прогнозом), `currencyId`, `scope`, `walletIds`. Устаревшие запросы отменяются, после мутаций read model перезапрашивается.
- **Маршруты: старый → новый** (redirects — функции `RedirectFunction`, как `redirectDebtsToFunds`, когда меняется имя параметра; строковый `redirectTo` сохраняет query params сам). Вкладка «Прогноз» уходит из «Аналитики» (Аналитика сохраняет исторические отчёты: «История баланса», «Сумма на дату»).

| Старый путь (сейчас) | Новый путь | Сохраняемые / преобразуемые query params |
|---|---|---|
| `/planning` (вкладка «Календарь и планы») | `/planning` — **Обзор**; календарь — `/planning/calendar` | `month`, `currencyId`, `scope`, `walletIds` — общие параметры вкладок |
| `/planning?planId=X` (открыть план, `planning-page.component.ts`; ссылки из прогноза, свободных средств, календаря) | `/planning/plans?planId=X` | `planId` сохраняется; остальные параметры — тоже. Redirect срабатывает только при наличии `planId`, без него `/planning` — Обзор |
| `/planning/budgets` | `/planning/budgets` (без изменений) | все сохраняются |
| `/budgets` | `/planning/budgets` (как сейчас) | все сохраняются |
| `/analytics/forecast?months=N` | `/planning?horizon=N` | `months` → `horizon` (N ∈ {1, 3, 6, 12}; иное значение отбрасывается, действует значение по умолчанию); прочие сохраняются |
| `/analytics/forecast` без параметров | `/planning` | — |
| `/forecast` (старый v0.4, сейчас → `analytics/forecast`) | `/planning` (через ту же цепочку, `months` → `horizon`) | как в строке выше |
| `/analytics` | `/analytics/balance` (раньше → `forecast`) | — |
| `/obligations/loans?loanId=X` (ссылка с события кредита) | без изменений | `loanId`, `action` |
| `/dashboard`, `/dashboard/liquidity` | без изменений; ссылки «прогноз» ведут на `/planning` вместо `/analytics/forecast` | — |

  «Назад» после redirect ведёт на страницу до перехода (`replaceUrl` у redirect, старый путь не остаётся в истории). Ссылки Обзора, календаря, кредита, свободных средств (`free-funds-page`, `forecast-page`, `dashboard-forecast` и renderers тем) переводятся на новые пути; `app.routes.spec.ts` проверяет каждую строку таблицы.
- **Календарь без клиентской арифметики** (ADR-0011 п. 9, ADR-0015). Суммы ячеек и итоги периода берутся из read model: `scheduled.days[]` — дневные агрегаты расписания по `effectiveDate` в валюте расчёта (те же поля, что `schedule`-итоги, плюс число позиций и число исключённых без курса), `forecast.days[]` — по кассовой дате, `scheduled.byPlan[]` — итоги периода по каждой плановой операции (для фильтра «один план»: у плана не больше одного наступления на дату, поэтому ячейка с фильтром — сумма одной позиции, а итог — строка `byPlan`). Клиентское суммирование `periodTotals`/`addAmounts` в `planning-page.component.ts` удаляется. При фильтре итоги подписываются как подмножество.
- Слоты ADR-0015: новые `planning.overview`, `planning.matrix`; сохраняются `planning.calendar`, `planning.list`, `budgets.list`; `analytics.forecast` остаётся слотом графика внутри Обзора. Темы меняют композицию, но не расчёты, правила и набор действий.

### 12. Тестовые оракулы и уровень их проверки

Оракулы issue §6 с фиксированными условиями. Уровень: **U** — unit-тест чистого `FinancialPlanCalculator` (или функции освобождения резерва) на синтетических входах; **I** — интеграционный тест `GET /reporting/financial-plan` на реальной БД с подменённым `TimeProvider`. Общие условия, если не сказано иное: `asOf = 2026-12-06`, валюта расчёта USD (валюта отображения основного кошелька), `scope = IncludedInTotal`, все кошельки сценария «в общей сумме», период — декабрь 2026; тестовые курсы подкладываются в тестовую БД и реальными не считаются.

| # | Оракул | Входные данные | Ожидаемое | Уровень |
|---|---|---|---|---|
| 1 | Декабрь (issue §6 п. 1, R1) | Планы: доход 4000 USD 31.12 (не исполнен); расход 650 EUR 27.12 (не исполнен); расход 800 **USDT** 02.12 не исполнен; ежемесячный расход 33000 RUB с 01.01.2027. `Loan` `amountToRepay` 300 USD, один пункт 2026-12-17, без оплат. Курсы 1 EUR = 1.10, 1 USDT = 1 USD, 1 RUB = 0.01. USDT пересчитывается тем же механизмом, что и остальные валюты; в интеграционном тесте сеть недоступна, поэтому курс USDT подкладывается в таблицу курсов тестовой БД как любой другой | `activeIncome` 4000; `activeExpense` 1815 (715 + 800 + 300); `netPlannedFlow` +2185; 33000 RUB (330 USD) только в январе | U, I |
| 2 | 800 исполнено (issue §6 п. 1) | п. 1, расход 800 исполнен 02.12 | `activeExpense` 1815, `executedExpense` 800, `remainingExpense` 1015; `forecast.income` 4000, `forecast.expense` 1015 (а не 1815) | U, I |
| 3 | Валюта без курса на дату | п. 1, но расход 800 в условной валюте `XXX`, для которой в тестовой БД нет курса ни на дату, ни ранее | позиция 800 `XXX` в `exclusions[]` (исходная сумма, валюта, `plannedTransactionId`, причина, метрики `Schedule`/`Forecast`); `activeExpense` 1015 с `coverage` `Schedule` = `Partial`; число без пометки неполноты не выдаётся | I |
| 4 | 100 / 40 / 60 | план 100, исполнено 40 | `assigned` 100, `executed` 40, `remaining` 60 | U, I |
| 5 | Завершение | план 100, исполнено 40, план завершён | `assigned` 100, `executed` 40, `cancelled` 60, `remaining` 0 | U, I |
| 6 | Переплата при исполнении (R4) | план 100, исполнение суммой 120 (`ExecutePlannedOccurrence` с `amount = 120`, без правки) | `overpaid` 20, `remaining` 0; 100 + 20 = 120 + 0 + 0 | U, I |
| 7 | Кредит, тождество (C3) | кредит 1000, график 2 × 700, оплачено 1000 | пункт 2: `originalAmount` 700, `assigned` 300, `overLimit` 400; итог `assigned` 1000 = `executed` 1000; `active` 1000; `loanOverLimit` 400 | U, I |
| 8 | Кредит 2 × 700, оплачено 700 | — | `remaining` 300 (пункт 2), `overLimit` 400 | U, I |
| 9 | Кредит, график 700, без оплат | — | позиция `LoanUnscheduled`: `assigned` 300, `remaining` 300, без даты; `Forecast` — `Partial` | U, I |
| 10 | Кредит, график 700, оплачено 850 | — | пункт: `executed` 700; `LoanUnscheduled`: `assigned` 300, `executed` 150, `remaining` 150 | U, I |
| 11 | Резервы сейчас (R9) | cash 1000, резерв 400 на счёте области | `position`: cash 1000, reserved 400, free 600; `free` = `total-amount.freeAmount` | I |
| 12 | Мост остатков (R6) | счёт EUR; закрытие 30.11 — 1000 EUR, курс 1.10; расход 100 EUR 03.12 по курсу 1.10; курс на `asOf` 1.20; план расхода 100 EUR 20.12 | `cashStart` 1100; `actual.expenseHistorical` 110; строка сверки `Revaluation` +90; `cashNow` 1080; `forecast.expense` 120; `cashEnd` 960; `actual.expense` (Latest) 120, `expectedExpense` 240 | U, I |
| 13 | Обычный расход | cash 1000, резерв 400, план расхода 200 без связи с фондом | конец: cash 800, reserved 400, free 400, `reserveRelease = NotLinked` | U, I |
| 14 | Неизвестный источник (R14, C1) | cash 1000, резерв 400 фонда, связанного с кредитом; пункт графика этого кредита 200 в периоде | конец: cash 800, reserved 400, free 400; `reserveRelease = UnknownSource`; `uncertainReleases[0].potentialRelease` 200 (free в диапазоне 400…600); `reserveNotReleasedAssumption = true`; `FreeBalance` — `Partial` | I |
| 15 | Освобождение из фонда (C1) | синтетическое движение 200 с заданными фондом и счётом; cash 1000, резерв фонда 400 на этом счёте | cash 800, reserved 200, free 600, `Released` | **только U** (недостижимо в базовом режиме через API) |
| 16 | Последовательное освобождение (C1) | синтетические два движения по 300 с заданными фондом и счётом, резерв 400 | освобождение 300, затем 100; суммарно 400, не 600 | **только U** |
| 17 | История 1000 → 1230 | закрытие 1000, новый счёт с `InitialBalance` 200, доход 100, расход 50, корректировка −20, внутренний перевод | закрытие 1230; доходы 100, расходы 50; строки сверки `OpeningBalancesOfNewAccounts` +200, `DeltaAdjustments` −20 (итого +180) | U, I |
| 18 | Ожидаемые итоги | факт расхода 800, прогноз расходов 1015, `cashNow` 1200, прогноз доходов 4000 | `expectedExpense` 1815; `cashEnd` 4185 | U, I |
| 19 | Старая просрочка (R3, R7) | неисполненный плановый расход 50 с `effectiveDate = asOf − 400`; неоплаченный пункт кредита 70 с `dueDate = asOf − 500` | 50 — только в `forecast.overdueBeyondWindow`, не в `forecast.expense`/`expectedExpense`/`cashEnd`, `Forecast` — `Partial`; 70 — в траектории на `asOf` | U, I |

## Состояние реализации

На 2026-12-06 реализован только P0 (этот ADR, контракт в `openapi.yaml`, раздел `api-design.md`, план в `PROGRESS.md`). Кода нет. Порты §8, `SnapshotQueryBehavior`, `TimeProvider`, эндпоинт, экраны — этапы P1–P3; ADR обновляется по факту реализации.

## Ожидает решения владельца (расширенный режим «С учётом бюджетов и накоплений»)

Варианты из issue #58, §3 и реестра P0. **Не приняты**: это предложенные варианты, а не решения; в контракте режим `Extended` отсутствует до решения; базовый режим от них не зависит. Спрошено у владельца 2026-12-06, ответа нет. Реализация B1–B3 (P2.5) заблокирована до записи ответа в этот ADR.

| ID | Вопрос | Предложенный вариант (вынесен владельцу) | Что доступно до решения |
|---|---|---|---|
| B1 | Бюджетная оценка расходов | Учитываются **все бюджеты месяца**; если на одну категорию есть лимиты в разных валютах (конфликт валют), категория **остаётся без оценки** (конфликт показывается, лимиты не суммируются); добавочная оценка = `max(0, лимит − факт − ожидаемое)`, где факт — расходы категории в месяце, ожидаемое — ещё ожидаемые расходы категории в том же кассовом месяце, всё в области и на единой базе курсов. Отсутствие лимита — «не запланировано», а не 0. **Уточнение к вопросу (ревью R18):** у будущих пунктов графика кредита нет `OperationTypeId`, а факты-платежи в бюджет входят. Предлагаемое определение конфликта: категория «содержит кредитные платежи», если тип хотя бы одного засчитанного платежа кредита входит в категорию; тогда оценка категории помечается конфликтом и не добавляется | Лимит, факт, остаток, сопоставимые плановые расходы — отдельно (`budgets`, только аналитика) |
| B2 | Недатированная бюджетная оценка в дневном прогнозе | **Только месячная оценка без распределения по дням**: дневной график показывает базовую траекторию, матрица — оценочное закрытие месяца, переносимое в оценочный старт следующего; сценарий распределения не вводится | Дневной прогноз только по датированным движениям |
| B3 | Планируемые пополнения фондов | **План резервирования** с суммой, датой, повтором и счётом, отдельно от расхода; `ReserveDelta` уменьшает free, cash не меняет; способ хранения — **отдельным ADR**. **Уточнение к вопросу (ревью R17):** `ReservationPolicy` проверяет свободные средства счёта **сейчас**; для будущей даты нужен новый критерий обеспеченности — прогнозный free счёта на конец дня и порядок нескольких резервов одной даты. Это решение владельца, а не «действующее правило» | Цель, резерв, свободно, дефицит; освобождение — только при доказуемой связи (§7: в базовом режиме не моделируется) |
| B4a | Привязка уже созданной операции к наступлению | **Без привязки существующей операции**; при исполнении — явное предупреждение «будет создана новая операция» | Существующая команда исполнения с предупреждением |
| B4b | Старая просрочка (старше 366 дней) в траектории | **Окно 366 дней сохраняется**, старая просрочка — отдельной суммой (`forecast.overdueBeyondWindow`, §2) | То же (это и есть совместимая политика) |

Issue не закрывается, пока расширенный режим не реализован или явно не исключён владельцем.

## Открытые вопросы

Вопросы владельцу Q2–Q4 из независимого ревью постановки (§5 ревью), заданы 2026-12-06, ответа нет. Это **не принятые решения**: **до ответа реализуется вариант A**, ответ API и UI помечают его допущением там, где он влияет на числа. Буквы вариантов — как в вопросе, отправленном владельцу.

- **Q1 снят 2026-12-06.** Вопрос (ревью C2) исходил из того, что курса USDT в сервисе нет; это неверно — курс USDT есть в Frankfurter v2, приложение криптовалюты не фильтрует (§4, поправка в `docs/reviews/issue58-spec-review.md`). Вопрос владельцу не нужен.
- **Q2. Число в карточке «Запланировано» Обзора** (ревью C3). A — `active` (назначено − отменённая часть; совпадает с оракулом 1815 и `netPlannedFlow`), полное расписание — в детализации. B — полное расписание (`assigned`, включая пропущенное) и рядом «из них отменено». **До ответа — A.** Определения показателей (§5) от ответа не зависят — меняется только, что вынесено на первый уровень.
- **Q3. Прошлые неисполненные наступления завершённого плана** (ревью R5). `OccurrenceProjector` для завершённого плана отдаёт только наступления с исполнениями; неисполненные и непропущенные наступления до `FinishedAt` пропадают из `assigned`/`cancelled` прошлых месяцев. A — не показывать, как сейчас, и записать это известным ограничением реконструкции истории. B — показывать наступления `(StartDate … FinishedAt]` как назначенные и отменённые. **До ответа — A**; `assumptions[]` содержит строку об ограничении, если в периоде есть завершённые планы.
- **Q4. Прогноз на Dashboard** (ревью R8). A — оставить старый `cash-flow-forecast` с подписью горизонта (§10). B — перевести Dashboard на новую read model (конец текущего месяца). **До ответа — A.**
- **О2 (не вопрос владельцу, уточнение текста UI).** Наступление, исполненное из кошелька вне выбранной области `Wallets`: расписание области покажет «исполнено», а факт области — нет. Это следует из issue (§2) и не меняется; нужен явный текст в UI.

## Приложение. Черновик сценария для `user-scenarios.md` (ревью R11)

В `user-scenarios.md` нет UC для планирования (§8 перечисляет его вне первого этапа), а постановку #58 писал ассистент, не владелец. Поэтому UC в требования переносится **после ответов на Q2–Q4**; до этого эталоном для `ux-parity-reviewer` служит этот черновик вместе с §5, §11, §12 и `api-design.md`.

**UC-34 (черновик). Финансовый план на период.** Actor: User.
- *Основной поток.* Пользователь открывает «Планирование» (`/planning`, Обзор). Видит период (по умолчанию текущий месяц), валюту расчёта (по умолчанию валюта основного кошелька) и область кошельков (по умолчанию «в общей сумме»). На первом уровне: запланировано доходов и расходов (активный план, Q2-A), исполнено и осталось, чистый плановый поток, факт периода, ожидаемый итог доходов и расходов, денежный и свободный остаток сейчас и на конец периода, минимум и дата первого кассового разрыва. Каждое число раскрывается до позиций (план, наступление, пункт графика кредита, операция).
- *Альтернативы.* (а) Выбран другой месяц или горизонт 1/3/6/12 — матрица месяцев с теми же определениями; соседние месяцы сходятся по границам. (б) Выбрана другая валюта или область — меняются только явно подписанные показатели. (в) Нет курса для части сумм на нужную дату — показатели помечены «неполные», видна исключённая исходная сумма (§4). (г) Есть просрочка — видна отдельно, старше 366 дней — отдельной суммой вне прогноза. (д) Есть кредит с графиком больше или меньше суммы кредита — видна часть сверх суммы и обязательство без даты. (е) Есть фонд, связанный с кредитом, — свободный остаток помечен допущением «резерв не высвобожден» и показан диапазон. (ж) Исполнение наступления из календаря предупреждает, что будет создана новая операция (B4a). (з) Прошедший месяц — факт и реконструкция расписания, резерв и свободный остаток «недоступно».
- *Ошибки.* Нет основного кошелька — сообщение и ссылка на кошельки; ошибка одного источника видна и не подменяется нулями.

## Последствия

- Пользователь видит в «Планировании» полные назначенные доходы/расходы (включая кредит и исполненное), исполнено/осталось, факт, ожидаемый итог и прогнозный cash/free в одной валюте; каждая сумма раскрывается до позиций.
- Reporting получает два новых прямых источника (Operations, Budgeting) и семь новых портов у владельцев (§8); правила остаются у владельцев.
- Известные ограничения базового режима: моделируемое снятие резерва не выполняется (§7, консервативный `free`); параллельный план «платёж по кредиту» задваивается по выбору пользователя (§6 п. 8); суммы в валюте, для которой нет курса на нужную дату, исключаются с пометкой `Partial` (§4); прошлые неисполненные наступления завершённых планов не реконструируются (Q3-A).
- Ответ для 12 месяцев может содержать сотни позиций; чтение пакетное, без хранения. Если объём станет проблемой — параметр детализации добавляется аддитивно.
- Старый прогноз живёт параллельно до перевода клиентов.

## Отклонённые варианты

- **Агрегат/таблица `FinancialPlan` или материализованные наступления.** Дублирует источники истины, требует синхронизации при каждом изменении факта, плана, графика; запрещено постановкой.
- **Расширить существующие порты (`ListExpectedAsync`, `ListUnpaidScheduleItemsAsync`, `ListInRangeAsync`).** Меняет поведение для текущих потребителей (прогноз, ближайшие платежи, Budgeting, Funds).
- **Считать итоги на клиенте из `/planned-occurrences` и `/loans`.** Так сделано сейчас и даёт неверные суммы (разные валюты, кредиты вне итогов); финансовая математика должна быть на backend.
- **Прямой SQL Reporting к схемам модулей.** Нарушает ADR-0001 и дублирует правила расписания/кредита/резерва.
- **Эвристическое сопоставление ручных операций с планами.** Ложные совпадения скрывают реальные обязательства; запрещено постановкой.
- **Один `LatestRateConverter` со счётчиком пропусков.** Не даёт исходных сумм и идентификаторов исключённых позиций.
