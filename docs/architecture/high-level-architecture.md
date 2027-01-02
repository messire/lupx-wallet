# Высокоуровневая архитектура

Источники: [ddd-model.md](./ddd-model.md), ADR-0001…ADR-0006, ADR-0010, ADR-0012, ADR-0013, раздел 9 бизнес-требований (стек: Angular, ASP.NET Core, EF Core, PostgreSQL, модульный монолит).

Технические идентификаторы (имена проектов, модулей, namespace) — на английском. Название решения условно взято от имени репозитория: `LupexWallet` — при необходимости легко переименовать, это не бизнес-решение.

## 1. Общий вид

```
┌─────────────────────────────────────────────────────────────┐
│  Angular SPA (frontend/)                                     │
└───────────────────────────────┬───────────────────────────────┘
                                 │ HTTPS / REST (JSON)
┌───────────────────────────────▼───────────────────────────────┐
│  LupexWallet.Api  — единственный ASP.NET Core host             │
│  (композиция эндпоинтов всех модулей, единый Swagger/OpenAPI)  │
├──────────┬──────────┬───────────┬──────────────┬───────────────┤
│ Wallets  │Reference │Operations │BalanceHistory │ ExchangeRates │
│ module   │Data      │module     │module         │ module        │
├──────────┴──────────┴───────────┴──────────────┴───────────────┤
│ Debts │ Funds │ Budgeting │ Planning   (v0.4.0, ADR-0010)       │
├──────────────────────────────────────────────────────────────┤
│ Reporting module (read-only, композиция поверх остальных)      │
├──────────────────────────────────────────────────────────────┤
│ Audit module (сквозной, подписан на события всех модулей)      │
├──────────────────────────────────────────────────────────────┤
│ SharedKernel (Money, типизированные Id, IDomainEvent, база)    │
└───────────────────────────────┬───────────────────────────────┘
                                 │ Npgsql (один физический коннекшн на транзакцию)
┌───────────────────────────────▼───────────────────────────────┐
│  PostgreSQL — одна база, отдельная схема на модуль             │
│  wallets | reference_data | operations | balance_history |     │
│  exchange_rates | audit | debts | funds | budgeting | planning │
└─────────────────────────────────────────────────────────────┘
```

Один физический деплой (один процесс ASP.NET Core, одна база PostgreSQL) — модульность обеспечивается на уровне кода и схем БД, а не сетевых границ. Это прямо соответствует разделу 9 требований («общий подход: модульный монолит») и осознанно откладывает переход к микросервисам (если он вообще понадобится для однопользовательского приложения).

## 2. Структура решения (.NET)

```
backend/src/
  BuildingBlocks/
    LupexWallet.SharedKernel            — Money, CurrencyId и др. общие VO, IAggregateRoot, IDomainEvent, базовые типизированные Id
    LupexWallet.BuildingBlocks.Infrastructure — MediatR pipeline behaviors (транзакция + диспетчер событий), общие абстракции репозиториев

  Modules/
    Wallets/
      LupexWallet.Wallets.Domain        — Wallet (+ дочерняя сущность Account, этап 2), PrimaryWalletPolicy, ArchivedAccountRules, инварианты, события
      LupexWallet.Wallets.Application   — команды/запросы (CQRS/MediatR), интерфейсы репозиториев
      LupexWallet.Wallets.Infrastructure— EF Core DbContext (схема wallets), репозитории
      LupexWallet.Wallets.Api           — маппинг HTTP-эндпоинтов, DTO контракты

    ReferenceData/    (WalletType, OperationType, Currency — активные валюты, AvailableCurrency — список доступных валют из сервиса курсов; поведение типа операции — `OperationKind` из SharedKernel, ADR-0014 §6) — те же 4 слоя
    Operations/        (Operation + Posting — одна транзакция с проводками, ADR-0014; ExpenseSplitPlanner) — те же 4 слоя
    BalanceHistory/    (BalanceSnapshot по счёту, BalanceRecalculationService, фоновая задача снепшота) — те же 4 слоя
    ExchangeRates/      (ExchangeRateQuote, HistoricalExchangeRate, HistoricalRateCoverage, клиент Frankfurter, фоновая задача) — те же 4 слоя. Три обязанности: обновление курсов к основной валюте, обновление списка доступных валют (хранит его ReferenceData), дозагрузка истории курсов (ADR-0004)
    Reporting/          (Total Amount / Historical Total Amount, свободные средства, прогнозы, финансовый план, планы расходов; общие примитивы проекции — Application/Projection, ADR-0021) — только Application + Api + тонкая Infrastructure для read-запросов через схемы
    Audit/              (AuditEntry — журнальная запись, не агрегат (ADR-0014 §9), обработчики событий всех модулей) — те же 4 слоя, но Domain предельно простой

  Host/
    LupexWallet.Api      — Program.cs, композиция всех модулей, аутентификация (см. открытый вопрос ниже), Swagger

frontend/
  LupexWallet Angular SPA — отдельное Angular-приложение (раздел 9 требований), общается с LupexWallet.Api только по REST
```

Каждый модуль — набор из 4 проектов (Domain / Application / Infrastructure / Api), кроме `Reporting` (без своего Domain — у него нет агрегатов, см. `ddd-model.md`) и `Audit` (Domain предельно простой — одна сущность `AuditEntry`). Слои внутри модуля — классическая слоистая архитектура (Clean/Onion): `Domain` не зависит ни от чего; `Application` зависит только от `Domain`; `Infrastructure` реализует интерфейсы, объявленные в `Application`; `Api` зависит от `Application`, но не от `Infrastructure` напрямую (только через DI).

**Правило границы модуля:** проект `Modules/X/*.Domain` и `*.Application` другого модуля **не может ссылаться** на `Modules/Y/*.Domain`/`*.Infrastructure` напрямую. Единственные разрешенные способы связи между модулями:
1. Ссылка по строго типизированному Id (например, `Operation.WalletId: WalletId` — тип `WalletId` живет в `SharedKernel`, а не в `Wallets.Domain`, чтобы не тянуть зависимость на весь модуль Wallets).
2. Доменное событие (см. §4).
3. Узкий порт, объявленный в `Application` **владельца данных** и реализованный в его `Infrastructure`; вызывает `Application` потребителя (например, `IWalletBalanceGateway`, `IWalletTotalsSource`; записывающие порты ReferenceData — `IAvailableCurrencyCatalog` для ExchangeRates (замена списка доступных валют, ADR-0004 §7) и `ICurrencyActivation` для Wallets (активация валюты при создании кошелька)). Может быть и записывающим.
4. Узкий порт, объявленный в `Application` **потребителя**, когда прямая ссылка образовала бы цикл; реализации — в `Infrastructure` одного или нескольких владельцев данных, потребитель внедряет `IEnumerable<TПорт>` и агрегирует ответы сам (например, `IWalletHistorySource`, `IReferenceItemUsageProbe`). Пустой список реализаций — ошибка конфигурации, а не отрицательный ответ.
5. `*.Infrastructure`-подписчик на доменное событие другого модуля ссылается на `*.Domain` издателя ради типа события (не бизнес-логики).

Связи модулей v0.4.0 (ADR-0010): порты Operations `IOperationRecorder`/`IOperationFactsLookup` (способ 3) для Debts, Funds (расход фонда, В13), Planning, Budgeting; порт Debts `IDebtObligationsLookup` (способ 3, только кредиты) для Funds и Reporting; Funds.Infrastructure подписан на события Debts (`LoanPaymentRecorded`) и Operations (`OperationDeleted`, `OperationRestored`) — способ 5; потребительский порт Wallets `IWalletReservationProbe` (способ 4) реализует Funds; Reporting.Application читает Funds, Debts, Planning через их порты.

**Порты этапа 2 (счета, ADR-0012, ADR-0013 §3).** Порты, которые раньше говорили о балансе, истории и резервах **кошелька**, переведены на **счёт**; прежние покошелёчные члены удалены (W1.5). Сводка:

| Порт | Способ | Владелец / реализация | Потребители | Что изменилось |
|---|---|---|---|---|
| `IWalletBalanceGateway` | 3 | Wallets | Operations, Funds, Debts, Planning | Члены по счёту: применение дельты к счёту, `EnsureAccountAsync` (счёт валюты: найти, создать или вернуть из архива, К10 «Б») |
| `IWalletDirectory` | 3 | Wallets | BalanceHistory | `GetAllAccountsAsync` — все счета (фоновые задачи, проверки) |
| `IWalletTotalsSource` | 3 | Wallets | Reporting, BalanceHistory, Funds | `GetAllWithAccountsAsync` — кошельки со счетами и валютой отображения |
| `IAccountBalanceConverter` | 4 | объявлен в Wallets, реализует ExchangeRates | Wallets | Баланс кошелька в валюте отображения; счёт без курса — отдельно |
| `IAccountHistorySource` | 4 | реализует Operations | Wallets | Есть ли у счёта история (удаление счёта) |
| `IAccountReservationProbe` | 4 | реализует Funds | Wallets | Есть ли у счёта резервы (удаление и архивирование счёта) |
| `IAccountReservedAmountSource` | 4 | объявлен в Operations, реализует Funds | Operations | Свободный остаток счетов кошелька после покрытия резервов ADR-0032 §3 (`GetFreeAsync(walletId, accounts)`: свободное и недоказанные счета; считает единый калькулятор `Funds.Application.ReservationCoverage.ForWallet`, #158) — для очереди добирания расхода. С #174 R3 — часть единого порта `IFundReservationsLookup` (одна реализация `FundReserveCoverageSource`) |
| `IWalletOperationsLookup` | 3 | Operations | BalanceHistory | `GetDailyAccountDeltasUpToAsync` — дневные дельты счёта; с 0.9.0 — сумма проводок неудалённых транзакций (ADR-0014 §1) |
| `IOperationRecorder` | 3 | Operations | Funds, Planning, Debts | `RecordAsync(OperationRecordRequest)` — операция в любой валюте (`CurrencyId` обязателен), при необходимости с явными частями списания (`Parts`); с 0.9.0 возвращает `RecordedOperation` (`OperationId`, `Kind`, `Amount`, `CurrencyId`, `OperationDate`, `Postings`) |
| `IOperationFactsLookup` | 3 | Operations | Debts, Planning, Budgeting | `GetByIdsAsync`, `ListInRangeAsync` — факты транзакций (`OperationFact`: вид `Kind`, проводки `Postings`); расход определяется по `Kind`, не по знаку суммы; модули-потребители не хранят копий сумм и валют (ADR-0014 §4, §5) |
| `IOperationTypeLookup` | 3 | ReferenceData | Operations, Funds, Debts, Planning, Budgeting | `GetAsync` — тип операции с поведением `Behavior` (`OperationKind`: Income, Expense или DeltaAdjustment; ADR-0014 §6) |
| `IFundReservationsLookup` | 3 | Funds | Reporting; Operations — через `IAccountReservedAmountSource` | Единый порт чтения резервов (#174 R3): `GetReservedByAccountAsync(wallets)` — резервы по счетам после покрытия ADR-0032 §3 (#158; кошельки с балансами передаёт вызывающий); расширяет `IAccountReservedAmountSource`. Одна реализация — `Funds.Infrastructure.FundReserveCoverageSource` |
| `IWalletBalanceOnDateLookup` | 3 | BalanceHistory | Reporting | `GetAccountBalanceOnDateAsync` — баланс счёта на дату |
| `IExchangeRateLookup` | 3 | ExchangeRates | Operations, BalanceHistory, Funds, Budgeting, Reporting | Кросс-курс между любыми активными валютами через основную (текущий и исторический) |

`IWalletHistorySource` и `IWalletReservationProbe` остаются покошелёчными (удаление и архивирование кошелька целиком). На этапе 2 появились ссылки на `ExchangeRates.Application` у Application-проектов BalanceHistory, Budgeting, Funds, Operations и Reporting (способ 3). Новые подписки (способ 5): BalanceHistory и Operations — на `AccountRemoved`, ExchangeRates — на `AccountAdded` и `WalletDisplayCurrencyChanged`; Planning больше не подписан на `WalletCurrencyChanged`; в 0.9.0 само событие и смена валюты кошелька удалены (ADR-0014 §7), подписок на него нет ни у одного модуля.

**Порты финансового плана (issue #58, [ADR-0017](./adr/0017-financial-plan-projection.md) §8).** Все — способ 3, только чтение, пакетные (фиксированное число запросов); потребитель — Reporting (`GET /reporting/financial-plan`). Существующие порты не менялись. С #58 у Reporting.Application появились ссылки на Application-проекты Operations и Budgeting (циклов нет: на Reporting не ссылается никто).

| Порт | Владелец | Что отдаёт |
|---|---|---|
| `IPlanScheduleSource` | Planning | Полное расписание всех планов и статусов на период относительно `asOf` (`ListScheduleAsync`), просрочка до начала периода (`ListOutstandingBeforeAsync`), связи операций с наступлениями (`ListExecutionLinksAsync`) |
| `ILoanScheduleSource` | Debts | Графики всех кредитов с ограничением суммой кредита, распределением оплат, обязательством без даты и двумя статусами пункта (`ListLoanSchedulesAsync(asOf)`) |
| `IFundReservesSource` | Funds | Активные фонды: цель, остаток до цели, связь с кредитом, аллокации по счетам (`ListActiveFundReservesAsync`); связи трат с фондами (`ListSpendingLinksAsync`) |
| `IFundContributionFactsSource` | Funds | #139 (ADR-0028): движения журнала резервов по фонду, счёту и дате (`ListReserveMovementsAsync`) и старые записи исполнения R3 с частью до начала журнала (`ListContributionRecordsAsync`) — факт план/факт |
| `IOperationLedgerLookup` | Operations | Все виды транзакций с проводками за диапазон, включая переводы и корректирующие суммы (`ListLedgerAsync`) |
| `IWalletScopeSource` | Wallets | Кошельки со счетами, признаками области и начальными балансами (`GetWalletsWithAccountsAsync`) |
| `IAccountClosingBalancesLookup` | BalanceHistory | Остатки на конец дня по парам (счёт, дата) (`GetClosingBalancesAsync`) |
| `IBudgetAnalyticsSource` | Budgeting | Исполнение бюджетов месяцев периода в форме `GET /budgets/{id}/execution` (`ListMonthExecutionsAsync`), состав категорий (`ListCategoryMembershipAsync`) |

**Порт планов расходов (issue #67, [ADR-0019](./adr/0019-spending-plans.md) §1).** Способ 3, только чтение: `ISpendingPlansSource` (владелец Planning, реализация `Planning.Infrastructure.SpendingPlansSource`) отдаёт параметры неудалённых планов расходов (`ListAsync`, `GetAsync`) — одним запросом. Потребитель — Reporting (`GET /reporting/spending-plans*`): калькулятор `SpendingPlanPacingCalculator` берёт факты из `IOperationLedgerLookup`, дерево типов — из `IOperationTypeTreeLookup` (с #67 узел несёт и `Name` — для пути в области плана), курсы — `PlanRateTable`/`IExchangeRateLookup`, кошельки — `IWalletScopeSource`; доступный остаток — `IWalletTotalsSource` + `IFundReservationsLookup`. Planning учитывает планы расходов в `PlanningReferenceItemUsageProbe` (валюта, типы фильтра) и в `IOperationTypePlansPort.ReassignAsync` (перенос фильтров при слиянии типов).

**Согласованное чтение и часы (ADR-0017 §2, §9).** Запрос с маркером `ISnapshotQuery<T>` (SharedKernel) выполняется `SnapshotQueryBehavior` (BuildingBlocks.Infrastructure) в одной транзакции `REPEATABLE READ`: чтения всех модулей идут последовательно через одно соединение PostgreSQL и видят один снимок. «Сегодня» для такого запроса берётся один раз из порта бизнес-даты.

**Бизнес-дата ([ADR-0020](./adr/0020-integrated-financial-planning.md) §1, R0 #84).** Все финансовые «сегодня» (проверка дат операций, расписания, бюджеты, планы расходов, отчёты, даты внутри фоновых задач) берутся из `IBusinessDateProvider` (SharedKernel): календарная дата момента `TimeProvider` в часовом поясе IANA из настроек пользователя. Реализация — Host (`BusinessDateProvider`, scoped): пояс читается через порт ReferenceData `IUserTimeZoneSource`, а не из её таблиц; пояс, неизвестный платформе, — UTC с предупреждением в логе. `TimeProvider.System` — singleton Host, в интеграционных тестах подменяется. Метки времени (`CreatedAt`, аудит) и физическое расписание фоновых задач (12:00 UTC) остаются UTC; курсы хранят даты поставщика.

Подробно, с критерием выбора между портом и событием — [ADR-0001](./adr/0001-modular-monolith.md), §2–§3.

## 3. Данные: одна база, схема на модуль

- Один физический экземпляр PostgreSQL, десять схем: `wallets`, `reference_data`, `operations`, `balance_history`, `exchange_rates`, `audit` и с v0.4.0 (ADR-0010) `debts`, `funds`, `budgeting`, `planning`.
- У каждого модуля (кроме `Reporting`) — собственный `DbContext` и собственные EF Core-миграции, ограниченные своей схемой. Это дает настоящую компиляционную границу: код модуля `Operations` физически не может обратиться к `DbSet<Wallet>`, потому что у него нет такого `DbContext`.
- `Reporting` не имеет своей схемы на запись; для чтения использует либо узкие read-контракты других модулей (см. §2, п.3), либо (как оптимизация в будущем) SQL-представления (views), объединяющие данные из нескольких схем — что допустимо для чисто читающего CQRS-модуля и не нарушает границу записи.

## 3.1 CQRS-маркеры (уточнено при реализации скелета)

`SharedKernel` объявляет пустые маркеры `ICommand<TResponse>` / `IQuery<TResponse>`, без зависимости от MediatR (иначе она транзитивно протекла бы в `Domain` через `SharedKernel`). Конкретная команда/запрос в `Application`-слое модуля реализует одновременно `MediatR.IRequest<TResponse>` (для диспетчеризации) и один из этих маркеров — так `TransactionBehavior` (§4) может ограничиться только командами через generic-constraint, не трогая запросы.

## 4. Согласованность между модулями: события в одной транзакции

Ключевое архитектурное решение, необходимое для соблюдения инвариантов из `ddd-model.md` (например, «`CurrentBalance` кошелька и `BalanceSnapshot` обновляются согласованно с созданием операции», «аудит не должен потерять ни одного изменения»):

1. HTTP-запрос → MediatR-команда (например, `CreateOperationCommand`, реализует `ICommand<TResponse>` — см. §3.1) → **`TransactionBehavior` (BuildingBlocks.Infrastructure) открывает `TransactionScope`** (ambient-транзакция уровня System.Transactions) вокруг всей обработки команды.
2. Обработчик команды в модуле `Operations` сохраняет `Operation` через свой `DbContext.SaveChangesAsync()`, попутно накопив доменные события на агрегате (`OperationCreated`).
3. **`DispatchDomainEventsInterceptor`** (EF Core `SaveChangesInterceptor`, тоже в BuildingBlocks.Infrastructure, подключен к каждому `DbContext` модуля) в хуке `SavedChangesAsync` собирает события со всех агрегатов в `ChangeTracker` и публикует их через MediatR (`DomainEventNotification<T>` / `INotificationHandler`) — то есть диспетчеризация привязана к моменту сохранения конкретного `DbContext`, а не к самому pipeline behavior'у, который лишь держит внешнюю транзакцию открытой.
4. Эффект в других модулях выполняется в рамках **того же самого `TransactionScope`**, каждый через свой `DbContext`, но на тот же физический connection/базу — Npgsql поддерживает несколько `DbContext` в одной транзакции без эскалации к распределенной транзакции, пока все участники работают с одной физической базой. Два разных механизма для этого (уточнено ADR-0001): `Wallets` (обновление `CurrentBalance`) вызывается **синхронно** из кода команды Operations через явный контракт (`IWalletBalanceGateway`), т.к. эффект обязателен для успеха самой команды; `BalanceHistory` (пересчет слепков, ADR-0001) и в будущем `Audit` (запись журнала) — через подписку на доменные события (шаг 3), т.к. это необязательные реакции.
5. Если хотя бы один обработчик падает — откатывается вся транзакция целиком: ни операция, ни баланс, ни слепок, ни аудит не сохранятся частично.

Это дает **сильную консистентность** (не eventual consistency / outbox) ценой того, что вся цепочка обработчиков синхронна и должна укладываться в одну транзакцию БД — приемлемо для однопользовательского приложения с умеренной нагрузкой; при кратном росте нагрузки это первое место, которое потребует пересмотра (см. ADR-0001).

## 5. Фоновые задачи (Hosted Services)

Каждая фоновая задача реализована как `IHostedService`/`BackgroundService` **внутри модуля, которому принадлежит соответствующая доменная операция** — переиспользует те же команды и сервисы, что и пользовательские действия, только с `AuditActor.Kind = System`:

| Модуль | Задача | Периодичность | Решение |
|---|---|---|---|
| `BalanceHistory` | `BalanceSnapshotSchedulerHostedService` — при старте досоздает пропущенные слепки (с этапа 2 — по одной команде `BackfillAccountBalanceSnapshotsCommand` на счёт, список счетов — `IWalletDirectory.GetAllAccountsAsync`; команда вызывает `BalanceRecalculationService`, каскадно закрывает все пропуски разом), затем ежедневно в 12:00 UTC создает/обновляет слепок на сегодня. Обе обязанности — один `BackgroundService`, т.к. обе используют один и тот же `BalanceRecalculationService`. | ежедневно в 12:00 UTC + однократно при старте | раздел 5 требований, ADR-0003 |
| `ExchangeRates` | `ExchangeRateRefreshBackgroundService` — проход из двух команд: `RefreshExchangeRatesCommand` (курсы активных валют к основной и список доступных валют), затем `BackfillExchangeRateHistoryCommand` (дозагрузка истории курсов по таблице покрытия). Внеочередной проход — по сигналу после фиксации транзакции: активация валюты, создание кошелька, добавление счёта (в том числе автоматическое), смена валюты отображения, смена основного кошелька (сигнал о смене валюты кошелька удалён вместе с командой в 0.9.0, ADR-0014 §7). После ручного обновления из API — только дозагрузка истории и перезапуск отсчёта | раз в сутки + при старте + по сигналу (отсчёт перезапускается после любого прохода и ручного обновления) | ADR-0004 |
| `Operations` | `StatedBalanceReconciliationHostedService` — по каждому кошельку, у которого есть корректирующие суммы, отправляет `ReconcileWalletCorrectionsCommand` (команда по-прежнему покошелёчная, внутри пересчитывает каждый счёт кошелька): пересчитывает суммы заявленных балансов и приводит `CurrentBalance` к инварианту. Нужна после миграции прежних абсолютных корректировок в заявленные балансы и как самоисправление; без расхождений ничего не пишет. | однократно при старте | ADR-0003, §6–§7 |
| `Planning` | `FinancialPlanIntentCaptureService` — фиксация планового намерения открытых месяцев сохранённых планов (#114 для #115): по каждому неудалённому плану с открытым месяцем (включая архивные) — `CaptureFinancialPlanIntentsCommand` (`ICommand`) в своём scope; внеочередной проход по сигналам источников (`FinancialPlanIntentSignalQueue`, после фиксации транзакции издателя: плановые операции, кредиты, фонды и планы резервирования, бюджеты и категории, сам план), сигналы схлопываются и затрагивают только планы, ссылающиеся на источник. Закрытые месяцы не переписываются; ошибка плана логируется и не откатывает команду источника | при старте + раз в сутки в 12:00 UTC + по сигналу | ADR-0024 §5 |

Все задачи идут через команды MediatR в собственном DI-scope с актором `System`. `ExchangeRates` вызывает ту же команду `RefreshExchangeRatesCommand`, что и ручное обновление из API; обе его команды намеренно не `ICommand` (внутри HTTP-вызовы, см. ADR-0001 §4, ADR-0004), каждая выполняется в своём scope. Сигнал фоновому сервису (`Channel`) доставляется только после фиксации транзакции издателя (ADR-0001 §7). `BalanceHistory` отправляет `BackfillWalletBalanceSnapshotsCommand` на каждый кошелёк (`ICommand`) в отдельном scope на кошелёк: слепки кошелька, их аудит и advisory lock пересчёта записываются одной транзакцией `TransactionBehavior`. `Operations` так же отправляет `ReconcileWalletCorrectionsCommand` (`ICommand`) на каждый кошелёк с корректирующими суммами в отдельном scope; ошибка одного кошелька логируется и не останавливает проход и хост.

## 6. API-хост

Один процесс ASP.NET Core (`LupexWallet.Api`) в `Program.cs` вызывает `AddXxxModule()` / `MapXxxEndpoints()` от каждого модуля (Wallets, ReferenceData, Operations, BalanceHistory, ExchangeRates, Reporting, Audit) — единая точка композиции, единый Swagger/OpenAPI документ на все модули (детали — на этапе «API-контракты»).

## 7. Frontend

Angular SPA — отдельный проект, взаимодействует с бэкендом только через REST API (раздел 9 требований, стек фиксирован). Архитектура самого Angular-приложения (модули, state management) будет проработана отдельно на этапе, где потребуется frontend-код — сейчас фиксируется только факт взаимодействия через REST.

## 8. Аутентификация

Решено: приложение остается однопользовательским без регистрации и ролей (как в бизнес-требованиях).

> **Пересмотрено 2027-01-01 ([ADR-0033](./adr/0033-google-owner-sign-in.md), issue #166).** Основной способ входа — Google-аккаунт владельца (issuer + subject задаются оператором в конфигурации окружения), режимы `Auth:Mode` `Password` / `Transition` / `GoogleOnly`. После входа выдаётся тот же Wallet JWT (`LoginResponse`, `sub` прежний, добавлен `amr`). Правило «доступ защищён единым паролем» ниже **устарело**: пароль остаётся для разработки/e2e и как переходный/резервный способ, в production отключается (`GoogleOnly`). Таблиц пользователей/привязок нет; логика входа по-прежнему в `Host`.

Исходное решение (устарело в части «единый пароль»): доступ к API защищен единым паролем.

- Пароль задается на этапе развертывания (конфигурация/переменная окружения), хранится только как хеш (не в открытом виде) — регистрации/смены через публичный эндпоинт на этом этапе не предусмотрено (соответствует «не нужна регистрация»).
- `POST /api/auth/login { password }` — проверяет пароль, при успехе выдает подписанный токен (JWT) с ограниченным сроком действия.
- Все остальные эндпоинты всех модулей требуют заголовок `Authorization: Bearer <token>`; проверка — стандартный ASP.NET Core JWT Bearer middleware в `LupexWallet.Api`, единая точка для всех модулей (не дублируется в каждом).
- Это сквозная (cross-cutting) инфраструктурная забота, не отдельный DDD-модуль/bounded context — в предметной области нет сущности «пользователь» или «сессия» как бизнес-концепции, поэтому логика логина живет в `Host`, а не в `Modules/*`.
- Детали контракта (`/api/auth/login`, формат ответа, срок жизни токена) фиксируются на этапе «API-контракты».

**Интеграционный principal (2027-01-01, issue #167, [ADR-0034](./adr/0034-integration-api-access.md)).** Уточняет пункт «все остальные эндпоинты требуют Bearer»: фраза «валидный токен даёт полный доступ» больше не верна для любого bearer.

- Схема по умолчанию `Bearer` — policy scheme: `Bearer lwi_…` → схема `Integration` (машинные учётные данные), иначе → `OwnerJwt` (JWT владельца). Приложение остаётся однопользовательским: интеграция — техническая идентичность с собственным id и единственным scope `wallet.read` (этап 1 — только чтение; запись — отложенный #168), не пользователь; регистрации, ролей и UI управления нет.
- Вход владельца (пароль или Google, ADR-0033) выдаёт JWT схемы `OwnerJwt`; единая проверка владельца — `OwnerPrincipal.IsOwner` (идентичность `OwnerJwt` с `sub=lupex-wallet-user`, никогда не интеграция). Интеграция получает `403` на всех `/auth/*`, включая анонимные шаги Google и `/auth/google/identify/*` (политика `Owner`), поэтому не может получить JWT владельца.
- Учётные данные — только конфигурация окружения (`Integrations:*`, хеш секрета), выключены по умолчанию, у каждого окружения свои; выпуск/отзыв/ротация — оператор (`backend/README.md`).
- Группа `/api/v1` требует политику `WalletApi`: владелец — всё; интеграция — только GET-операции центрального allowlist (operationId + метод + scope), остальное `403` (deny-by-default, новый эндпоинт закрыт). Лимит частоты, ограничения запросов и технический журнал доступа — в Host, не в модулях; аудит не меняется.

## Связанные материалы

- [ddd-model.md](./ddd-model.md) — источник границ модулей (bounded contexts = модули).
- [ADR-0001](./adr/0001-modular-monolith.md) — фиксирует решения этого документа как архитектурное решение.
