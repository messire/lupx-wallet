# Issue #46, поток S3b: Planning + Budgeting + Reporting

Итог потока S3b рефакторинга по [issue #46](https://github.com/messire/lupx-wallet/issues/46) (план — `docs/PROGRESS.md`, П46.3–П46.5; контракт S0 — П46.8; модель — ADR-0014). Ветка `i46-s3b`. Затронуты только `backend/src/Modules/{Planning,Budgeting,Reporting}/**` (кроме `PlanningModuleExtensions.cs`) и тесты этих модулей. Чужие модули и файлы S0 (`IOperationFactsLookup.cs`, `IOperationRecorder.cs`, `IOperationTypeLookup.cs`, `openapi.yaml`) не менялись; члены `[Obsolete]` не удалялись.

## Planning

**Исполнение плана — по виду транзакции (ADR-0014 §4).** `PlannedOccurrenceReader.FulfilsPlan`: операция исполняет план, если `Kind` совпадает с направлением плана (`Expense` ↔ `OperationKind.Expense`, `Income` ↔ `OperationKind.Income`) и валюта операции = валюта плана. Знак дельты больше не используется. Перевод, корректировка дельтой и корректирующая сумма заявленного баланса план не исполняют никогда.

**`OccurrenceExecution.Amount` удалено из домена (Р5).** Исполненная сумма — всегда текущая сумма операции (`OperationFact.Amount`) через `IOperationFactsLookup`.
- `OccurrenceExecution` хранит только `Id`, `OccurrenceDate`, `OperationId`, `ExecutedAt`. Свойство `Amount` и его маппинг удалены.
- `PlannedTransaction.RecordExecution(current, operationId, amount)` — сигнатура прежняя: сумма проверяется (> 0) и попадает в событие `PlannedOccurrenceExecuted` (аудит пишется по событию, форма записи аудита не изменилась), но не сохраняется.
- `OccurrenceProjector`: факта нет → исполнение ничего не засчитывает и показывается как `isOperationDeleted = true`. Запасной путь «сохранённая сумма» удалён: по Р5 он недостижим (операции удаляются только мягко, ADR-0002 §3; корректирующие суммы исполнениями не бывают).
- Внутри команды исполнения факт виден: `IOperationRecorder` работает во внешнем `TransactionScope` (`TransactionBehavior`), повторная проекция после `SaveChanges` читает только что созданную операцию.
- Миграция Planning **`20261204180000_ExecutionAmountFromFacts`** (expand, данные не теряются): `occurrence_executions.amount` → NULL-допустимая, CHECK `ck_occurrence_executions_amount_positive` снят; колонка не маппится и новыми исполнениями не пишется (NULL). Удаление колонки — contract-миграция после ВОПРОСА 1. `Down` возвращает `NOT NULL` и CHECK и намеренно падает, если новая версия уже записала исполнения (откат корректен только до первой записи, ADR-0014 §8). PK `occurrence_executions` не менялся (`id`; П46.4 п.5 оставляет смену PK на `operation_id` на усмотрение исполнителя — не нужна: `id` нигде не читается, `operation_id` уже уникален).
- `PlannedTransactionReferences`: направление плана — `OperationTypeLookupResult.Behavior` (`OperationKind`) вместо строкового кода; `ParseDirection(string)` заменён на `ToDirection(OperationKind)`; `DeltaAdjustment` (и прежний `Transfer`) → 400 `PlannedOperationTypeBehaviorNotSupported`, как раньше.

**Согласованность при смене направления/валюты связанной транзакции (проверено, новых правил нет).**
- Операцию исполнения перевели в тип другого поведения или в другую валюту → она перестаёт исполнять план, наступление снова ожидается на эту сумму, в `executions` она видна с `isOperationDeleted = true`. Вернули тип/валюту → снова засчитывается. Это прежнее правило ADR-0010 §6 (комментарий в `PlannedOccurrenceReader`), теперь по `Kind`.
- Правка суммы операции сразу меняет исполненную и ожидаемую суммы (раньше так же, через факт).
- Сам план с исполнениями сменить валюту или направление не может (`PlannedCurrencyChangeNotAllowed`, `PlannedDirectionChangeNotAllowed` — без изменений).
- **Отличие от прежнего поведения (V8, П46.6):** операция, которую после исполнения перевели в отрицательную корректировку дельтой, раньше засчитывалась плановому расходу по знаку, теперь не засчитывается. Это прямое требование issue (расход не выводится из отрицательной дельты). Аналогично: расход, у которого основная проводка 0 (всё покрыто другими счетами), раньше по знаку `AppliedDelta` не засчитывался бы, теперь засчитывается — он вид `Expense`.
- `OccurrenceOverride`, `PlannedAmountChange` — без изменений (естественные ключи уже есть).

## Budgeting

- **Исполнение бюджета — фильтр `Kind == Expense`** (`GetBudgetExecutionQuery`). Переводы, корректировки дельтой (любого знака) и корректирующие суммы расходами не являются. Обращение к `IOperationTypeLookup` в исполнении бюджета удалено (зависимость снята из конструктора обработчика). Учитывается сумма транзакции в её валюте (`OperationFact.Amount`); проводки добирания с других счетов повторно не складываются. Историческая конвертация, исключение операций без курса, строки «Без бюджета» — без изменений.
- **Членство категории** (`ExpenseCategoryMembershipPolicy`): тип должен иметь `Behavior == OperationKind.Expense`. Константа `ExpenseBehaviorCode` удалена.
- **Р10 — `ExpenseCategory` хранит множество `OperationTypeId`.** Публичный API домена: `IReadOnlySet<OperationTypeId> OperationTypeIds` (перечисление в стабильном порядке по id — для событий и DTO) и `Contains(OperationTypeId)`. Публичное свойство `Members` удалено. `ExpenseCategoryMember` остался только деталью маппинга: EF Core 8 не умеет хранить примитивную коллекцию отдельной таблицей, поэтому строки `expense_category_operation_types` маппятся owned-коллекцией через приватное поле (`ExpenseCategory.MembersField`, навигация только по полю). Изменение набора по-прежнему идёт diff-ом, чтобы ChangeTracker не пересоздавал строки. `BudgetingReferenceItemUsageProbe` читает строки через `EF.Property`. **БД не меняется**: миграции нет, в снапшоте переименована только навигация (`Members` → `_members`), схема та же. `CategoryLimit` — без изменений.

## Reporting

- **`WalletFreeFunds.currencyId` удалён** (Р3, ADR-0014 §7, `openapi.yaml` S0): из `WalletFreeFundsDto` и `WalletFreeFundsResponse`. Сумма кошелька — в `displayCurrencyId`.
- **Проверены (код не менялся, новых агрегатов нет):**
  - общая сумма (`GetTotalAmountQuery`) — по `Account.CurrentBalance`/`IWalletBalanceOnDateLookup`; это проекции суммы проводок (ADR-0014 §1), от модели операций Reporting не зависит;
  - свободные средства (`GetFreeFundsQuery`) — баланс − резервы по счетам, порты Wallets/Funds;
  - прогноз (`GetCashFlowForecastQuery`) и предстоящие платежи (`GetUpcomingPaymentsQuery`) — ожидаемые наступления из `IPlannedOccurrencesSource` (Planning: ожидаемая сумма уже считается по факту и по `Kind`) и неоплаченные пункты графиков кредитов (Debts, поток S3a); двойного учёта нет — план нельзя связать с кредитом (ADR-0010 §7);
  - сводка обязательств (`GetDebtsSummaryQuery`) — через `IDebtObligationsLookup` (S3a).
  Reporting не читает факты операций напрямую, поэтому смена модели Operations (S1) на него не влияет.

## Тесты

- UT: `Planning/PlannedOccurrenceReaderTests` переписан на целевой `OperationFact` (вид, проводки): расход/доход, расход с нулевой основной проводкой, перевод в доход, отрицательная и положительная корректировка дельтой, другая валюта, правка суммы, мягкое удаление, перевод и корректирующая сумма. `OccurrenceProjectorTests` — новый тест «нет факта — ничего не засчитано»; тестовые данные (`PlanningTestData.RecordedFacts`) регистрируют факт для каждого исполнения. `PlanningCommandHandlersTests` — целевые `OperationTypeLookupResult`/`RecordedOperation`, факты созданных операций. `Budgeting/BudgetingApplicationTests` — целевые факты; новые тесты: учитывается только `Kind == Expense`, расход с проводкой добирания считается один раз. `BudgetingDomainTests` — множество `OperationTypeIds`. `Reporting/PlanningReportsTests` — без `currencyId`.
- IT: `PlanningApiTests.Execution_FollowsTheOperation_AmountEditKindChange_NoStoredCopy` (правка суммы, смена типа на доход и обратно, колонка `amount` = NULL); `PlanningReportsApiTests.FreeFunds_*` — в JSON нет `currencyId`; `BudgetingApiTests` — перевод создаётся по `sourceAccountId` без ручного типа «Transfer» (S2 запрещает такие типы).
- Результат на момент коммита: сборка без ошибок, предупреждений CS0618 в Planning/Budgeting/Reporting и их тестах нет; UT 1028/1028; IT зоны (Planning, Budgeting, Reporting) 40/40, весь набор IT 475/475; проверка архитектуры (`scripts/check-architecture.mjs`) — без нарушений.

## Для S6/S9

- Тесты зоны собраны на текущей реализации Operations (S0: факты строятся старым кодом, вид угадывается мостом `LegacyFacts`). После слияния S1 прогнать IT `Planning`, `Budgeting`, `Reporting` повторно: `PlanningApiTests` использует `PATCH /operations/{id}` (`walletId`, `operationTypeId`, `amount`, `operationDate`, `currencyId`), `BudgetingApiTests` — `POST /transfers` с `sourceAccountId` + `targetWalletId`.
- `openapi.yaml` (`PlannedOccurrenceExecution.amount`): «0 для мягко удалённой» — фактически 0 и для операции, которая больше не исполняет план (так было и до #46); уточнить формулировку в S9.
- Документация (S9): ADR-0010 §6 — исполненная сумма не хранится, исполнение по `Kind`; ddd-model — `ExpenseCategory` хранит множество типов, `OccurrenceExecution` без суммы; `schema.md` — `occurrence_executions.amount` NULL-допустимая, не используется.
- Contract-миграция (после ВОПРОСА 1): удалить `planning.occurrence_executions.amount`.
