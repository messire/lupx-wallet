# ADR-0014: Единая финансовая транзакция с проводками

## Статус

**Принято (2026-12-04), issue #46.** План, граф потребителей, решения по условным пунктам (Р1–Р14), миграция и проверки V1–V10 — `docs/PROGRESS.md`, «Issue #46: упрощение доменной модели — план» (П46.0–П46.7). Бизнес-правила не меняются: ADR-0002 §3 (мягкое удаление), ADR-0003 §6 (заявленный баланс), ADR-0010 §3–§6 (связи кредитов, фондов и планов с операциями), ADR-0012 М1–М18 (счета, добирание, переводы с конвертацией) действуют как раньше. Меняются хранение и контракты.

Этот ADR **заменяет**:
- `ddd-model.md` §2.3 (системный справочник `OperationBehaviorKind`), §2.4–§2.5 (агрегаты `Operation` и `Transfer`) — в части модели;
- ADR-0003 §6 — в части хранения корректирующей суммы (признак `is_correction` → вид `StatedBalanceCorrection`);
- ADR-0012 §3 и ADR-0013 §5, §7 — в части хранения перевода и частей списания (две операции-ноги и `operation_spill_parts` → проводки одной транзакции);
- ADR-0013 §10 — устаревшие поля контракта удаляются (обещано «в следующем minor»);
- глоссарий: `OperationBehaviorKind`, `Transfer` как агрегат.

**Состояние реализации:** S0 — контракт (этот ADR, `OperationKind`/`PostingRole` в SharedKernel, сигнатуры портов и событий, `docs/api/openapi.yaml`) — выполнено 2026-12-04. Реализация по модулям — потоки S1–S5, сведение и тесты — S6, ревью — S7, репетиция миграции на копии прод-базы — S8, документация — S9 (`docs/PROGRESS.md`, П46.5). Старые таблицы не удаляются до отдельного решения владельца (§8).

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
- У перевода и корректирующей суммы нет типа операции (`operation_type_id IS NULL`). Вид операции (`Kind`) и пользовательский тип (`OperationType`) — разные понятия; `OperationType` и `ExpenseCategory` не объединяются.

### 3. `Transfer` больше не агрегат

- Перевод — транзакция вида `Transfer` с ровно двумя проводками: `TransferSource` (−`Amount`, валюта источника) и `TransferTarget` (> 0, валюта получателя, `Rate = target/source`, `IsManualRate`). Счета разные; при одной валюте суммы равны (Q10). Добирания у перевода нет.
- `Transfer`, `ITransferRepository`, `TransferRepository`, `TransferId`, `TransferLegMismatchException`, `OperationPartOfTransferException`, события `TransferCreated/Deleted/Restored` удаляются. Перевод не редактируется (409, как сейчас).
- `/transfers` остаются тонкими эндпоинтами над тем же агрегатом (отдельная форма UI). `GET /operations` показывает перевод **одной строкой** «A → B» (вид `Transfer`, блок `transfer` с получателем). Это вариант A вопроса 2 (П46.7) — принят по умолчанию и ждёт подтверждения владельца; варианты B/C меняют только UI и фильтр списка, модель и хранение от выбора не зависят.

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
