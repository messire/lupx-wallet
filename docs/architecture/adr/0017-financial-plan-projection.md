# ADR-0017: Единый финансовый план — read model `FinancialPlanProjection` в Reporting

## Статус

> **Частично заменяется:** §2 (UTC today заменяется бизнес-датой R0 #84), §3 дополнен областью `SpendableIncluded` и §5/§10 переведены на общие примитивы Reporting (R1a #77, [ADR-0021](./0021-reporting-shared-projection-primitives.md); legacy-область и формулы не изменились), §1 (запрет агрегата), §6 п.7–8 (дубли), §7 (освобождение резерва), §10 (разные прогнозы), §11 (навигация), §13 (кредит/пересечения бюджетов), §14 (исполнение и порядок резервов). Read model и остальные инварианты сохраняются. См. [ADR-0020](./0020-integrated-financial-planning.md#7-замена-конкретных-правил). До соответствующего этапа действует текущая реализация; заменённые правила не переносить в новый код.


**Принято — 2026-12-06** ([issue #58](https://github.com/messire/lupx-wallet/issues/58) «единое финансовое планирование»). Прогноз один: датированные планы и графики кредитов, оценка расходов по бюджетам (§13) и планы резервирования фондов (§14). Правило бюджетов задал владелец 2026-12-06; остальные решения приняты по постановке и здравой логике (раздел «Принятые решения»). Открытых вопросов нет.

Учтено независимое ревью постановки [reviews/issue58-spec-review.md](../../reviews/issue58-spec-review.md) (C1–C3, R1–R18); соответствие находок разделам этого ADR — там же.

Дополняет [ADR-0010](./0010-financial-planning.md) §7 (Reporting — прогноз и свободные средства): `CashFlowForecast` остаётся для совместимости, рядом появляется сводка финансового плана; §4 ADR-0010 (фонды) дополняется планами резервирования (§14). Опирается на [ADR-0001](./0001-modular-monolith.md) (порты, способ 3), [ADR-0004](./0004-currencies-and-exchange-rates.md) §8–§9 (курсы, исключения), [ADR-0005](./0005-money-precision.md) (строки), [ADR-0012](./0012-multi-currency-wallets.md)/[ADR-0013](./0013-accounts-implementation.md) §6 (счета, кросс-курсы), [ADR-0014](./0014-unified-transaction-with-postings.md) §4 (смысл факта — `Kind`), [ADR-0015](./0015-ui-v3-theme-system.md) (слоты тем). Контракт — [openapi.yaml](../../api/openapi.yaml) `GET /reporting/financial-plan`, правила — [api-design.md](../../api/api-design.md) «Финансовый план». План работ — [PROGRESS.md](../../PROGRESS.md), «Issue #58».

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

`FinancialPlanProjection` — вычисляемая read model модуля Reporting (Application), отдаётся `GET /reporting/financial-plan`. Нет агрегата `FinancialPlan`, нет таблиц итогов, материализованных наступлений и нового модуля. Источники истины не меняются: Wallets (счета, признак «в общей сумме»), Operations (транзакции и проводки), Planning (правила и наступления), Debts (графики и оплаты кредитов), Funds (аллокации, планы резервирования), Budgeting (лимиты, категории, факт исполнения), ExchangeRates (курсы), BalanceHistory (остатки на дату). Правила расписания, кредита, исполнения и фонда считаются **в модулях-владельцах** и приходят готовыми через новые узкие read-only порты (§8); Reporting их не дублирует, а только оценивает в валюте расчёта, распределяет по датам и складывает. Вся финансовая математика — на backend; UI форматирует ответ (ADR-0011 п. 9 действует).

Три измерения считаются раздельно и не подменяют друг друга:
1. **Расписание** — что назначено на период по дате наступления (`effectiveDate` плана, `dueDate` пункта графика).
2. **Факт денежного потока** — реальные транзакции по `operationDate`.
3. **Прогноз остатка** — сегодняшний фактический баланс плюс ещё не учтённые будущие движения по кассовой дате.

### 2. Период, даты и часы

- **`asOf`** — одна дата на запрос. *С R0 (#84, [ADR-0020](0020-integrated-financial-planning.md) §1): бизнес-дата из `IBusinessDateProvider` (часовой пояс пользователя + `TimeProvider`); «UTC» ниже и «существующие порты со своим сегодня» устарели — все они получают ту же бизнес-дату.* Исходная редакция: сегодня UTC, взятое один раз из `TimeProvider` (`TimeProvider.System` регистрируется в Host как singleton; в интеграционных тестах подменяется через `WebApplicationFactory`, в unit-тестах калькулятор получает `asOf` параметром). Реализовано в P1.7 (§9).
  - Все **новые** порты (§8) получают `asOf` параметром и не обращаются к `DateTime.UtcNow` и к статическим «сегодня» модулей: просрочка (`IsOverdue`), статус наступления, «ожидаемо/просрочено» пункта графика считаются относительно переданного `asOf`. Для Planning — перегрузка `PlannedOccurrenceReader` с `asOf` (`OccurrenceProjector.Project` уже принимает дату снаружи); для Debts — новый метод калькулятора с `asOf`.
  - **Существующие** порты и обработчики (`ListExpectedAsync`, `ListUnpaidScheduleItemsAsync`, `DebtsDtoMapper.Today()`, `LatestRateConverter`, `OperationDateValidator`) сигнатуры и своё «сегодня» не меняют; новая проекция их не вызывает. Поэтому около полуночи UTC признаки разных источников в одном ответе не расходятся: все они считаются от одного `asOf`.
  - Оракулы интеграционных тестов задают `asOf` явно (подменённое время), не зависят от даты прогона.
- **Период** `[from, to]`, обе границы включительно. По умолчанию — текущий календарный месяц. Длина не больше 366 дней (12 календарных месяцев с високосным годом); `to` не позже `asOf + 731` дня (тот же предел, что у `GET /planned-occurrences`). Нарушение — `400`.
- **Месяцы матрицы** — календарные месяцы, пересекающиеся с периодом; крайние обрезаются по `from`/`to`.
- **Положение периода** (`timeframe`): `Past` (`to < asOf`), `Current` (`from ≤ asOf ≤ to`), `Future` (`from > asOf`). То же — у каждого месяца.
- **Дата наступления и кассовая дата.** Позиция расписания относится к месяцу по `effectiveDate` (перенос 31.12 → 02.01 переносит наступление в январь; ключ `(plannedTransactionId, occurrenceDate)` прежний). В прогнозе ещё не исполненная позиция с датой раньше `asOf` (просрочка) получает `projectionDate = asOf` ровно один раз; в расписании она остаётся в месяце своей `effectiveDate` и отдельно показывается как просрочка. В прошедший месяц сегодняшняя просрочка не попадает.
- **Просрочка без ограничения давности.** Вся неисполненная просрочка — ожидаемые наступления активных планов и неоплаченные пункты графиков неотменённых кредитов с датой раньше `asOf`, какой бы старой она ни была, — входит в прогноз на `asOf` ровно один раз: в траекторию (`cashEnd`, `minCash`, `forecast.days`), в `forecast*` (`carriedOverdue*`) и в `expected*` периода, который содержит `asOf`. Окна 366 дней у проекции нет. Просрочка с датой раньше `from` читается портом `IPlanScheduleSource.ListOutstandingBeforeAsync(from, asOf)` (§8). Старый `GET /reporting/cash-flow-forecast` своё окно сохраняет (§10).
- **Факт** — `operationDate ∈ [from, min(to, asOf)]`. Будущих фактов не бывает (`OperationDateValidator`), новая проекция этот инвариант не ослабляет.

### 3. Область кошельков (`scope`)

- **`IncludedInTotal` (по умолчанию)** — кошельки с признаком «в общей сумме», архивные счета включаются (К8). Плановые операции без кошелька и платежи по кредитам входят в траекторию, как в `cash-flow-forecast` (у кредита нет кошелька), и помечаются «кошелёк не задан». Планы, привязанные к кошелькам вне области, в траекторию не входят и показываются отдельным подытогом `outsideScope` расписания.
- **`AllWallets`** — все кошельки.
- **`Wallets`** + `walletIds[]` — выбранные кошельки. Плановые операции без кошелька и платежи по кредитам **не приписываются** выбранным кошелькам: они в отдельной сумме `unassigned` (расписание и прогноз), в траекторию области не входят; дефицит по ним — «не определено».
- **`SpendableIncluded`** (R1a, ADR-0020 §3, [ADR-0021](./0021-reporting-shared-projection-primitives.md)) — неархивные счета неархивных кошельков «в общей сумме»; архивный счёт включённого кошелька не входит в cash/reserved и в факт (по счёту первой проводки). Правила `IncludedInTotal` не изменились.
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
- **Полнота по метрике.** У итогов периода и каждого месяца — `coverage[]`: `Complete` / `Partial` (есть исключения, недатированные обязательства, нераспределённые суммы; допущение «резерв не высвобожден» само по себе `Partial` не даёт — это флаг `reserves.reserveNotReleasedAssumption` и строка `assumptions[]`, ревью #58 R6) / `Unavailable` (например, исторический резерв). Недостающая сумма ≠ 0; при `Partial` UI не показывает «денег хватает».
- **Тексты для UI.** `assumptions[]` и `coverage[].reasons` — короткие подписи (не больше 8 слов) без поясняющих абзацев и служебных ссылок на ADR (ревью #58, UX-02); подробности — в этом ADR и `api-design.md`.
- **Деньги** — строки произвольной точности (ADR-0005); округление только при показе; сверка — по неокруглённым значениям.

### 5. Формулы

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

**Что показывается где.** Карточка первого уровня Обзора «Запланировано доходов/расходов» и оракул «план расходов 1815» — `active`; `assigned`, `cancelled`, `loanOverLimit` — в детализации («полное расписание», «отменено», «сверх суммы кредита»). Совпадает с `netPlannedFlow`.

Отменённые повторы завершённых планов **не реконструируются**: завершённый план даёт только наступления с исполнениями (действующее поведение `OccurrenceProjector`) и сохранённые пропуски; прошлые неисполненные наступления до `FinishedAt` не показываются (как сейчас); если в периоде есть завершённые планы, `assumptions[]` содержит строку об этом.

**Факт** (`operationDate ∈ [from, min(to, asOf)]`, неудалённые транзакции, кошелёк проводок в области):

| Показатель | Формула |
|---|---|
| `actualIncome` / `actualExpense` | сумма транзакций `Kind = Income` / `Expense` — сумма транзакции один раз (`OperationId`), не сумма проводок; база `Latest` (сопоставимо с планом) |
| `actualIncomeHistorical` / `actualExpenseHistorical` | то же по курсу на дату операции |

Переводы, `DeltaAdjustment`, `StatedBalanceCorrection` — не доход/расход (ADR-0014). Операция, связанная одновременно с планом, кредитом и фондом, — один факт. Связь факта с планом (`actual.items[].plannedTransactionId`/`occurrenceDate`) берётся из засчитанных исполнений по операциям журнала (`IPlanScheduleSource.ListExecutionLinksAsync`), поэтому операция периода, исполнившая наступление вне периода (до `from` полностью или досрочно после `to`), не выглядит фактом без плана (ревью #58, R2). Расход без плана входит в факт, но не в исполнение чужого плана. Совпадение названия или суммы ничего не связывает.

**Прогноз** (движения с `projectionDate ∈ [max(from, asOf), to]`):

| Показатель | Формула |
|---|---|
| `forecastIncome` / `forecastExpense` | сумма `remaining` позиций по `projectionDate` (вся просрочка — на `asOf`, §2), включая плановые операции без кошелька при `IncludedInTotal`/`AllWallets` и пункты графиков кредитов |
| `budgetExpense` | Σ дневных долей оценок по бюджетам (§13) с датой в `[max(from, asOf), to]` |
| `plannedReserve` / `plannedReserveShortfall` | Σ покрытой части / дефицита наступлений планов резервирования (§14) с датой в `[max(from, asOf), to]`; `cash` не меняют |
| `expectedIncome` | `actualIncome + forecastIncome` (база `Latest`) |
| `expectedExpense` (ожидаемый итог периода) | `actualExpense + forecastExpense + budgetExpense` (база `Latest`); оценка по бюджетам — отдельной строкой |

`forecast*` не содержит уже исполненного: исполнение уменьшает `remaining` по связи, поэтому полученный доход не прибавляется второй раз, оплаченный расход не вычитается второй раз. Ручная операция без связи план не закрывает (лишнее ожидаемое движение объясняется в UI, эвристического сопоставления нет). Разница `expectedIncome − expectedExpense` не равна изменению остатка при переводах через границу области, переоценке и корректировках.

**Остатки:**

| Показатель | Формула |
|---|---|
| `cashNow` | Σ текущих балансов счетов области × `Latest` |
| `cashStart` | `Past`/`Current`: историческое закрытие дня `from − 1` (по курсам этой даты; счёт до `AccountingStartDate` — 0). `Future`: прогнозное закрытие `from − 1` = `cashNow` + движения `[asOf, from − 1]` на базе `Latest` |
| `cashEnd` | `Past`: историческое закрытие `to`. `Current`/`Future`: `cashNow + Σ forecast inflows − Σ forecast outflows − Σ долей бюджетов` за `[asOf, to]` |
| `minCash`, `minCashDate`, `firstNegativeCashDate` | по остаткам на **конец дня** траектории начиная с точки `asOf` (не внутридневная гарантия); старт траектории показывается |
| `reservedNow` | Σ аллокаций активных фондов на счетах области × `Latest` — **та же область и те же исключения счетов, что у `cashNow`**: счёт без курса исключается вместе со своим резервом (как в `GetTotalAmountQuery`), счета кошельков вне области не учитываются. Поэтому при `scope = IncludedInTotal` `freeNow = GET /reporting/total-amount → freeAmount` (без `date`) |
| `reservedStart` / `reservedEnd` | `Future`/`Current` конец: `reservedNow + Σ покрытых плановых резервов (§14) − Σ смоделированных освобождений (§7)` до точки; историческое значение — `null` (`Unavailable`), история резервов не хранится |
| `freeNow`, `freeStart`, `freeEnd`, `minFree` | `cash − reserved` в той же точке; `null`, если `reserved` недоступен |

Соседние месяцы сходятся по границам: `cashStart` месяца = `cashEnd` предыдущего на одной базе; для границы «прошлое → текущее» разница баз — переоценка в сверке.

**Мост остатков для периода, пересекающего `asOf`** (`Current` и матрица через сегодня). Старт — историческое закрытие по курсам дня `from − 1`, конец — прогноз по `Latest`; формулу одной базы `cashEnd = cashStart + inflows − outflows` к такому периоду не применяют. Вместо неё — явная цепочка:

`cashStart (Historical, курсы from − 1)` → `+ actualIncomeHistorical − actualExpenseHistorical + Σ строк сверки [from, asOf]` (включая `Revaluation` до курсов `asOf`) `= historicalClose(asOf) = cashNow (Latest)` → `+ forecastIncome − forecastExpense − budgetExpense` (`[asOf, to]`, `Latest`) `= cashEnd`.

Равенство `historicalClose(asOf) = cashNow` следует из определения `Latest` (§4); чтобы оно выполнялось и когда история курсов отстаёт от последней котировки или расходится с ней, закрытие дня `asOf` в сверке оценивается по `Latest` (тем же курсом, что `cashNow`), а разница с историческим курсом попадает в `Revaluation` (ревью #58, R1). `otherCashChanges` текущего периода = Σ строк сверки, переоценка в нём видна отдельной строкой. `Revaluation` по каждой валюте `c` считается как остаток тождества: `close_c × r_c(asOf) − open_c × r_c(from − 1) − Σ движений_c × r_c(дата движения)`; поэтому необъяснённое расхождение остаётся только в валюте счёта (`Unexplained`). Для `Future` старт и конец — на одной базе `Latest`, формула одной базы верна. Оракул — §12, п. 12.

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
8. **Известное ограничение (двойной счёт по выбору пользователя).** Пользователь может сам завести плановую операцию «платёж по кредиту» параллельно с `Loan`. Связи нет, поэтому такой платёж войдёт в расписание и прогноз дважды. Эвристика (по названию, сумме, дате, типу операции) **не применяется**. В UI допустимо пояснение в детализации без автоматического исключения; отдельного правила нет.
9. **Статусы пункта — два набора.** Проекция считает статус пункта по ограниченной сумме (`executed_i ≥ payable_i` → оплачен; `payable_i = 0` → `OverLimit`, весь пункт сверх суммы кредита). Страница кредита по-прежнему показывает статусы `LoanScheduleCalculator.Evaluate` по исходной сумме (второй пункт 700 при оплаченных 1000 из 1000 там `Partial`/`Overdue`, в Планировании — оплачен, 400 сверх суммы). Поведение страницы кредита в рамках #58 **не меняется**; порт отдаёт оба статуса (`Status` по ограниченной сумме, `OriginalStatus` как в `Evaluate`), Планирование подписывает свой как «в пределах суммы кредита». Перевод страницы кредита на ограниченный статус — отдельное изменение поведения, не входит в P1–P3.

Примеры issue: кредит 1000, график 2 × 700, оплачено 700 → ожидается 300, `overLimit` 400. График 700 без оплат → 300 без даты. График 700, оплачено 850 → по графику 700, без графика оплачено 150, осталось 150.

### 7. Резервы и свободный остаток

- `cash` — деньги на счетах; `reserved` — активные аллокации; `free = cash − reserved`. Отложенное — не расход. Цель фонда, остаток долга, сумма кредита из `cash` не вычитаются (платежи кредита уже в графике). Цель, остаток до цели, зарезервировано, дефицит обеспечения показываются отдельно (`reserves.funds[]`).
- **Моделируемое освобождение** — только если для прогнозного платежа по существующим правилам определены связь с фондом (фонд расхода или фонд, связанный с кредитом) **и** счёт списания с суммой. Тогда: не больше остатка моделируемой аллокации этого фонда на этом счёте; виртуальная аллокация уменьшается последовательно по платежам в порядке `projectionDate`; несколько фондов — oldest-first (`CreatedAt`), как `ReleaseLinkedReserveCommand`. Один остаток не освобождается дважды (резерв 400, платежи 300 и 300 → 300 и 100). Расчёт — чистая функция Reporting над данными порта Funds; аллокации не меняются.
- **Правило (консервативный `free`).** Текущая модель данных такого прогнозного платежа **не даёт**: у `PlannedTransaction` нет `FundId`/`LoanId` (есть только `WalletId?`), у `Loan` и пунктов графика нет кошелька/счёта (кошелёк есть только у факта платежа), а `Fund.ReleaseForPayment` требует счёт. Поэтому **при текущих данных моделируемое снятие резерва не выполняется никогда**, статус `Released` в ответе API не появляется, эвристики («счёт, где лежит резерв фонда», «основной кошелёк») запрещены:
  - платёж кредита, с которым связан активный фонд (`Fund.LinkedLoanId`), — `reserveRelease = UnknownSource`; резерв не уменьшается; `free` — консервативная сценарная оценка с допущением «резерв не высвобожден» (`reserves.reserveNotReleasedAssumption = true`, строка в `assumptions[]`, метрика `FreeBalance` из-за допущения не становится `Partial` — суммы полные, `Partial` только при исключениях и нераспределённых суммах; ревью #58, R6);
  - в `reserves.uncertainReleases[]` — платёж, фонды и **верхняя граница** возможного освобождения: последовательно по платежам в порядке `projectionDate`, oldest-first, не больше суммы аллокаций фонда на счетах области и не больше суммы платежа. UI показывает её как диапазон `free … free + potentialRelease`, но не как гарантию;
  - обычный плановый расход резерв не трогает (`NotLinked`).
- **Где проверяется механизм освобождения.** Последовательное освобождение (не больше остатка виртуальной аллокации, oldest-first, без повторного освобождения) — чистая функция Reporting. Её оракулы («подтверждённый расход 200 из фонда → cash 800 / reserve 200 / free 600», «резерв 400, платежи 300 и 300 → 300 и 100») проверяются **unit-тестами чистого калькулятора на синтетических входах** (движение с заданными фондом и счётом), а не через API и не на реальных данных (§12). В API `Released` появится, только когда у прогнозного платежа будет известен счёт списания (например, «кошелёк оплаты по умолчанию» у кредита — изменение модели данных, в #58 не делается). Планы резервирования (§14) резерв только увеличивают и счёт платежа не задают.
- **Реализация (P2.4, инженерные уточнения).** `reserves.funds[]` — все активные фонды oldest-first: `target`/`remainingToTarget` — в валюте фонда (оценка `Latest`), `reserved` — все аллокации фонда в валюте фонда (аллокация на счёте другой валюты — через последние курсы; без курса — `exclusions[]` `FundAllocation`, `ReservedBalance` — `Partial`), `reservedInScope` — аллокации на счетах области в валюте расчёта, `null`, если у части из них нет курса (такой счёт исключается вместе с резервом, как у cash). Верхняя граница `uncertainReleases[].potentialRelease` считается `ReserveReleaseSimulator` над резервом области каждого связанного фонда (в валюте расчёта, один виртуальный счёт на фонд): последовательно по `projectionDate`, oldest-first, не больше суммы платежа и остатка резерва; сам резерв в траектории не уменьшается. Для полностью прошедшего периода блок `available = false`, `funds`/`uncertainReleases` пусты. `plannedReserves` — с P2.5 (§14).
- **Порты Funds** (§8): `IFundReservesSource` — для `reserves.funds[]` (цель, остаток до цели, резерв по счетам области), верхней границы `uncertainReleases` и свободного остатка счёта при покрытии планов резервирования; `IFundReservePlansSource` — наступления планов резервирования (§14).
- **Плановые пополнения фонда** — планы резервирования (§14): увеличивают `reserved`, уменьшают `free`, `cash` не меняют; непокрытая часть — дефицит, а не резерв.
- Дефицит `cash` и `free` прогнозируется раздельно (`firstNegativeCashDate`, `firstNegativeFreeDate`).

### 8. Новые узкие read-only порты (способ 3 ADR-0001)

Порт объявляет модуль-владелец в `<Module>.Application/Abstractions/Integration/`, реализует в `<Module>.Infrastructure/Integration/`, регистрирует в своём `Add<Module>Module`; Reporting.Application получает ссылки на Application-проекты Operations и Budgeting (циклов нет: ни один модуль не ссылается на Reporting). Существующие порты и их поведение не меняются. Все методы пакетные (без N+1); методы, результат которых зависит от «сегодня» (просрочка, статусы), принимают `asOf` параметром.

| Порт (модуль) | Метод | Возвращает |
|---|---|---|
| `IPlanScheduleSource` (Planning) | `ListScheduleAsync(DateOnly from, DateOnly to, DateOnly asOf, CancellationToken)` | `PlanScheduleItem`: `PlannedTransactionId`, `OccurrenceDate`, `EffectiveDate`, `OperationTypeId`, `Direction`, `CurrencyId`, `WalletId?`, `PlanStatus` (`Active`/`Finished`), `OccurrenceStatus`, `PlannedAmount`, `ExecutedAmount`, `ExpectedAmount`, `CancelledAmount`, `OverpaidAmount`, `IsOverdue`, `IsMoved`, `IsAmountChanged`, `Executions[]` (`OperationId`, `Amount`, `IsCounted`). Все планы (активные и завершённые), все статусы, по `effectiveDate`; через `PlannedOccurrenceReader`/`OccurrenceProjector` с переданным `asOf` |
| | `ListOutstandingBeforeAsync(DateOnly before, DateOnly asOf, CancellationToken)` | те же записи активных планов с `ExpectedAmount > 0` и `EffectiveDate < before` без нижней границы (чтение от `StartDate` планов) — просрочка до начала периода, переносится на `asOf` (§2) |
| | `ListExecutionLinksAsync(IReadOnlyCollection<OperationFact> operations, CancellationToken)` (ревью #58, R2) | `PlanExecutionLink`: `OperationId`, `PlannedTransactionId`, `OccurrenceDate` — засчитанные исполнения данных операций (операция не удалена, вид и валюта соответствуют плану), где бы ни было наступление; ровно один запрос при любом входе |
| `ILoanScheduleSource` (Debts) | `ListLoanSchedulesAsync(DateOnly asOf, CancellationToken)` | `LoanScheduleView`: `LoanId`, `Name`, `CreditorId`, `CreditorName`, `CurrencyId`, `AmountToRepay`, `Status` (`Active`/`Repaid`/`Cancelled`), `CountedPaid`, `Payments[]` (`OperationId`, `Amount`, `IsCounted`), `Items[]` (`Position`, `DueDate`, `Amount` (исходная), `PayableAmount`, `OverLimitAmount`, `PaidAmount`, `RemainingAmount`, `CancelledAmount`, `Status` (по ограниченной сумме), `OriginalStatus` (как `Evaluate`), `IsOverdue` относительно `asOf`), `UnscheduledAmount`, `UnscheduledPaid`, `UnscheduledRemaining`, `OverpaidAmount` — все кредиты, включая погашенные и отменённые (§6) |
| `IFundReservesSource` (Funds) | `ListActiveFundReservesAsync(CancellationToken)` | `FundReserveView`: `FundId`, `Name`, `CurrencyId`, `TargetAmount`, `RemainingToTarget`, `LinkedLoanId?`, `CreatedAt`, `Allocations[]` (`WalletId`, `AccountId`, `CurrencyId`, `Amount`) — порядок `CreatedAt` |
| | `ListSpendingLinksAsync(IReadOnlyCollection<OperationId> operationIds, CancellationToken)` (P2.6) | `FundSpendingLink`: `OperationId`, `FundId` — какие из операций являются тратами фонда (любой статус фонда), для `actual.items[].fundId`; ровно один запрос |
| `IOperationLedgerLookup` (Operations) | `ListLedgerAsync(DateOnly from, DateOnly to, CancellationToken)` | `OperationFact` (существующая запись) всех видов, включая `Transfer` и `StatedBalanceCorrection`, неудалённые, `from ≤ OperationDate ≤ to`, с проводками |
| `IWalletScopeSource` (Wallets) | `GetWalletsWithAccountsAsync(CancellationToken)` | кошельки (`WalletId`, `Name`, `DisplayCurrencyId`, `IncludeInTotal`, `IsPrimary`, `IsArchived`) со счетами (`AccountId`, `CurrencyId`, `InitialBalance`, `CurrentBalance`, `AccountingStartDate`, `IsArchived`) |
| `IAccountClosingBalancesLookup` (BalanceHistory) | `GetClosingBalancesAsync(IReadOnlyCollection<AccountId> accountIds, IReadOnlyCollection<DateOnly> dates, CancellationToken)` | баланс на конец дня по (счёт, дата) в валюте счёта тем же алгоритмом `AccountBalanceOnDateCalculator` (до начала учёта — 0) |
| `IBudgetAnalyticsSource` (Budgeting) | `ListMonthExecutionsAsync(DateOnly fromMonth, DateOnly toMonth, CancellationToken)` | по каждому бюджету месяцев периода — исполнение в форме `GetBudgetExecution` (лимит, факт по историческому курсу, остаток, без бюджета, исключённые операции); общая политика выносится из обработчика без изменения его ответа |
| | `ListCategoryMembershipAsync(CancellationToken)` | `ExpenseCategoryId`, `Name`, `IsActive`, `OperationTypeIds[]` — для `plannedRemaining` категории (§13) |
| `IFundReservePlansSource` (Funds) | `ListReserveOccurrencesAsync(DateOnly from, DateOnly to, CancellationToken)` | `FundReserveOccurrence`: `ReservePlanId`, `FundId`, `FundCurrencyId`, `AccountId`, `WalletId`, `AccountCurrencyId`, `Date`, `Amount` (в валюте счёта), `PlanCreatedAt` — наступления планов резервирования активных фондов в `[from, to]`, по дате, затем `PlanCreatedAt`; правило повтора — в Funds (§14) |

**Реализация `IPlanScheduleSource` (P1.1, инженерные уточнения):** `Direction`/`PlanStatus`/`OccurrenceStatus` — собственные перечисления порта (`PlanScheduleDirection`, `PlanScheduleStatus`, `PlanScheduleOccurrenceStatus`), доменные типы Planning наружу не отдаются; сохранённые пропуски завершённого плана включаются через перегрузки `OccurrenceProjector.Project(..., keepSkippedOfFinishedPlan)` и `PlannedOccurrenceReader.ProjectAsync(..., asOf, keepSkippedOfFinishedPlans, ...)` (прежние перегрузки — без изменений); нижняя граница `ListOutstandingBeforeAsync` — самая ранняя из `StartDate` и дат переноса активных планов; логика — `Planning.Application.PlanScheduleReader`.

Уточнение `ILoanScheduleSource` (P1.2, инженерное решение в рамках §6): у позиции без даты добавлено `UnscheduledCancelled` (неоплаченная часть отменённого кредита, чтобы тождество выполнялось без пересчёта у потребителя); `Status` пункта — `Paid`/`Partial`/`Overdue`/`Expected`/`OverLimit`/`Cancelled` (последний — непокрытая часть пункта отменённого кредита), `OriginalStatus` — значения `Evaluate` на дату `asOf`; `Payments[].Amount` — `null`, если операция неизвестна или не в валюте кредита; статусы — строки, как у `IDebtObligationsLookup`; чистая сборка записи — `LoanScheduleViewBuilder` (Debts.Application).

Уточнения реализации портов (инженерные решения в рамках этого раздела):
- `IFundReservesSource` (P1.3): `RemainingToTarget` считается как `remaining` фонда (`FundSpendingValuation`, текущий курс, трата удалённой операции не считается); добавлено `MissingRateCurrencyIds` — валюты трат без курса, не учтённых в остатке (ADR-0004 §9), чтобы потребитель пометил значение неполным; в `Allocations` — только ненулевые аллокации, порядок их создания.
- `IOperationLedgerLookup` (P1.4): порядок записей — `OperationDate`, затем время создания; при `from > to` — пустой список.
- `IWalletScopeSource` (P1.5): порядок кошельков — как `GET /wallets` (`DisplayOrder`, затем создание), счета — в порядке создания; архивные кошельки и счета включены; основной кошелёк — `IsPrimary` (расширение `Primary()`), его `DisplayCurrencyId` — валюта расчёта по умолчанию.
- `IAccountClosingBalancesLookup` (P1.6): `GetClosingBalancesAsync(accountIds, dates)` — по записи на известный счёт и различную дату (неизвестные счета пропускаются), порядок — дата, затем счёт; счета берутся из `IWalletScopeSource`, расчёт — `AccountBalanceOnDateCalculator.GetManyAsync` (то же правило, что `GetAsync`); фиксированное число запросов: слепки всех пар одним запросом и, только если для пары после начала учёта нет слепка, дельты этих счетов одним запросом — для этого в `IWalletOperationsLookup` аддитивно добавлен `GetDailyDeltasOfAccountsUpToAsync` (существующий метод не менялся).

- `IBudgetAnalyticsSource` (P2.2): `ListMonthExecutionsAsync(fromMonth, toMonth)` — `BudgetMonthExecution` (`BudgetId`, `Month` — первый день, `CurrencyId`, `Execution` — тот же `BudgetExecutionDto`, что отдаёт `GET /budgets/{id}/execution`), по месяцу, затем по созданию бюджета; день в границах игнорируется. Общая политика — `Budgeting.Application.BudgetExecutionPolicy` (её вызывает и `GetBudgetExecutionQueryHandler`, ответ эндпоинта не изменился). Фиксированное число запросов: бюджеты диапазона, категории, факты всего диапазона одним запросом, пакет исторических курсов (`GetHistoricalRatesAsync`) на каждое направление пары валют — то же правило «прямой курс, иначе обратный», что у обработчика. `ListCategoryMembershipAsync` — `ExpenseCategoryMembership` (`ExpenseCategoryId`, `Name`, `IsActive`, `OperationTypeIds`), все категории, по имени.

Оценка по бюджетам (§13) считается в Reporting из `ListMonthExecutionsAsync` (лимит и факт категории в валюте бюджета), `ListCategoryMembershipAsync` и позиций `IPlanScheduleSource`; новых методов Budgeting для неё не нужно.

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
- **Dashboard.** Блок прогноза главной (слот `dashboard.forecast`, `dashboard.facade.ts`) берёт прогноз из новой модели: `GET /reporting/financial-plan` с параметрами по умолчанию (текущий месяц) — остаток cash и free на конец текущего месяца, минимум и первая дата разрыва; ссылка ведёт на `/planning`. Числа главной и Обзора «Планирования» совпадают. `GET /reporting/cash-flow-forecast` остаётся для совместимости; ближайшие платежи (`upcoming-payments`) не меняются.

### 11. Маршруты и представления фронтенда

- Вход в «Планирование» — **Обзор**: `/planning` (вкладка по умолчанию). Вкладки: Обзор (`''`), Финансовый план (`plan`, матрица), Календарь (`calendar`), Планы (`plans`, разовые и повторяющиеся), Бюджеты (`budgets`).
- Общие параметры всех вкладок в URL: `month=YYYY-MM`, `horizon=1|3|6|12` (матрица; по умолчанию 3 — проектное решение по аналогии с прогнозом), `period=3|6|12` (период Обзора; без параметра — месяц; ревью UX-03 2026-12-06: режим Обзора хранится явно и не меняется горизонтом матрицы), `currencyId`, `scope`, `walletIds`. Период первого запроса вкладки задаётся при её создании (токен `PLANNING_VIEW`): вход в Обзор или матрицу — один запрос. Устаревшие запросы отменяются, после мутаций read model (в том числе категорий расходов — они меняют оценку бюджетов) перезапрашивается.
- **Маршруты: старый → новый** (redirects — функции `RedirectFunction`, как `redirectDebtsToFunds`, когда меняется имя параметра; строковый `redirectTo` сохраняет query params сам). Вкладка «Прогноз» уходит из «Аналитики» (Аналитика сохраняет исторические отчёты: «История баланса», «Сумма на дату»).

| Старый путь (сейчас) | Новый путь | Сохраняемые / преобразуемые query params |
|---|---|---|
| `/planning` (вкладка «Календарь и планы») | `/planning` — **Обзор**; календарь — `/planning/calendar` | `month`, `currencyId`, `scope`, `walletIds` — общие параметры вкладок |
| `/planning?planId=X` (открыть план, `planning-page.component.ts`; ссылки из прогноза, свободных средств, календаря) | `/planning/plans?planId=X` | `planId` сохраняется; остальные параметры — тоже. Redirect срабатывает только при наличии `planId`, без него `/planning` — Обзор |
| `/planning/budgets` | `/planning/budgets` (без изменений) | все сохраняются |
| `/budgets` | `/planning/budgets` (как сейчас) | все сохраняются |
| `/analytics/forecast?months=N` | `/planning?period=N` | `months` → `period` Обзора (N ∈ {3, 6, 12}; `1` и иное значение отбрасываются — месяц); прочие сохраняются |
| `/analytics/forecast` без параметров | `/planning` | — |
| `/forecast` (старый v0.4, сейчас → `analytics/forecast`) | `/planning` (через ту же цепочку, `months` → `period`) | как в строке выше |
| `/analytics` | `/analytics/balance` (раньше → `forecast`) | — |
| `/obligations/loans?loanId=X` (ссылка с события кредита) | без изменений | `loanId`, `action` |
| `/dashboard`, `/dashboard/liquidity` | без изменений; ссылки «прогноз» ведут на `/planning` вместо `/analytics/forecast` | — |

  «Назад» после redirect ведёт на страницу до перехода (`replaceUrl` у redirect, старый путь не остаётся в истории). Ссылки Обзора, календаря, кредита, свободных средств (`free-funds-page`, `forecast-page`, `dashboard-forecast` и renderers тем) переводятся на новые пути; `app.routes.spec.ts` проверяет каждую строку таблицы.
- **Календарь без клиентской арифметики** (ADR-0011 п. 9, ADR-0015). Суммы ячеек и итоги периода берутся из read model: `scheduled.days[]` — дневные агрегаты расписания по `effectiveDate` в валюте расчёта (те же поля, что `schedule`-итоги, плюс число позиций и число исключённых без курса), `forecast.days[]` — по кассовой дате, `scheduled.byPlan[]` — итоги периода по каждой плановой операции (для фильтра «один план»: у плана не больше одного наступления на дату, поэтому ячейка с фильтром — сумма одной позиции, а итог — строка `byPlan`). Клиентское суммирование `periodTotals`/`addAmounts` в `planning-page.component.ts` удаляется. При фильтре итоги подписываются как подмножество.
- **Исполнение наступления (B4a).** Существующую операцию к наступлению не привязывают. «Исполнить» всегда создаёт новую операцию: это видно из заголовка диалога и кнопки («Новая операция по плану», «Создать операцию»); поясняющих абзацев в UI нет (правило владельца).
- **Планы резервирования** (§14) — в разделе фонда (`/funds`, карточка фонда): список планов, создание, изменение, удаление. В «Планировании» плановые резервы видны в блоке резервов Обзора и в матрице.
- **Исполнение из кошелька вне области.** При `scope = Wallets` наступление, исполненное из кошелька вне области, в расписании области — «исполнено», в факте области его нет; в детализации позиции — пометка «кошелёк вне области».
- **Глоссарий подписей** (ревью UX-01/UX-04/UX-14, 2026-12-06; константа `PLANNING_TERMS` в `planning-overview.view-model.ts`). Обзор, матрица, календарь и прогноз главной называют одно значение read model одним словом, разные значения — разными; только короткие подписи, без поясняющих фраз (правило владельца; `coverage.reasons` и `assumptions[]` в UI не выводятся — остаются в API, вместо них пометка «неполно» и раскрываемый список исключений: что, сумма, валюта, «нет курса»).

  | Подпись | Значение |
  |---|---|
  | Запланировано | `schedule.active*` |
  | Исполнено | `schedule.executed*` |
  | Осталось | `schedule.remaining*` (Обзор, режим матрицы, итог календаря) |
  | Просрочено | `schedule.overdue*` (в календаре — число наступлений и сумма) |
  | Чистый плановый поток | `schedule.netPlannedFlow` |
  | Факт | `actual.*` |
  | Прогноз | `forecast.*` без факта |
  | Итого | `forecast.expected*` = факт + прогноз + бюджеты (только это значение; до 2026-12-07 называлось «Ожидается» — путало: в сумму входит уже полученное) |
  | По бюджетам | `forecast.budgetExpense` |
  | Деньги / Свободно / Зарезервировано | `cash` / `free` / `reserved`; «… на начало», «… на конец» — `balances.*Start/End` |
  | Минимум денег / Минимум свободных | `balances.minCash` / `minFree` |
  | Пополнения фондов (план пополнения) · Будет отложено · Дефицит | планы резервирования §14, `forecast.plannedReserve` / `plannedReserveShortfall` |
  | `N мес.` | период и горизонт (один формат) |
  | Кошельки «в общей сумме» / Все кошельки / Кошельки: A, B | область — на Обзоре, в матрице и в итогах календаря |

  Заголовок страницы Обзора — «Планирование» (пункт «Обзор» боковой навигации — главная); короткая подпись раздела в нижней навигации — «Планир.» (не «Планы» — так называется вкладка списка планов).
- Слоты ADR-0015: новые `planning.overview` (вместе с графиком Обзора) и `planning.matrix`; сохраняются `planning.calendar`, `planning.list`, `budgets.list`. Страница прогноза `forecast-page` больше не маршрутизируется, её слот `analytics.forecast` остаётся объявленным (renderers тем не удалены), но на экранах не используется. Темы меняют композицию, но не расчёты, правила и набор действий.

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
| 14 | Неизвестный источник (R14, C1) | cash 1000, резерв 400 фонда, связанного с кредитом; пункт графика этого кредита 200 в периоде | конец: cash 800, reserved 400, free 400; `reserveRelease = UnknownSource`; `uncertainReleases[0].potentialRelease` 200 (free в диапазоне 400…600); `reserveNotReleasedAssumption = true`; причина неполноты `FreeBalance` из-за допущения не добавляется (ревью #58, R6) | U, I |
| 15 | Освобождение из фонда (C1) | синтетическое движение 200 с заданными фондом и счётом; cash 1000, резерв фонда 400 на этом счёте | cash 800, reserved 200, free 600, `Released` | **только U** (через API при текущей модели недостижимо, §7) |
| 16 | Последовательное освобождение (C1) | синтетические два движения по 300 с заданными фондом и счётом, резерв 400 | освобождение 300, затем 100; суммарно 400, не 600 | **только U** |
| 17 | История 1000 → 1230 | закрытие 1000, новый счёт с `InitialBalance` 200, доход 100, расход 50, корректировка −20, внутренний перевод | закрытие 1230; доходы 100, расходы 50; строки сверки `OpeningBalancesOfNewAccounts` +200, `DeltaAdjustments` −20 (итого +180) | U, I |
| 18 | Ожидаемые итоги | факт расхода 800, прогноз расходов 1015, `cashNow` 1200, прогноз доходов 4000 | `expectedExpense` 1815; `cashEnd` 4185 | U, I |
| 19 | Старая просрочка (R3, R7) | неисполненный плановый расход 50 с `effectiveDate = asOf − 400`; неоплаченный пункт кредита 70 с `dueDate = asOf − 500` | оба — в траектории на `asOf` ровно один раз: `forecast.carriedOverdueExpense` 120, входят в `forecast.expense`, `expectedExpense`, `cashEnd`; `Forecast` — `Complete` | U, I |
| 20 | Бюджет без планов (правило владельца) | бюджет декабря USD, категория «Еда» лимит 500, факт 100, планов категории нет | оценка 400; распределение по 26 дням 06.12–31.12; `forecast.budgetExpense` 400; строка матрицы `Budget` «Еда» 400; `expectedExpense` += 500 (факт 100 + 400) | U, I |
| 21 | Бюджет с планом | п. 20 + плановый расход категории 300 на 20.12 | оценка 100; `forecast.expense` 300 + `budgetExpense` 100 = 400 сверх факта; факт 600 → оценка 0 | U, I |
| 22 | Будущий и прошедший месяц | бюджет января 2027 лимит 310, факта и планов нет; бюджет ноября 2026 | январь: 10 в день, 31 день; ноябрь — только факт, оценки нет; февраль без бюджета — оценки нет | U |
| 23 | План резервирования покрыт | cash 1000 на счёте области, резерв 0; план фонда «каждый месяц 300» с 10.12 на этот счёт; период — декабрь | 10.12: reserved 300, free 700, cash 1000; `forecast.plannedReserve` 300, `plannedReserveShortfall` 0 | U, I |
| 24 | План резервирования — дефицит | счёт: cash 200, резерв другого фонда 100; плановый расход 50 с этого счёта 08.12; план резервирования 300 на 10.12 | свободно на счёте 10.12 — 50: покрыто 50, `shortfall` 250, статус `PartiallyCovered`; reserved растёт на 50, не на 300 | U, I |

### 13. Бюджеты в прогнозе (правило владельца, 2026-12-06)

Лимит бюджета — ожидаемый расход месяца: «бюджет 500, потрачено 100 → до конца месяца ожидается ещё 400 расходов». Это не резерв: несотраченные деньги остаются на балансе, ничего не обнуляется и не переносится (ADR-0010 В8). Оценка — часть основного прогноза, отдельного режима нет.

- **Оценка.** Для каждого лимита (бюджет, категория) текущего или будущего месяца `m` (последний день `m` ≥ `asOf`): `budgetEstimate = max(0, limit − actual_m − plannedRemaining_m)`, где
  - `actual_m` — факт категории за весь месяц так же, как `GET /budgets/{id}/execution`: расходы всех кошельков с типами категории по курсу на дату операции, в валюте бюджета;
  - `plannedRemaining_m` — остаток к исполнению (`remaining`) ещё ожидаемых плановых расходов с типом операции из категории и `projectionDate` в месяце `m` (в текущем — вместе с перенесённой на `asOf` просрочкой), только входящих в прогноз той же области (`scopeMembership = InScope`: кошельки области и, кроме `scope = Wallets`, планы без кошелька; планы кошельков вне области оценку не уменьшают — по логике владельца «лимит − потрачено = ещё ожидается» для области, ревью #58 R3), в валюте бюджета по курсу `Latest`.
  - Пример владельца: лимит 500, факт 100, планов нет → 400; в категории ещё запланировано 300 → бюджет добавляет 100 (вместе с планом ожидается 400 сверх факта, без задвоения); факт 600 → 0.
- **Распределение по дням.** Оценка делится поровну: текущий месяц — по дням от `asOf` включительно до конца месяца, будущий — по всем дням месяца. Дневная доля округляется вниз до 8 знаков дробной части, остаток округления — в последний день месяца, сумма долей равна оценке точно. В период входят доли дней `[max(from, asOf), to]`.
- **«Осталось · в день» на вкладке «Бюджеты»** (правило владельца, 2026-12-06: «бюджет 500, потрачено 100 → до конца месяца осталось 400, размазывается по дням»). Отдельно от оценки: `remainingToSpend = max(0, limit − actual_m)` — плановые расходы не вычитаются (вычитание нужно только оценке, чтобы не задвоить план в прогнозе); `remainingDays` — те же дни, что у распределения оценки (текущий месяц — от `asOf` включительно, будущий — весь); `remainingPerDay = remainingToSpend / remainingDays` без округления на сервере (decimal строкой, округляет отображение). В траекторию не входят. Для прошедшего месяца `remainingDays` и `remainingPerDay` — `null`. Клиент только форматирует «осталось N · в день M».
- **Прошедший месяц** — только факт, без оценки. **Месяц без бюджета** — без оценки: бюджет на другой месяц не переносится (ADR-0010 В8).
- **Валюты.** Каждый бюджет считается в своей валюте против своего факта (как `GetBudgetExecution`), бюджеты одного месяца в разных валютах — независимо; дневная доля пересчитывается в валюту расчёта по `Latest`. Нет курса — оценка в `exclusions[]` (`BudgetEstimate`), метрики `Forecast` и `Budgets` — `Partial`. Есть операции факта без курса (`excludedOperations` исполнения) — `Budgets` — `Partial`.
- **Куда входит.** Дневная траектория cash и free (`forecast.days[].budgetOutflow`), `forecast.budgetExpense`, `expectedExpense`; в матрице месяца — строки `groupKind = Budget` по категориям (строка «по бюджетам»). В расписание (`schedule.*`, `netPlannedFlow`) не входит — это не назначенная позиция. Резерв не меняет.
- **Область.** Бюджет не привязан к кошельку: при `IncludedInTotal`/`AllWallets` оценка входит в траекторию (как планы без кошелька); при `Wallets` — не входит (`forecast.budgetExpense` = 0), видна в блоке `budgets`, строка в `assumptions[]`.
- **Реализация (P2.3, инженерные уточнения).** Обработчик читает бюджеты месяцев от `min(from, asOf)` до месяца `to` (будущий период стартует с траектории, включающей оценки месяцев между `asOf` и `from`; в блок `budgets` попадают только месяцы периода — каждый календарный месяц периода, возможно с пустым списком) и, если `to` раньше конца своего месяца, наступления `(to, конец месяца]` — только для `plannedRemaining`, в расписание и траекторию они не входят. Плановая сумма в другой валюте переводится в валюту бюджета через последние курсы обеих валют к валюте расчёта; без курса — `exclusions[]` (`BudgetPlannedExpense`), `estimate = null`. Без курса валюты бюджета к валюте расчёта — `exclusions[]` (`BudgetEstimate`), `estimateInForecast = false`. Строки матрицы `Budget` — по категории (бюджеты одной категории в разных валютах складываются), только для оценок, входящих в траекторию; их `forecast` складывается в `forecast.budgetExpense` месяца. Факт бюджета — как в `GET /budgets/{id}/execution` (порт `IBudgetAnalyticsSource`), прочие показатели — `FinancialPlanCalculator`.
- **Ограничение.** Пункт графика кредита не имеет типа операции и в `plannedRemaining` не вычитается: если тип платежа кредита включён в категорию с лимитом, будущий платёж может войти и графиком, и оценкой по бюджету. Эвристики нет.

### 14. Планы резервирования фонда (Funds)

Плановое пополнение фонда — **план резервирования**: намерение отложить деньги счёта в фонд в будущем.

- **Модель.** `FundReservePlan` — дочерняя сущность агрегата `Fund` (ADR-0010 §4): `Id`, `AccountId` (счёт любой валюты, ADR-0012 М3), `Amount` (> 0, в валюте счёта), `StartDate`, `Frequency` (`Once` | `Monthly`), `EndDate?` (только для `Monthly`, не раньше `StartDate`; нет — бессрочно), `CreatedAt`, `UpdatedAt`. Ежемесячно — в число `StartDate`, в коротком месяце — в последний день. Наступления вычисляются чистой функцией Funds.Domain, не хранятся.
- **План не резервирует сам.** Аллокации не меняются; резерв по-прежнему делает `POST /funds/{id}/reserve`. Связи «наступление ↔ сделанный резерв» нет: прошедшие наступления (< `asOf`) в прогноз не входят — уже сделанный резерв есть в `reservedNow`. Наступление с датой `asOf` входит в прогноз: если сегодняшний резерв уже сделан через `POST /funds/{id}/reserve`, он учтён и в `reservedNow`, и в плановом резерве (известное ограничение без связи «наступление ↔ резерв», ревью #58 N3).
- **Хранение.** Новая таблица `funds.fund_reserve_plans` (`id`, `fund_id` → `funds.funds`, удаляется вместе с фондом, `account_id`, `amount numeric`, `frequency`, `start_date`, `end_date null`, `created_at`, `updated_at`). Миграция Funds только добавляет таблицу; существующие таблицы и данные не меняются.
- **API.** `GET`/`POST /funds/{fundId}/reserve-plans`, `GET`/`PATCH`/`DELETE /funds/{fundId}/reserve-plans/{reservePlanId}` (контракт — `openapi.yaml`, правила — `api-design.md`). Сумма ≤ 0, неизвестный счёт, `endDate` при `Once` или раньше `startDate` — `400 fund-validation-error`; фонд закрыт, кошелёк или счёт архивный — `409`; `PATCH` — все поля целиком; `DELETE` — физическое удаление (`204`). Аудит фонда: `ReservePlanCreated`, `ReservePlanUpdated`, `ReservePlanDeleted`, поля `ReservePlan[<id>].<Поле>`. Закрытие фонда планы не удаляет, но закрытый фонд в прогноз не входит.
- **В прогнозе.** Наступления активных фондов с датой в `[asOf, to]` на счетах области. На дату наступления `reserved` растёт, `free` уменьшается, `cash` не меняется.
- **Покрытие — по счёту.** Свободно на счёте на конец дня `d` (в валюте счёта) = баланс счёта на `asOf` − аллокации активных фондов на счёте + Σ прогнозных движений счёта в `[asOf, d]` − покрытые плановые резервы счёта раньше (в один день — по `CreatedAt` плана). Движение относится к счёту только однозначно: наступление плана с `walletId` → счёт валюты плана в этом кошельке (туда же запишется исполнение, ADR-0012); платежи кредитов, планы без кошелька и оценки бюджетов к счёту не относятся. Покрыто = `min(amount, max(0, свободно))`, но не больше остатка «отложить» фонда (цель − потрачено − зарезервировано − уже покрытые плановые резервы, в валюте фонда по `Latest`). Не хватает свободных денег — непокрытая часть показывается как **дефицит** (`shortfall`), в резерв не входит. Цель уже обеспечена — остаток не резервируется и дефицитом не считается. Счёт удалён или архивный — вся сумма — дефицит. Нет курса — `exclusions[]` (`FundReservePlan`), `ReservedBalance`/`FreeBalance` — `Partial`.
- **Реализация P2.1 (инженерные уточнения).** В `fund_reserve_plans` дополнительно хранится `currency_id` — валюта счёта (неизменна, ADR-0014 §7), чтобы сумма плана оставалась в своей валюте и после удаления счёта (тогда `walletId` — `null`); в порту `IFundReservePlansSource` `ReservePlanId` — `Guid`, `WalletId` — `null` для удалённого счёта, `AccountCurrencyId` — из плана, архивность счёта потребитель берёт из `IWalletScopeSource`; ежемесячное правило — как у повтора Planning по числу первого наступления (каждый месяц от `StartDate`: 31.01 → 28.02 → 31.03); изменение плана меняет `updated_at` фонда (токен конкуренции агрегата → `409`); ошибки — как у резерва (`fund-validation-error`/`fund-conflict`, неизвестная `frequency` — `400`); в аудите — поля `ReservePlan[<id>].AccountId|CurrencyId|Amount|Frequency|StartDate|EndDate` (при изменении — только изменённые).
- **Реализация P2.5 (инженерные уточнения).** Обработчик читает наступления `IFundReservePlansSource` за `[asOf, to]` (последовательно, одним запросом порта; будущий период стартует с резерва траектории, включающей наступления между `asOf` и `from`). `reserves.plannedReserves[]` — все наступления `[asOf, to]` (как `forecast.movements`), итоги `forecast.plannedReserve`/`plannedReserveShortfall` месяца/периода — с датой в `[max(from, asOf), to]`; строк матрицы нет (cash не меняется). Порядок покрытия — дата, затем `CreatedAt` плана. «Отложить» = `max(0, remainingToTarget − все аллокации фонда в валюте фонда)` минус уже покрытые плановые резервы фонда; часть суммы сверх «отложить» не резервируется и дефицитом не считается — статус `TargetReached` (также при частичном ограничении целью без нехватки денег), при одновременной нехватке денег — `PartiallyCovered`/`NotCovered` с дефицитом в пределах «отложить». Архивный счёт или архивный кошелёк — `AccountUnavailable`. Удалённый счёт (кошелёк неизвестен) — `AccountUnavailable` при `IncludedInTotal`/`AllWallets` (как планы без кошелька), при `Wallets` не показывается. Свободно на счёте считается в валюте счёта и без курса; без курса валюты счёта к валюте расчёта (или валюты фонда при другой валюте счёта) — `reserved`/`shortfall` = `null`, `exclusions[]` (`FundReservePlan`, `reservePlanId`), `ReservedBalance`/`FreeBalance` — `Partial`, в траекторию не входит. `minFree` ищется отдельно от `minCash` (своя дата), так как `reserved` в траектории растёт.
- **P2.6 (сверка контракта).** Каждый ответ `GET /reporting/financial-plan` в интеграционных тестах сверяется со схемами `FinancialPlan*` `openapi.yaml` в обе стороны (набор полей, типы, nullable, enum), отдельный тест требует, чтобы каждое поле схем встретилось непустым; недостижимы при текущей модели только `reserveRelease.releases[]` (§7). Найдено и исправлено: `actual.items[].fundId` был всегда `null` (порт не давал связь траты с фондом — добавлен `IFundReservesSource.ListSpendingLinksAsync`); исключение `FundAllocation` (аллокация без курса к валюте фонда) не помечало `ReservedBalance` как `Partial` в будущем периоде — правило «метрика, названная в `exclusions[]`, не бывает `Complete`» проверяется тестами. `coverage[]` у итогов периода и каждого месяца — по всем девяти метрикам.
- **Отражение.** `reserves.plannedReserves[]` (план, фонд, счёт, дата, сумма, покрыто, дефицит, статус `Covered`/`PartiallyCovered`/`NotCovered`/`TargetReached`/`AccountUnavailable`), итоги `forecast.plannedReserve`/`plannedReserveShortfall`, `forecast.days[].plannedReserve`, `reservedEnd`, `freeEnd`, `minFree`, `firstNegativeFreeDate`.

## Состояние реализации

Реализовано полностью (P0–P3 issue #58; коммиты и тесты — [PROGRESS.md](../../PROGRESS.md), «Issue #58»):
- **Backend.** Восемь портов §8, `ISnapshotQuery`/`SnapshotQueryBehavior` и `TimeProvider` (§2, §9), `PlanValuation` и `FinancialPlanCalculator`, эндпоинт `GET /reporting/financial-plan` (итоги, матрица, детализация, сверка, бюджеты §13, резервы и свободный остаток §7, плановые резервы §14, `coverage`); планы резервирования в Funds (таблица `funds.fund_reserve_plans`, CRUD, аудит). Каждый ответ интеграционных тестов сверяется со схемами `FinancialPlan*` `openapi.yaml`. Находки ревью кода исправлены (R1–R3, R6, N1–N4).
- **Frontend.** Вкладки «Планирования» и redirects §11, общее состояние вкладок, Обзор (`planning.overview`), Финансовый план (`planning.matrix`), календарь из read model, вкладки «Планы» и «Бюджеты», планы пополнения в детали фонда, прогноз главной из новой модели (§10); renderers новых слотов во всех темах; глоссарий подписей §11.
- **R1a (#77, 2026-12-12).** `GET /reporting/cash-flow-forecast`, `free-funds`, `total-amount` и сам `FinancialPlanCalculator` переведены на общие примитивы ([ADR-0021](./0021-reporting-shared-projection-primitives.md)); прежние тесты зелёные без правок, окно просрочки 366 дней старого прогноза сохранено (§10).
- **Не сделано.** архитектурный тест графа ссылок Application-проектов (§8) — в P4; моделируемое снятие резерва недостижимо при текущей модели данных (§7).

## Принятые решения (2026-12-06)

| Тема | Решение | Где |
|---|---|---|
| Бюджеты в прогнозе (решение владельца) | `max(0, лимит − факт месяца − ещё ожидаемые плановые расходы категории)`, поровну по оставшимся дням месяца, в cash и free; прошедшие месяцы — только факт; без переноса | §13 |
| Плановые пополнения фонда | План резервирования в Funds (сумма, счёт, начало, `Once`/`Monthly`, необязательное окончание): резерв ↑, free ↓, cash не меняется; нехватка — дефицит | §14 |
| Привязка существующей операции к наступлению (B4a) | Нет; «Исполнить» создаёт новую операцию, это видно из заголовка и кнопки | §11 |
| Старая просрочка (B4b) | Вся неисполненная просрочка — в прогнозе на `asOf` один раз, без окна 366 дней; старый `cash-flow-forecast` не меняется | §2, §10 |
| Карточка «Запланировано» | `active` = назначено − отменено | §5 |
| Прошлые наступления завершённого плана | Неисполненные не показываются (как сейчас) | §5 |
| Прогноз на главной | Из новой модели: конец текущего месяца; старый эндпоинт — для совместимости | §10 |
| USDT и криптовалюты | Обычные валюты с курсом сервиса; `exclusions`/`Partial` — только при отсутствии курса на нужную дату | §4 |
| Платёж из фонда с неизвестным счётом | Резерв не высвобождается (консервативный `free`) | §7 |

Режима расчёта (`mode`) нет: прогноз один.

## Приложение. Пользовательский сценарий (ревью R11)

Сценарий «Финансовый план на период» перенесён в [user-scenarios.md](../../requirements/user-scenarios.md) как **UC-34** (раздел 7.2 «Планирование»); эталон `ux-parity-reviewer` — UC-34 вместе с §5, §11–§14 и `api-design.md`.

## Последствия

- Пользователь видит в «Планировании» полные назначенные доходы/расходы (включая кредит и исполненное), исполнено/осталось, факт, ожидаемый итог с оценкой по бюджетам и прогнозный cash/free с плановыми резервами в одной валюте; каждая сумма раскрывается до позиций. Главная показывает те же числа на конец месяца.
- Reporting получает два новых прямых источника (Operations, Budgeting) и восемь новых портов у владельцев (§8); правила остаются у владельцев. Funds получает планы резервирования (таблица, CRUD, аудит).
- Известные ограничения: моделируемое снятие резерва не выполняется (§7, консервативный `free`); параллельный план «платёж по кредиту» задваивается по выбору пользователя (§6 п. 8); будущий платёж кредита не вычитается из оценки бюджета (§13); суммы в валюте, для которой нет курса на нужную дату, исключаются с пометкой `Partial` (§4); прошлые неисполненные наступления завершённых планов не реконструируются (§5).
- Ответ для 12 месяцев может содержать сотни позиций; чтение пакетное, без хранения. Если объём станет проблемой — параметр детализации добавляется аддитивно.
- Старый прогноз живёт параллельно для совместимости.

## Отклонённые варианты

- **Агрегат/таблица `FinancialPlan` или материализованные наступления.** Дублирует источники истины, требует синхронизации при каждом изменении факта, плана, графика; запрещено постановкой.
- **Расширить существующие порты (`ListExpectedAsync`, `ListUnpaidScheduleItemsAsync`, `ListInRangeAsync`).** Меняет поведение для текущих потребителей (прогноз, ближайшие платежи, Budgeting, Funds).
- **Считать итоги на клиенте из `/planned-occurrences` и `/loans`.** Так сделано сейчас и даёт неверные суммы (разные валюты, кредиты вне итогов); финансовая математика должна быть на backend.
- **Прямой SQL Reporting к схемам модулей.** Нарушает ADR-0001 и дублирует правила расписания/кредита/резерва.
- **Эвристическое сопоставление ручных операций с планами.** Ложные совпадения скрывают реальные обязательства; запрещено постановкой.
- **Один `LatestRateConverter` со счётчиком пропусков.** Не даёт исходных сумм и идентификаторов исключённых позиций.
- **Два режима прогноза («подтверждённые планы» / «с бюджетами и накоплениями»).** Бюджеты и планы резервирования — часть одного прогноза.
- **Месячная оценка бюджета без распределения по дням.** Дневной прогноз не видел бы ожидаемых трат; владелец выбрал равномерное распределение.
- **Окно просрочки 366 дней в новой проекции.** Старая неисполненная просрочка — реальное ожидаемое движение; оставлено только в старом `cash-flow-forecast`.
