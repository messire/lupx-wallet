# Issue #46, поток S1 — Operations: единая транзакция с проводками

Ветка `i46-s1`, основа — S0 (`07caba4`, контракт единой транзакции). Решения — ADR-0014, план — `docs/PROGRESS.md` (П46.x).

## Что сделано

### Домен
- Один агрегат `Operation` (транзакция) с коллекцией `Posting` и видом `OperationKind`
  (`Income`, `Expense`, `DeltaAdjustment`, `Transfer`, `StatedBalanceCorrection`). Отдельная фабрика на каждый вид:
  `CreateIncome`/`CreateExpense` (с проводками `Spill` частей списания), `CreateDeltaAdjustment`, `CreateTransfer`
  (проводки `TransferSource`/`TransferTarget`, курс и `IsManualRate` на получателе), `CreateStatedBalanceCorrection`.
- Агрегат `Transfer`, `TransferId`, `OperationSpillPart`, `ITransferRepository`/`TransferRepository`,
  `TransferConfiguration`, `OperationEffectCalculator`, `BehaviorKindMapping` удалены. Перевод — транзакция вида
  `Transfer`: удаляется и восстанавливается целиком (в том числе через `/operations/{id}`), не редактируется
  (`PATCH` → 409 `TransferNotEditableException`).
- Инварианты сохранены: баланс счёта = начальный + Σ проводок неудалённых транзакций; одна корректировка остатка на
  счёт и дату; у расхода `−Main + Σ covered = amount`; сверка корректировок (`AccountCorrectionsReconciler`) после
  каждого изменения истории счёта; блокировки кошельков через новый `LockedOperationLoader` (найти кошельки → взять
  advisory-lock → загрузить → `RecordModifiedConcurrentlyException` при гонке).

### Чтение и интеграция
- Репозиторий, `IOperationRecorder`, `IOperationFactsLookup`, `IWalletOperationsLookup`, источники истории счёта и
  кошелька, проба использования справочников читают проводки. Факты (`PostingFact`, `RecordedOperation`) и события
  (`OperationCreated/Updated/Deleted/Restored` с `kind`, счетами и кошельками) строятся только целевыми конструкторами
  S0; `[Obsolete]`-члены S0 не удалялись.
- Аудит (`OperationsAuditHandlers`, `AuditModuleExtensions`): транзакция вида `Transfer` пишется как сущность
  `Transfer`, остальные — `Operation`; обработчики событий `Transfer*` и `CorrectionCurrencyChanged` сняты.
- BalanceHistory (`OperationEventHandlers`): пересчёт слепков по счетам из события.
- Обработчик `WalletCurrencyChanged` в Operations удалён (валюта счёта неизменна, ADR-0014 §7): корректировки больше
  не перебазируются.

### БД
- Миграция `20261204192349_UnifiedTransactions` (expand): таблицы `operations.transactions` и `operations.postings`
  (owned-коллекция, каскад), перенос данных `OperationsUnifiedTransactionsBackfill.Sql` с сохранением всех id:
  операция/корректировка → транзакция и проводка `Main` с тем же id; часть списания → проводка `Spill` с её id;
  перевод → транзакция с id перевода, ноги → две проводки с id ног. Старые таблицы не удаляются и не меняются.
- `Down` удаляет новые таблицы, но падает с понятным сообщением (data-loss guard), если новая версия уже записала
  транзакцию, которой нет в старых таблицах или которая новее их.
- Скрипты:
  - `backend/scripts/issue46-catchup.sql` — догоняющий перенос правок старой версии в окне деплоя (повтор backfill,
    пересинхронизация изменённых/удалённых операций и корректировок, удаление/восстановление переводов, физически
    удалённые корректировки); идемпотентен; guard — прерывается, если новая версия уже писала.
  - `backend/scripts/issue46-verify.sql` — сверка переноса (V1–V10, первый результат — нарушения, ожидается 0 строк).
  - `backend/scripts/issue46-reconcile-account-balances.sql` — сверка балансов счетов с проводками (преемник
    `stage2-reconcile-account-balances.sql`).

### Проверка
- `dotnet build` без ошибок; unit-тесты 998/998; интеграционные тесты зоны (`Operations`, `MultiCurrency`) зелёные,
  включая новый `UnifiedTransactionsMigrationTests` (откат схемы к `AddAccounts`, данные старого формата, миграция,
  verify пуст, искажение находится, catchup идемпотентен и переносит правки старой версии, guard срабатывает).
- Ручная проверка: БД `s1_manual` поднята версией S0 (`07caba4`), данные созданы через её API (доходы, расход с
  переливом, удалённый расход, корректировка дельтой, 4 перевода — в той же валюте, с конвертацией, между кошельками,
  один удалён, — 2 корректировки остатка, операция после корректировки). Затем запущена новая версия (миграция при
  старте): verify — 0 нарушений, reconcile — 0 строк, балансы счетов не изменились. Сценарий окна деплоя на копии:
  после миграции старая версия создала, изменила и удалила операции, удалила и восстановила переводы, изменила
  заявленный баланс; verify показал 51 нарушение; после `issue46-catchup.sql` (дважды) — verify 0, reconcile 0.

## Изменённые контракты (API, `docs/api/openapi.yaml`)
- `POST /operations`: `currencyId` обязателен (400 `currency-required`); в `PATCH` необязателен (без него — текущая валюта).
- Ответ операции: `kind`, `postings[]`, `transfer` (для вида `Transfer`), `accountId` основной проводки;
  `isCorrection` заменён видом `StatedBalanceCorrection`.
- `GET /operations?kind=…`; `GET /operations/{id}` по id бывшей ноги перевода возвращает перевод.
- `POST /transfers`: источник — `sourceAccountId`; получатель — `targetAccountId` или `targetWalletId` +
  `targetCurrencyId` (по умолчанию валюта источника); ответ перевода с `sourceAccountId`, `targetAccountId`,
  `targetAmount`, `rate`, `isManualRate`. Типы операций для перевода не нужны.
- Заявленный баланс: только `PUT /wallets/{walletId}/accounts/{accountId}/stated-balances/{date}`.

## Правки вне зоны
- `tests/LupexWallet.UnitTests/Audit/CorrectionAuditHandlersTests.cs` — убран тест `CorrectionCurrencyChanged`.
- `tests/LupexWallet.UnitTests/Audit/SoftDeleteAuditHandlersTests.cs` — переводы через `OperationDeleted/Restored`
  с `OperationKind.Transfer`.
- `tests/LupexWallet.UnitTests/Funds/RecordFundSpendingCommandHandlerTests.cs` — `CurrencyId` без подстановки.
- `tests/LupexWallet.IntegrationTests/Infrastructure/CrossModuleContractsRegistrationTests.cs` (файл S4) — нет
  обработчика `WalletCurrencyChanged` в Operations и обработчиков `CorrectionCurrencyChanged`.
- `tests/LupexWallet.IntegrationTests/Infrastructure/{RecordLifecycleTestHelpers,TestDataBuilder,StatedBalanceTestHelpers}.cs`
  — общие помощники: валюта кошелька в теле операции, путь заявленного баланса через счёт, SQL по
  `transactions`/`postings`.

## Отклонения и упрощения
- Diff аудита — только скалярные поля корня транзакции (без кошелька/счёта/проводок).
- Ветка совместимости openapi «перевод внутри одного счёта в другую валюту» не реализована: без `targetAccountId`
  валюта получателя = валюта источника.
- `PATCH` без `currencyId` сохраняет текущую валюту; перенос в кошелёк другой валюты создаёт счёт в валюте операции.
- `isManualRate` перевода вычисляется сравнением с текущим курсом; у перенесённых переводов — `false`.
- В `postings` денормализованы `operation_date` и `transaction_kind` (индексы истории счёта).
- id проводки `Main` = id транзакции.
- При создании перевода счёт-источник читается до взятия блокировки (кошельки известны только после чтения).
- `WalletCommandsLockOrderTests`: после смены валюты кошелька корректировки остаются в валюте своего счёта.

## Что осталось для S6
- Интеграционные тесты других модулей (33 падения): BalanceHistory, Wallets, Funds, Budgeting, Reporting,
  ReferenceData, Audit (`sourceOperationId`, старые пути `/wallets/{id}/stated-balances`, операции без `currencyId`,
  SQL по старым таблицам `operations.operations`).
- `backend/scripts/stage2-reconcile-account-balances.sql` устарел (читает старые таблицы) — заменить ссылки в
  чек-листе релиза на `issue46-reconcile-account-balances.sql` или удалить.
- Contract-миграция удаления старых таблиц (`operations.operations`, `operation_spill_parts`, `transfers`) — после
  согласия владельца (П46.7), предварительно — `issue46-verify.sql`.
- Документация (`docs/api`, `docs/database`, `PROGRESS.md`) по результатам S1 — не редактировалась в этом потоке.
