# Issue #46, поток S6 — сборка, тесты, очистка переходного кода

Ветка `claude/project-thread-5ry8u2` после слияния S1–S5 (`2f9975f`). План — `docs/PROGRESS.md` (П46.5, П46.8), модель — ADR-0014.

## Итог

| Проверка | До S6 (после слияния) | После S6 |
|---|---|---|
| `dotnet build --no-incremental` | 0 ошибок; предупреждения CS0618 (тесты на старых конструкторах событий), CS0028, CS1998 | 0 ошибок, 0 предупреждений |
| Unit (`LupexWallet.UnitTests`) | 1014/1014 | 1010/1010 (−4 случая удалённого конструктора, см. ниже) |
| Integration (`LupexWallet.IntegrationTests`, PostgreSQL 16) | 444/491, 47 падений | 496/496 (+5 новых) |
| `dotnet ef migrations has-pending-model-changes` (10 DbContext) | — | изменений нет у всех |
| Frontend `ng build` | — | успешно (прежние предупреждения о бюджете SCSS) |
| Frontend `ng test --watch=false` | — | 84 файла, 1038/1038 |
| `npm run check:boundaries` | — | без нарушений |
| e2e (Playwright, локально) | не запускались | 41/42 (1 падение — нет сети до Frankfurter, см. §6) |

## 1. Удалённый переходный код (S0 `[Obsolete]`, мосты)

- `OperationCreated/Updated/Deleted/Restored`: старые конструкторы, свойства `WalletId`/`PreviousWalletId`; `AffectedAccountIds`/`PreviousAffectedAccountIds` стали ненулевыми.
- `CorrectionCurrencyChanged`, `TransferCreated/Deleted/Restored` (тип событий).
- `OperationFact`: старый конструктор, `WalletId`, `AccountId`, `AppliedDelta`, `IsTransferLeg`, `IsCorrection`, `Parts`; тип `OperationPartFact`; мост `LegacyFacts` (основная проводка — `PostingFacts.Primary`).
- `RecordedOperation`: старый конструктор, `WalletId`, `AccountId`, `Parts`.
- `OperationTypeLookupResult`: старый конструктор, `BehaviorKindId`, `BehaviorKindCode`; мост `LegacyBehaviorCodes` (последнее место со старыми кодами и GUID видов поведения).
- `IOperationTypeLookup.FindActiveByBehaviorKindCodeAsync` и его реализация.
- SharedKernel: `OperationBehaviorKindId`, `TransferId`.
- Wallets: `WalletCurrencyChanged`; Audit: `WalletCurrencyChangedAuditHandler` (регистрация в `AuditModuleExtensions.cs` уже была снята в S1, исправлен комментарий).
- `BalanceHistory`: путь «пересчитать все счета кошелька» остаётся только для `CorrectionRecalculated` без счёта; комментарий обновлён.
- Текст `CurrencyRequiredException` («В кошельке несколько счетов…») заменён на «Укажите валюту операции (currencyId).» — валюта обязательна всегда (Р3).

## 2. Down миграций Funds/Debts/Planning после S1 (решение)

Выбран вариант «Down честно работает по фактической схеме»: `NaturalKeysAndFactsOnly` (Funds), `LoanValuesAndFactsOnly` (Debts) и `ExecutionAmountFromFacts` (Planning) заполняют копии/сумму сначала из `operations.transactions` + проводки `Main`, затем из `operations.operations` (данные до деплоя). Если операции нет нигде — прежнее понятное `RAISE EXCEPTION '… cannot be reverted …'`, ничего не меняется. Миграции ещё не выпущены, поэтому правка их `Down` допустима; `Up` и снапшоты не менялись.

Следствие: `Stage2DownGuardsTests.FundsDown_WithASpendingAtAManualRate_Fails` снова проходит с исходным ожиданием (`AllocationsPerAccount cannot be reverted`) — `NaturalKeysAndFactsOnly` откатывается, падает следующая миграция, как и было задумано.

## 3. Переписанные тесты (под новую модель)

- Перевод без типа операции: убраны вызовы `CreateOperationTypeIdAsync("Transfer")` (10 тестов в Operations, BalanceHistory, Reporting, Audit); `POST /transfers` — `sourceAccountId` вместо `sourceWalletId` (BalanceHistory, Reporting, Audit).
- `POST /operations` с обязательным `currencyId`: BalanceHistory, Funds (`FundsApiTests`, `DebtsToFundsTransferTests`), Reporting (`PlanningReportsApiTests`), ReferenceData, Wallets (`WalletsApiTests`, `WalletsNestedCommandErrorsTests`).
- `FundSpendingsApiTests.Spending_MovedToAnotherWalletAndCurrency…`: перенос в кошелёк другой валюты с явным `currencyId` (запасной путь «валюта единственного счёта» удалён по Р3).
- SQL по старым таблицам → `operations.transactions`/`postings`: `StatedBalanceAtomicityTests`, `AccountRemovedCrossModuleTests`, `WalletsApiTests`, `AuditApiTests.ReconciliationOfAStaleCorrection…`.
- `AuditApiTests.DeleteAndRestoreTransfer_…`: аудит перевода — только сущность `Transfer` (Created/Deleted/Restored), записей `Operation` по id перевода нет, ног нет.
- `OperationsApiTests.CreateOperation_WithTransferBehaviorKindDirectly_ReturnsBadRequest`: тип с поведением `Transfer` создаётся SQL-вставкой (как строка старых данных), API его не создаёт.
- `PlanningApiTests.Create_Validation`: вместо типа `Transfer` — тип `DeltaAdjustment` (план не принимает) и проверка, что тип `Transfer` не создаётся (400).
- `WalletCommandsLockOrderTests`: два теста `ChangeWalletCurrency_*` (удалённый `PUT /wallets/{id}/currency`) переписаны на `DELETE /wallets/{id}/accounts/{accountId}` — тот же контракт порядка блокировок для оставшейся команды Wallets с подписчиками под блокировкой кошелька.
- `FundsApiTests.WalletWithReserve_CannotBeArchivedOrDeleted_UntilReleased`: убрана часть про `PUT …/currency`.
- Unit: события в тестах BalanceHistory/Audit/Operations — целевые конструкторы; `OperationEventHandlersTests`: тест «событие без счетов → все счета кошелька» заменён на «перевод между кошельками пересчитывает обе стороны и только их», «перенос без счетов» — на перенос с явными счетами.
- Предупреждения CS0028/CS1998 в тестах устранены (`Main` → `MainPosting`, синхронный тест).

## 4. Удалённые проверки (функциональность удалена планом)

- `OperationTypeTests.LookupResult_LegacyConstructor_MapsOldCodes` (4 случая) — старый конструктор `OperationTypeLookupResult` удалён (П46.8).
- `OperationBehaviorAsCodeMigrationTests`: две проверки `FindActiveByBehaviorKindCodeAsync` — метод удалён (Р14).
- `CrossModuleContractsRegistrationTests`: проверки «никто не подписан на `WalletCurrencyChanged`/`CorrectionCurrencyChanged`» — типы событий удалены (ADR-0014 §7).
- `FundsApiTests`: проверка 409 от `PUT /wallets/{id}/currency` — эндпоинт удалён (Р2).

## 5. Новые регрессионные тесты (критерии приёмки issue)

`Operations/UnifiedTransactionsMigrationTests` (данные старого формата → миграция):
- `Migration_KeepsTheDailyBalanceOfEveryAccount_AndTheOperationHistory` — баланс каждого счёта на каждый из 11 дней по старому журналу = баланс через API (`/wallets/{id}/balance?date&accountId`) = Σ проводок; история: каждая запись — одна строка, перевод — одна строка вместо двух ног, сумма расхода с частью списания и заявленный баланс сохранены. Покрыты доходы, расходы, мультивалютное списание, переводы (в т. ч. с конвертацией и удалённый), корректировка дельтой, корректирующая сумма, удалённый расход.
- `MigratedRecords_RetroactiveEdit_DeleteAndRestore_KeepBalancesCorrectionsAndHistoryConsistent` — правки задним числом перенесённых операций (корректирующая сумма пересчитывается, заявленный баланс держится), удаление/восстановление перенесённого расхода с частью списания, восстановление/удаление перенесённого удалённого перевода (через `/transfers`) и живого (через `/operations/{id}`); затем `issue46-reconcile-account-balances.sql` пуст и инвариант кошельков выполняется.
- `MigratedExpenses_LinkedToAFundALoanAPlanAndABudget_AreCountedOnce` — расход фонда (150 с частью списания — ровно 150), платёж кредита (50), исполнение плана (30) и бюджет месяца (230 = 150 + 50 + 30: часть списания, переводы, корректировки и удалённый расход не входят).

Down: `NaturalKeysAndFactsOnlyMigrationTests.Down_WithLinksOfTheNewVersion_RefillsTheCopiesFromTheTransactions` (Funds + Debts, текущие значения после правки), `PlanningApiTests.ExecutionAmountFromFacts_Down_RefillsTheAmountFromTheTransaction`.

Отчёты (Reporting) читают балансы счетов и порты Funds/Planning/Debts (S3b), операции напрямую не читают — их эквивалентность следует из проверок балансов и связей выше.

## 6. e2e

Прогон против локального стека: хост API (`dotnet run`, Development) на PostgreSQL 16, база `lupex_e2e`, `ng serve` на 4200, Chromium из `/opt/pw-browsers`. Порт 5086 был занят чужим процессом (ручная проверка потока S1 на базе `s1_manual`), поэтому API запускался на 5087 — `apiBaseUrl` в `environment.development.ts` и `API_BASE_URL` в `e2e/fixtures.ts` правились только на время прогона и откачены (не закоммичены). Внешний Frankfurter заблокирован прокси: справочник доступных валют (EUR, USD, GBP, CHF «Swiss Franc», JPY, RUB) и последние курсы EUR/USD/GBP засеяны SQL. Спеки запускались по одной с паузой 70 с (лимит логина 5/мин).

| Спека | Результат |
|---|---|
| `wallets` | 5/5 |
| `operations` | 3/3 |
| `transfers` (вкл. «перевод одной строкой в „Операции“») | 4/4 |
| `stated-balance` | 3/3 |
| `multi-currency` | 7/7 |
| `reference-data` | 1/1 (первый прогон упал из-за засеянного русского названия CHF вместо английского от Frankfurter; после исправления засева — зелёный) |
| `funds` | 1/1 |
| `balance-history` | 3/3 |
| `exchange-rates` | 2/3 — `without a primary wallet "Обновить сейчас" still loads the list of available currencies` ждёт успешный `POST /exchange-rates/refresh`, который в этом окружении получает 403 от прокси (502 API). С #46 не связан |
| `ui-v2-shell` | 2/2 |
| `wallet-card-menu` | 7/7 |
| `field-select-arrow` | 2/2 |

Не запускались `capture-3-fixes`, `capture-v03-screenshots`, `responsive-visual` — это съёмка скриншотов для ручного просмотра, а не проверки.

## Не сделано / для следующих потоков

- `backend/scripts/stage2-reconcile-account-balances.sql` (читает старые таблицы) не удалён: на него ссылаются исторические записи `CHANGELOG.md` 0.8.0 и `docs/PROGRESS.md`; ссылку в `docs/database/schema.md` заменить на `issue46-reconcile-account-balances.sql` — S9.
- Документация (`docs/api`, `docs/database/schema.md`, ddd-model, `api-design.md` — в т. ч. «`currencyId` обязателен, если счетов больше одного») — S9.
- Contract-миграция удаления старых таблиц/колонок — после ВОПРОСА 1 (П46.7).
