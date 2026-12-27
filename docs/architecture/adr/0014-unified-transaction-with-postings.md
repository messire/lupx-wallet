# ADR-0014: Единая финансовая транзакция с проводками

> **Частично заменено [ADR-0032](./0032-wallet-reserves.md).** Независимая валюта кошелька, выбор счёта, привязка резервов и добор свободных средств ниже могут отражать прежнюю модель. Для этих правил приоритет имеет ADR-0032.

## Статус

**Принято (2026-12-04), issue #46.** План, граф потребителей, решения по условным пунктам (Р1–Р14), миграция и проверки V1–V10 — `docs/PROGRESS.md`, «Issue #46: упрощение доменной модели — план» (П46.0–П46.7). Бизнес-правила не меняются: ADR-0002 §3 (мягкое удаление), ADR-0003 §6 (заявленный баланс), ADR-0010 §3–§6 (связи кредитов, фондов и планов с операциями), ADR-0012 М1–М18 (счета, добирание, переводы с конвертацией) действуют как раньше. Меняются хранение и контракты.

Этот ADR **заменяет**:
- `ddd-model.md` §2.3 (системный справочник `OperationBehaviorKind`), §2.4–§2.5 (агрегаты `Operation` и `Transfer`) — в части модели;
- ADR-0003 §6 — в части хранения корректирующей суммы (признак `is_correction` → вид `StatedBalanceCorrection`);
- ADR-0012 §3 и ADR-0013 §5, §7 — в части хранения перевода и частей списания (две операции-ноги и `operation_spill_parts` → проводки одной транзакции);
- ADR-0013 §10 — устаревшие поля контракта удаляются (обещано «в следующем minor»);
- глоссарий: `OperationBehaviorKind`, `Transfer` как агрегат.

**Состояние реализации (2026-12-04):** S0 — контракт — выполнено; S1–S5 — реализация по модулям (backend Operations, ReferenceData, Funds + Debts, Planning + Budgeting + Reporting, Wallets + технические модели; frontend) — выполнено; S6 — сведение, удаление переходных `[Obsolete]`-членов и мостов, тесты (unit 1010/1010, integration 496/496, frontend 1038/1038, e2e 41/42 — одно падение из-за недоступности Frankfurter в окружении) — выполнено; S9 — документация — выполнено. Ревью (S7) и репетиция миграции на копии прод-базы (S8) — `docs/PROGRESS.md`, П46.5. Отчёты потоков — `docs/issue46/S*.md`. Отклонения реализации от этого ADR — раздел «Реализация: отклонения и уточнения» ниже. Старые таблицы не удаляются до отдельного решения владельца (§8).

## Контекст

До issue #46 одно действие пользователя хранилось в нескольких местах с разными жизненными циклами:
- доход, расход и корректировка — строка `operations.operations` с `applied_delta_amount`, части списания мультивалютного расхода — `operations.operation_spill_parts`;
- перевод — агрегат `Transfer` (`operations.transfers`) и **две** строки `operations` (ноги) с обратной ссылкой `transfer_id`; удаление и восстановление согласовывались вручную в одной транзакции БД;
- заявленный баланс — строка `operations` с признаком `is_correction`;
- вид поведения — таблица `reference_data.operation_behavior_kinds` с фиксированными GUID, строковый маппинг `BehaviorKindMapping` и системный тип «Перевод» (`SystemTransferId`, #45).

Другие модули (Funds, Debts, Planning, Budgeting) выводили «это расход» из знака дельты (`AppliedDelta < 0`), а Budgeting — из поведения типа через `IOperationTypeLookup`. Корректировка дельтой со знаком минус считалась расходом, хотя расходом не является. Issue #46 требует одного финансового факта, одного механизма изменения баланса и явного вида транзакции в контракте.

## Решение

### 1. Агрегат `Operation` — одна транзакция с проводками

- Имя агрегата сохраняется (`Operation`, `OperationId`), таблица — `operations.transactions`. Поля: `Id`, `Kind`, `OperationTypeId?`, `OperationDate`, `Amount: Money` (исходная сумма и валюта действия пользователя), `StatedBalance: Money?`, `CreatedAt`, `UpdatedAt`, `DeletedAt?`, `Postings`.
- **Проводка** (`Posting`, таблица `operations.postings`) — дочерняя сущность: роль (`PostingRole`: `Main`, `Spill`, `TransferSource`, `TransferTarget`), `WalletId` и `AccountId`, валюта счёта, знаковая сумма в валюте счёта, порядок; у `Spill` — покрытая сумма в валюте транзакции, курс и признак ручного курса; у `TransferTarget` — курс и признак ручного курса. `OperationDate` и вид транзакции дублируются в проводке (неизменяемые колонки) ради индекса `(account_id, operation_date)` и уникальности заявленного баланса на уровне БД.
- Баланс счёта = начальный баланс + Σ проводок счёта по не удалённым транзакциям. `Account.CurrentBalance` — материализованная проекция этого правила, не самостоятельный источник истины.
- Проводки не меняются по отдельности: у `Posting` нет публичных мутаторов, всё меняет агрегат. Одна транзакция — одно состояние удаления (`DeletedAt`), поэтому атомарность удаления и восстановления перевода обеспечивается самой моделью.
- Инварианты по видам и фабрики — `docs/PROGRESS.md`, П46.3. Фабрики раздельные: `CreateIncome`, `CreateExpense`, `CreateDeltaAdjustment`, `CreateTransfer`, `CreateStatedBalanceCorrection`; правка — `UpdateRegular` (только доход, расход, корректировка дельтой); `SoftDelete`/`Restore` — для всех, кроме корректирующей суммы; методы пересчёта и удаления вместе со счётом — только у корректирующей суммы. Универсального метода с флагами нет.
- Различие основного счёта и списаний сохраняется: у расхода одна проводка `Main` (может быть 0, если всё покрыто другими счетами) и 0..n `Spill`; `−Main + Σ CoveredAmount = Amount`.

### 2. `OperationKind` вместо `OperationBehaviorKind`

- `SharedKernel`: `enum OperationKind { Income, Expense, Transfer, DeltaAdjustment, StatedBalanceCorrection }` и `enum PostingRole`. Имена членов — коды в API и в БД.
- У пользовательского `OperationType` поле `Behavior` с допустимыми значениями `Income`, `Expense`, `DeltaAdjustment` (`OperationKinds.IsOperationTypeBehavior`); в БД — колонка `operation_types.behavior_kind text` с CHECK. Строки с прежним поведением `Transfer` (системный тип #45 и созданные вручную) деактивируются миграцией и не используются командами.
- Таблица `operation_behavior_kinds`, фиксированные GUID (`OperationBehaviorKind.WellKnownIds`), `OperationBehaviorKindId`, `BehaviorKindMapping`, `SystemTransferId`, `IsSystem`, `SystemOperationTypeProtectedException`, `IOperationTypeLookup.FindActiveByBehaviorKindCodeAsync` удаляются из кода. `GET /operation-behavior-kinds` отдаёт вычисляемый список `[{code, name}]`.
- У перевода и корректирующей суммы нет типа операции (`operation_type_id IS NULL`). Вид операции (`Kind`) и пользовательский тип (`OperationType`) — разные понятия; `OperationType` и `ExpenseCategory` не объединяются. Иерархия пользовательских типов `Income`/`Expense` по [ADR-0018](./0018-operation-type-hierarchy.md) (#65) не меняет `OperationKind`, финансовые факты или проводки.

### 3. `Transfer` больше не агрегат

- Перевод — транзакция вида `Transfer` с ровно двумя проводками: `TransferSource` (−`Amount`, валюта источника) и `TransferTarget` (> 0, валюта получателя, `Rate = target/source`, `IsManualRate`). Счета разные; ~~при одной валюте суммы равны (Q10)~~ *(уточнено 2026-12-16, #120, конвенция — решение владельца 2026-12-16: `Amount` перевода — списание G = N + F, при одной валюте |target| = N = |source| − комиссия; без комиссии суммы по-прежнему равны)*. Добирания у перевода нет.
- **Комиссия перевода (#120, ADR-0012 §3).** Данные транзакции, а не проводка: `fee_mode` (`Fixed`/`Percent`), `fee_value` (введённое значение), `fee_amount` (точная сумма в валюте источника) в `operations.transactions`, все три заполнены или все `NULL`, только у `Transfer` (CHECK-и `ck_transactions_fee_*`). Проводок по-прежнему две; комиссия не создаёт ни третьей проводки, ни транзакции `Expense` (§4) — уменьшение остатка на F выражено разницей −G и +T. Комиссия начисляется сверх суммы перевода N: `amount` = G = N + F, процент — от N (CHECK `ck_transactions_fee_percent`: `fee_amount × 100 = (amount − fee_amount) × fee_value`).
- `Transfer`, `ITransferRepository`, `TransferRepository`, `TransferId`, `TransferLegMismatchException`, `OperationPartOfTransferException`, события `TransferCreated/Deleted/Restored` удаляются. Перевод не редактируется (409, как сейчас).
- `/transfers` остаются тонкими эндпоинтами над тем же агрегатом (отдельная форма UI). `GET /operations` показывает перевод **одной строкой** «A → B» (вид `Transfer`, блок `transfer` с получателем). Это вариант A вопроса 2 (П46.7), подтверждён владельцем 2026-12-04; варианты B/C меняют только UI и фильтр списка, модель и хранение от выбора не зависят.

### 4. Контракты для других модулей

- `IOperationFactsLookup.OperationFact`: `OperationId`, `Kind`, `OperationTypeId?`, `Amount`, `CurrencyId`, `OperationDate`, `IsDeleted`, `Postings` (`PostingFact`: счёт, кошелёк, валюта, знаковая сумма, роль, покрытая сумма, курс, ручной курс). `ListInRangeAsync` отдаёт не удалённые `Income`/`Expense`/`DeltaAdjustment`.
- Потребители определяют смысл факта **только по `Kind`**: расход — `Kind == Expense`; перевод и корректировки расходами не являются. Знак дельты для этого не используется (Funds, Debts — `PaymentFacts`; Planning — `PlannedOccurrenceReader.FulfilsPlan`: вид совпадает с направлением плана; Budgeting — `Kind == Expense` без обращения к `IOperationTypeLookup`). Доли счетов платежа (`AccountShare`) — проводки с отрицательной суммой.
- `IOperationRecorder` записывает только доход или расход (вид — поведение типа), валюта обязательна; возвращает `RecordedOperation(OperationId, Kind, Amount, CurrencyId, OperationDate, Postings)`.
- `IOperationTypeLookup` → `OperationTypeLookupResult(Id, Name, OperationKind Behavior, IsActive)`.
- `IWalletOperationsLookup`, `IWalletHistorySource`, `IAccountHistorySource`, `IReferenceItemUsageProbe` — сигнатуры прежние, реализации читают проводки.
- Переход (S0 → S6): новые конструкторы и члены объявлены рядом со старыми; старые помечены `[Obsolete]` и выводятся из новых (проводок), чтобы решение собиралось, пока потоки переключаются параллельно. Зачистка `[Obsolete]` — S6.

### 5. Идентификаторы при переносе

- Обычная операция и корректирующая сумма: `transactions.id = operations.id`, проводка `Main`: `postings.id = operations.id`.
- Часть списания: `postings.id = operation_spill_parts.id`.
- Перевод: `transactions.id = transfers.id`; проводки `TransferSource`/`TransferTarget` получают id прежних ног (`source_operation_id`/`target_operation_id`).
- Межмодульные ссылки (`FundSpending`, `LoanPayment`, `OccurrenceExecution`, `FundLinkedRelease`, исторические `debt_repayments`) указывают только на доходы и расходы, их id не меняются — перенос ссылок не нужен. Аудит (append-only, ADR-0006) не переписывается: записи `Transfer` остаются под id перевода (= id новой транзакции), записи ног — под id проводок.
- У перенесённых переводов `IsManualRate = false`: признак раньше не хранился.

### 6. События и единый механизм баланса

- `OperationCreated/Updated/Deleted/Restored` несут `Kind`, все затронутые счета (`AffectedAccountIds`) и кошельки (`WalletIds`, кошелёк основной проводки первым); перевод порождает одно событие на транзакцию. `CorrectionRecalculated` и `CorrectionRemoved` остаются, `CorrectionCurrencyChanged` удаляется.
- Аудит: тип записи `Transfer` для `Kind == Transfer` (история перевода не рвётся), `Operation` — для остальных; поля проводок (`Postings[...]`) вместо `AppliedDelta`/`SpillParts[...]`.
- `AccountBalanceChanges` суммирует проводки по счетам без отдельной ветки для перевода; `AccountCorrectionsReconciler` читает проводки счёта. Каждая команда берёт блокировки кошельков (`AcquireWalletLocksAsync`) по отсортированному множеству кошельков всех проводок — старых и новых, как раньше делали только переводы. Защита от двойного учёта — одна проводка на счёт в транзакции (`ux_postings_transaction_account`).

### 7. Смена валюты кошелька удаляется

`Wallet.ChangeCurrency`, `PUT /wallets/{id}/currency`, `Operation.RebaseCurrency`, `FollowAccountCurrency`, события `WalletCurrencyChanged`/`CorrectionCurrencyChanged` и их подписчики удаляются (Р2). Сценарий покрыт добавлением счёта, сменой валюты отображения (`PATCH /wallets/{id}`) и удалением пустого счёта; валюта счёта неизменяема. Удаляются и остальные устаревшие поля ADR-0013 §10: `Wallet.currencyId`/`initialBalance`, `TransferCreateRequest.sourceWalletId`, `FundAllocationRequest.walletId`, `WalletFreeFunds.currencyId`, валюта по умолчанию у `POST /operations` и `IOperationRecorder`, путь `/wallets/{walletId}/stated-balances/{date}` без счёта (Р3). Автосоздание счёта получателя и счёта валюты операции (К1, К7) сохраняется.

### 8. Стратегия миграции

- **Expand + backfill** в этом PR: новые таблицы `operations.transactions` и `operations.postings` заполняются из старых одной миграцией (`INSERT … SELECT … ON CONFLICT (id) DO NOTHING`); `operation_types.behavior_kind` заполняется из `operation_behavior_kinds.code` (`Adjustment` → `DeltaAdjustment`). Миграции других модулей только ослабляют ограничения (NULL-допустимые колонки, естественные ключи) — `docs/PROGRESS.md`, П46.4.
- **Старые таблицы и колонки остаются** (`operations.operations`, `operation_spill_parts`, `transfers`, `reference_data.operation_behavior_kinds`, `operation_types.behavior_kind_id`, неиспользуемые колонки фондов, кредитов и планов) и перестают маппиться. Удаление (contract) — отдельной миграцией и отдельным PR только после выпуска, повторной сверки V1–V10 на проде и явного согласия владельца (вопрос 1, П46.7).
- `Down` удаляет новые таблицы; откат на прежнюю версию корректен до первой записи новой версией. Окно деплоя закрывается идемпотентным `backend/scripts/issue46-catchup.sql`, сверка — `backend/scripts/issue46-verify.sql` (V1–V10), репетиция — на Railway fork копии прод-базы.
- Версия — minor 0.9.0 (несовместимый контракт при 0.x допустим, `docs/conventions/versioning.md`).

## Реализация: отклонения и уточнения (S1–S7, 2026-12-04)

Решение §1–§8 реализовано как описано; ниже — что при реализации уточнено или сделано иначе. Подробности — `docs/issue46/S*.md`.

**Operations (S1).**
- **Уникальность заявленного баланса — на уровне БД** (выбор по последнему пункту «Отклонённых вариантов»): в `postings` денормализованы неизменяемые `operation_date` и `transaction_kind`, индекс `ux_postings_correction_account_date (account_id, operation_date, transaction_kind) WHERE role = 'Main' AND transaction_kind = 'StatedBalanceCorrection'`.
- Id проводок задаёт агрегат: у новой транзакции проводка `Main` получает id транзакции (как у перенесённых данных, §5), остальные проводки (`Spill`, `TransferSource`, `TransferTarget`) — новые id. У перенесённых данных id сохранены по §5.
- **Аудит:** diff изменения транзакции — скалярные поля корня (вид, тип, сумма, валюта, дата, заявленный баланс, удаление) **и поля проводок**, как требует §6 (исправлено по ревью S7, R1; в S1 проводки в diff не попадали). Проводка подписывается счётом: `Postings[<accountId>].Role/WalletId/CurrencyId/Amount/CoveredAmount/Rate/IsManualRate/Position`; добавленная проводка — только новые значения, удалённая — только старые, изменённая — изменившиеся поля. Поэтому перенос в другой кошелёк или на другой счёт виден (старая проводка удалена, новая добавлена), у перевода видны счёт и кошелёк получателя и сумма зачисления. Механизм общий: `DispatchDomainEventsInterceptor` включает в diff владельца owned-коллекцию, помеченную аннотацией `AuditAnnotations.OwnedCollectionLabel` (сейчас — только `postings`); повторяющие корень `OperationDate`/`TransactionKind` исключены (`AuditAnnotations.ExcludedProperties`).
- **Блокировки:** `LockedOperationLoader` — найти кошельки транзакции, взять advisory-lock по отсортированному множеству, загрузить, при гонке — `RecordModifiedConcurrentlyException` (409). При создании перевода счёт-источник читается до взятия блокировки (кошельки известны только после чтения).
- **Перевод:** удаляется и восстанавливается и через `/operations/{id}`, и через `/transfers/{id}`; `GET /operations/{id}` по id бывшей ноги (данные до 0.9.0) возвращает перевод. Без `targetAccountId` и `targetCurrencyId` валюта зачисления — валюта источника; запасной путь `openapi.yaml` «кошелёк-получатель с одним счётом другой валюты — этот счёт» не реализован (описание в контракте исправлено в S9). `IsManualRate` новых переводов вычисляется: переданная сумма зачисления отличается от суммы по текущему курсу (или курса нет); при одной валюте — `false`.
- **`PATCH /operations/{id}`:** `currencyId` необязателен — без него валюта операции прежняя; перенос в кошелёк без счёта этой валюты создаёт счёт (К1).
- **Откат:** `Down` миграции `UnifiedTransactions` падает с понятной ошибкой, если новая версия уже записала транзакцию, которой нет в старых таблицах (или которая новее их). Окно деплоя — `backend/scripts/issue46-catchup.sql` (идемпотентный, с той же защитой), сверка — `issue46-verify.sql` (V1–V10) и `issue46-reconcile-account-balances.sql` (преемник `stage2-reconcile-account-balances.sql`).

- **Индексы `postings`:** отдельного индекса по `transaction_id` нет — его обслуживает ведущая колонка `ux_postings_transaction_account (transaction_id, account_id)` (ревью S7, R5; `ix_postings_transaction` убран из ещё не выпущенной миграции `UnifiedTransactions`).
- **Откат `UnifiedTransactions`:** guard `Down` отказывает и в обратном случае — корректировка, физически удалённая новой версией вместе со счётом или кошельком, вернулась бы из `operations.operations` (ревью S7, NOTE 2).
- **Тип прежнего перевода:** пока сохраняется `operations.operations` (§8, вопрос 1), `IReferenceItemUsageProbe` Operations считает тип используемым и по её строкам — деактивированный тип «Перевод», на который ссылаются ноги старых переводов, нельзя удалить (`409`), UI не предлагает «Удалить» для типа с поведением `Transfer` (ревью S7, UX R6).

**ReferenceData (S2).** `OperationTypeBehaviors` — вычисляемый список с русскими названиями (Доход, Расход, Ручная корректировка) и строгий разбор кода из API (`Transfer`, `StatedBalanceCorrection`, прежний `Adjustment`, число — `400`). Таблица `operation_behavior_kinds`, колонка `behavior_kind_id`, её FK и индекс остаются в БД (по ним читает backfill Operations). Миграция `SeedSystemTransferOperationType` (#45) сохранена ради истории. Тип, созданный старым контейнером в окне деплоя, упадёт на `NOT NULL behavior_kind` (последствия ограничены созданием типа в момент деплоя).

**Funds, Debts (S3a).** `FundSpending` — PK `operation_id`, хранит только `ManualRate`, `ManualRateCurrencyId`, `CreatedAt`; ручной курс применяется, пока валюта операции равна `ManualRateCurrencyId`, иначе — текущий курс (М8 не менялась; уточнено в ADR-0010 §4). `LoanPayment` — PK `operation_id`, только `CreatedAt`; `PaymentResponse` без `id`. График кредита — owned-коллекция `LoanScheduleEntry(DueDate, Amount)` с `Position`, PK `(loan_id, position)`; `Loan.ScheduleItems` → `Loan.Schedule`. Связь без факта транзакции не показывается и не учитывается. `PaymentResponse.amount.currencyId` — по-прежнему валюта кредита. `Down` миграций Funds/Debts (как и Planning; у Planning — сумма по модулю, старая колонка требовала `amount > 0`, ревью S7, NOTE 4) восстанавливает копии сначала из `operations.transactions` + проводки `Main`, затем из `operations.operations`; без источника — `RAISE EXCEPTION … cannot be reverted`.

- **Резерв при смене вида связанного расхода (ревью S7, R2; issue §4).** Расход фонда или платёж по кредиту, который после правки перестал быть расходом (тип сменили на доход или корректировку, `OperationUpdated.PreviousKind == Expense`, `Kind != Expense`), обрабатывается **так же, как удалённый**: резерв возвращается тем же `RestoreLinkedReserveCommand`, что и при `OperationDeleted`. Снова ставший расходом — **так же, как восстановленный**: снятие тем же механизмом, что и при `OperationRestored`. Восстановление (`OperationRestored`) снимает резерв только с транзакции вида `Expense` (`PaymentFacts.IsLiveExpense`), как его и считает `spent`. Новых бизнес-правил нет: «не расход» приравнен к «удалён» по уже действующим правилам ADR-0010 §4 (B9, R3 ревью v0.4.0); прочие правки связанного расхода резерв по-прежнему не пересчитывают. Для этого в `OperationUpdated` добавлен `PreviousKind`.

**Planning, Budgeting, Reporting (S3b).** PK `occurrence_executions` не менялся (`id`; `operation_id` и так уникален). Исполнение без факта ничего не засчитывает и показывается `isOperationDeleted = true`; так же показывается транзакция, которая больше не исполняет план (другой вид или валюта). `ExpenseCategory` хранит `IReadOnlySet<OperationTypeId>`; `ExpenseCategoryMember` остался деталью маппинга через приватное поле (EF Core 8 не хранит примитивную коллекцию отдельной таблицей), схема БД не менялась. Обратная сторона V8: расход, у которого основная проводка 0 (всё покрыто другими счетами), раньше по знаку не засчитывался бы плану, теперь засчитывается — он вида `Expense`. Reporting операций напрямую не читает и не менялся, кроме удаления `WalletFreeFunds.currencyId`.

**Wallets и технические модели (S4).** Удалён и `Wallet.DefaultAccount` (нужен был только устаревшим полям). `AuditEntry` больше не наследует `AggregateRoot` (`sealed class`, равенство по `Id`); `BalanceSnapshot`, `ExchangeRateQuote`, `HistoricalExchangeRate`, `HistoricalRateCoverage` код не меняли (технические модели и материализованные проекции, см. `ddd-model.md`). `Account.CurrentBalance` описан как материализованная проекция суммы проводок; отдельного пересчёта в Wallets не вводилось — сверку делает V3 `issue46-verify.sql` и `issue46-reconcile-account-balances.sql`.

**Frontend (S5).** Перевод в списке «Операции» и в истории кошелька — одной строкой (вариант A вопроса 2); переключение на вариант B — одна константа `TRANSFER_ROW_MODE` (`frontend/src/app/shared/transfers/transfer-rows.ts`), вариант C не реализован. Правка, удаление и восстановление перевода в UI — на экране «Переводы». Фильтр по виду в UI не добавлялся (API его поддерживает).

**Сведение (S6).** Все `[Obsolete]`-члены и мосты переходного периода удалены (`LegacyFacts`, `LegacyBehaviorCodes`, `OperationBehaviorKindId`, `TransferId`, `CorrectionCurrencyChanged`, `Transfer*`-события, `WalletCurrencyChanged` и его обработчик аудита). Текст `currency-required` — «Укажите валюту операции.» (валюта обязательна всегда).

## Последствия

- В модуле Operations один агрегат и один репозиторий вместо двух; переводы, доходы, расходы и корректировки проходят через один механизм проводок и одну схему блокировок.
- Funds, Debts, Planning и Budgeting перестают зависеть от знака дельты; ссылки на расходы, у которых операцию позже перевели в тип другого поведения, перестают засчитываться (V8 — список показать владельцу до выкатки).
- Контракт API несовместим (`kind`, `postings`, `behaviorKind`); старый SPA из кэша service worker обновляется при запуске (`core/pwa/app-update.ts`).
- До contract-миграции в БД хранятся обе копии данных; новые записи попадают только в новые таблицы.

## Отклонённые варианты

- **Оставить `Transfer` агрегатом над двумя операциями.** Двойной жизненный цикл и ручное согласование удаления и восстановления — то, что issue требует убрать.
- **Универсальный метод создания с флагами вида.** Смешивает правила разных действий; issue прямо его запрещает.
- **Отдельная модель для заявленного баланса.** Корректирующая сумма — изменение баланса на дату и участвует в том же механизме проводок; отдельная модель потребовала бы второго пути расчёта баланса. Исходное утверждение пользователя хранится в `StatedBalance`, вычисленная дельта — в проводке.
- **Перевод с системным типом операции (#45).** В модели с явным `Kind` тип у перевода ничего не классифицирует.
- **Таблица соответствия старых и новых id.** Id сохраняются (§5), соответствие проверяется SQL без отдельной таблицы.
- **Удалить старые таблицы в этом же PR.** Необратимо; требует согласия владельца (вопрос 1).
- **Проверка уникальности заявленного баланса только в приложении** (без `transaction_kind` в `postings`). Возможна под блокировкой кошелька, но теряет гарантию на уровне БД, которая есть сейчас; окончательный выбор — за исполнителем S1, рекомендация — колонка в `postings`.
