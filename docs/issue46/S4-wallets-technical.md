# Issue #46, поток S4: Wallets + технические модели — итог

Ветка `i46-s4`. План — `docs/PROGRESS.md`, П46.2 (Р2, Р3, Р11–Р13), П46.5 (строка S4); решение — ADR-0014 §1, §7. `docs/PROGRESS.md` этим потоком не менялся.

## Что сделано

### Wallets (Р2, Р3)
- Удалены `Wallet.ChangeCurrency`, `Account.ChangeCurrency`, `ChangeWalletCurrencyCommand` (UC-06), эндпоинт `PUT /wallets/{id}/currency` и контракт `WalletChangeCurrencyRequest`, исключения `WalletCurrencyChangeNotAllowedException` и `WalletHasSeveralAccountsException` (и их маппинг в `WalletsProblemDetails`). Валюта счёта неизменяема; событие `WalletCurrencyChanged` больше никто не порождает. Тип события остался `[Obsolete]` (S0) — его удаляет S6.
- Из ответа `Wallet` (API и `WalletDto`) убраны устаревшие поля `currencyId` и `initialBalance` (ADR-0013 §10) — по `docs/api/openapi.yaml`. Валюта и начальный баланс — только у счетов (`accounts[]`). Удалён `Wallet.DefaultAccount` («счёт по умолчанию» для этих полей).
- Автосоздание счёта (`Wallet.EnsureAccount`, `IWalletBalanceGateway.EnsureAccountAsync`, К1/К7) не менялось.
- Пользовательский сценарий «сменить валюту пустого кошелька» покрыт добавлением счёта, сменой валюты отображения (`PATCH`) и удалением пустого счёта — интеграционный тест `WalletsApiTests.ReplaceCurrencyOfAnEmptyWallet_AddAccountSwitchDisplayCurrencyDeleteOldAccount`.
- `Account.CurrentBalance` описан в коде как материализованная проекция (`InitialBalance` + Σ проводок не удалённых транзакций, ADR-0014 §1). Новое поведение не вводилось: в плане нет решения о пересчёте в Wallets. Сверку `current − initial = Σ postings` по каждому счёту делает V3 из `backend/scripts/issue46-verify.sql` (поток S1, П46.4).

### Подписчики `WalletCurrencyChanged` в зоне S4
- BalanceHistory: удалён `WalletCurrencyChangedHandler` (пересборка слепков в новой валюте) и его регистрация в `BalanceHistoryModuleExtensions`.
- ExchangeRates: удалён `WalletCurrencyChangedHandler` (сигнал обновления курсов) и регистрация; комментарии `IExchangeRateRefreshSignal`/`ExchangeRatesModuleExtensions` перечисляют актуальные события (`AccountAdded`, `WalletDisplayCurrencyChanged`).
- Audit: `WalletCurrencyChangedAuditHandler` помечен `[Obsolete]` и не удалён — его регистрация в `AuditModuleExtensions.cs` (файл S1). Существующие записи аудита `CurrencyChanged` не меняются.
- Planning: обновлён только комментарий в `PlanningModuleExtensions.cs`.

### Технические модели
- **`AuditEntry` (Р12):** больше не наследует `AggregateRoot<AuditEntryId>` — `sealed class` с `Id: AuditEntryId`, равенство по `Id` (`IEquatable<AuditEntry>`), без событий и методов изменения. Маппинг (`AuditEntryConfiguration`) и таблица не менялись, миграции нет; правила `audit_entries_no_update/no_delete` (ADR-0006) остаются.
- **`BalanceSnapshot` (Р11):** код не менялся — уже не `AggregateRoot`, ключ `(account_id, snapshot_date)`; события нужны аудиту и каскадному пересчёту. Документацию (ddd-model: «материализованная проекция») обновляет S9.
- **`ExchangeRateQuote`/`HistoricalExchangeRate`/`HistoricalRateCoverage` (Р13):** код не менялся, кроме удаления подписчика `WalletCurrencyChanged`.

### Тесты
- Unit: удалены тесты `ChangeCurrency`/`ChangeWalletCurrencyCommand` и подписчиков BalanceHistory/ExchangeRates; тесты устаревших полей переписаны на счета; добавлены `AuditEntryTests.AuditEntry_IsNotAnAggregateAndRaisesNoDomainEvents` и `Equality_IsById`.
- Integration: тесты `PUT /wallets/{id}/currency` заменены на проверки `PATCH` валюты отображения (только активная валюта, 400/404) и «эндпоинт удалён»; `CrossModuleContractsRegistrationTests` проверяет, что BalanceHistory и ExchangeRates не подписаны на `WalletCurrencyChanged`.
- Общий тестовый DTO `WalletResponse` (`tests/LupexWallet.IntegrationTests/Infrastructure/TestDataBuilder.cs`) теперь читает `accounts[]`. `CurrencyId`/`InitialBalance` у него — вычисляемые свойства первого счёта (счёта, созданного с кошельком), поэтому тесты других модулей не менялись.
- Результат в ветке: unit 1002/1002; интеграционные тесты зоны S4 (Wallets, ExchangeRates, BalanceHistory, Audit, CrossModuleContractsRegistrationTests) — зелёные; полный прогон IT — 467/470, три падения в чужих зонах (ниже).

## Передать другим потокам

- **S1** (`backend/src/Modules/Audit/Infrastructure/AuditModuleExtensions.cs`): удалить строку
  `services.AddScoped<INotificationHandler<DomainEventNotification<WalletCurrencyChanged>>, WalletCurrencyChangedAuditHandler>();`
  и упоминание `WalletCurrencyChanged` в комментарии над регистрациями Wallets (строка ~55). После этого класс `WalletCurrencyChangedAuditHandler` в `WalletAuditHandlers.cs` удаляет S6 вместе с типом события.
- **S1** (`tests/LupexWallet.IntegrationTests/Operations/WalletCommandsLockOrderTests.cs`): тесты `ChangeWalletCurrency_QueuedBehindStatedBalanceOfTheSameWallet_…` и `ChangeWalletCurrency_QueuedBehindOperationOfTheSameWallet_…` вызывают удалённый `PUT /wallets/{id}/currency` и падают — удалить или переписать на другую команду Wallets под блокировкой кошелька (например, `DELETE /wallets/{id}/accounts/{accountId}`).
- **S3a** (`tests/LupexWallet.IntegrationTests/Funds/FundsApiTests.cs`): `WalletWithReserve_CannotBeArchivedDeletedOrChangeCurrency_UntilReleased` проверяет 409 от удалённого `PUT …/currency` (теперь 404) — убрать эту часть теста.
- **S6:** удалить тип `WalletCurrencyChanged` и `WalletCurrencyChangedAuditHandler`, когда на них не останется ссылок (Operations — S1).
- **S9:** ddd-model (Wallet без смены валюты, `AuditEntry` — не агрегат, `BalanceSnapshot` и курсы — технические модели), `api-design.md`/`user-scenarios.md` (UC-06 удалён), schema.md без изменений.
