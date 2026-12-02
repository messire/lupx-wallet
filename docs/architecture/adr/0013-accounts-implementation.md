# ADR-0013: Счета — реализация (размещение, идентификаторы, порты, части списания, кросс-курсы)

## Статус

**Принято (2026-12-02), технические решения этапа 2.** Бизнес-правила — [ADR-0012](./0012-multi-currency-wallets.md) (М1–М17) и [ADR-0010](./0010-financial-planning.md) §4; ответы владельца К1–К9 — `docs/PROGRESS.md`, «Этап 2 — детальный план». Этот ADR бизнес-правил не меняет, только фиксирует, как они реализуются.

**Состояние реализации:** W0 — контракт (`docs/api/openapi.yaml`), тип `AccountId` и сигнатуры портов (§3) в коде; реализации портов — заглушки `NotImplementedException` до W1 (список — `docs/PROGRESS.md`, W0). Остальное — W1–W2.

## Контекст

ADR-0012 вводит счёт — часть кошелька в одной валюте. Нужно решить, где живёт счёт, как без потерь перевести на счета данные пяти модулей (Wallets, Operations, BalanceHistory, Funds, Reporting) на проде, как модули узнают о счетах и курсах, не нарушая границ модулей ([ADR-0001](./0001-modular-monolith.md) §2), и как хранить расход, списанный с нескольких счетов.

## Решение

### 1. Счёт — дочерняя сущность агрегата `Wallet`

- `Account` живёт в модуле Wallets (таблица `wallets.accounts`) как дочерняя сущность `Wallet`, не отдельный агрегат: инварианты «не больше одного счёта на валюту, архивный тоже занимает валюту» (М1), «последний счёт не удаляется», «счёт с историей не удаляется, а архивируется» (М16, К8) проверяются внутри кошелька.
- Поля счёта: `AccountId`, `CurrencyId`, начальный и текущий баланс, `AccountingStartDate` (своя у счёта, М12, К4), `IsArchived`, `CreatedAt`. У `Wallet` появляется `DisplayCurrencyId` (М4, М14 — любая активная валюта); `CurrencyId` и балансы кошелька из модели уходят (колонки в БД остаются, см. §2).
- `Wallet.ApplyBalanceDelta(accountId, delta)` проверяет валюту счёта. События: `WalletBalanceChanged` несёт `AccountId`; новые `AccountAdded` (с признаком «создан автоматически»), `AccountRemoved`, `AccountArchived`, `WalletDisplayCurrencyChanged`. События объявлены в W0, чтобы подписчики (BalanceHistory, ExchangeRates, Audit) писались параллельно; публикует их агрегат с W1.
- События Operations получают необязательные `AffectedAccountIds` (счёт C и счета частей; у `OperationUpdated` — ещё прежние), `CorrectionRecalculated`/`CorrectionRemoved` — `AccountId`, `TransferCreated` — счета источника и получателя (объявлены в W0, заполняются с W1).
- Тип `AccountId` — в SharedKernel (как `WalletId`): на счёт ссылаются операции, слепки, аллокации и расходы фондов.

### 2. Счёт перенесённого кошелька получает id кошелька

- Миграция «кошелёк → один счёт» (М5) создаёт счёт с `id = wallet.id` (`AccountId.OfMigratedWallet`). Перенос ссылок в остальных схемах — `account_id = wallet_id`: миграции модулей не читают чужие схемы и не зависят от порядка применения (`Program.cs` применяет их в прежнем порядке).
- SQL переноса идемпотентен (`ON CONFLICT DO NOTHING`, `WHERE account_id IS NULL`) и вынесен константой (как `DebtsToFundsTransfer.Sql`), чтобы его можно было повторить вручную. Ничего не удаляется: `wallets.currency_id`, `initial_balance_amount`, `current_balance_amount`, `wallet_id` в операциях, переводах, слепках, аллокациях, расходах и снятиях фондов остаются (`wallet_id` — денормализация для фильтров и истории); удаление — отдельным релизом с согласия владельца.
- Таблица миграций по модулям — `docs/PROGRESS.md`, «Этап 2», раздел 3.

### 3. Порты

Существующие порты получают члены «по счёту» рядом со старыми (старые удаляются в W1, когда переходят все потребители); новые порты — по способам ADR-0001 §2.

| Порт | Владелец объявления | Реализация | Что добавлено |
|---|---|---|---|
| `IWalletBalanceGateway` | Wallets.Application (способ 3) | Wallets.Infrastructure | `GetAccountAsync`, `GetAccountsAsync`, `EnsureAccountAsync` (создаёт счёт валюты, если его нет: К1, К7, вопрос 8), `ApplyAccountDeltaAsync`; `AccountBalanceInfo` |
| `IWalletDirectory` | Wallets.Application | Wallets.Infrastructure | `GetAllAccountsAsync` — все счета для слепков |
| `IWalletCurrencySet` | Wallets.Application | Wallets.Infrastructure | сигнатура прежняя; основная валюта = валюта отображения основного кошелька, набор = валюты счетов ∪ валюты отображения |
| `IWalletTotalsSource` | Wallets.Application | Wallets.Infrastructure | `GetAllWithAccountsAsync` — кошельки со счетами (архивные включены) |
| `IAccountBalanceConverter` | Wallets.Application (способ 4: ExchangeRates.Application → Wallets.Application, обратная ссылка — цикл) | ExchangeRates.Infrastructure | пересчёт балансов счетов в валюту отображения по последним курсам; счёт без курса исключается |
| `IAccountHistorySource` | Wallets.Application (способ 4) | Operations.Infrastructure | есть ли у счёта операции или части списания (К8: удалить или архивировать) |
| `IAccountReservationProbe` | Wallets.Application (способ 4) | Funds.Infrastructure | есть ли резерв активного фонда на счёте |
| `IWalletOperationsLookup` | Operations.Application (способ 3) | Operations.Infrastructure | `GetDailyAccountDeltasUpToAsync` — суточные дельты счёта: основные строки + части списания |
| `IOperationFactsLookup` | Operations.Application | Operations.Infrastructure | `OperationFact` + `AccountId`, `Parts` (`OperationPartFact`) — необязательные параметры, прежние вызовы компилируются |
| `IOperationRecorder` | Operations.Application | Operations.Infrastructure | `RecordAsync(OperationRecordRequest)` — валюта и явные части; `RecordedOperation` + `AccountId`, `Parts` |
| `IAccountReservedAmountSource` | Operations.Application (способ 4: Funds.Application → Operations.Application) | Funds.Infrastructure | резервы по счетам — для добирания только свободного (М10, К2 = Б) |
| `IFundReservationsLookup` | Funds.Application (способ 3) | Funds.Infrastructure | `GetReservedByAccountAsync` для Reporting |
| `IWalletBalanceOnDateLookup` | BalanceHistory.Application (способ 3) | BalanceHistory.Infrastructure | `GetAccountBalanceOnDateAsync` для исторической общей суммы |
| `IExchangeRateLookup` | ExchangeRates.Application (способ 3) | ExchangeRates.Infrastructure | сигнатура прежняя; пары без прямого курса — кросс-курс (§6) |

Новые ссылки проектов (W1, без циклов, проверяет `backend/scripts/check-architecture.mjs`): Operations.Application → ExchangeRates.Application (курс части и перевода), Funds.Application → ExchangeRates.Application (пересчёт резервов и расходов), BalanceHistory.Application → ExchangeRates.Application (исторический курс, §8).

### 4. Баланс кошелька в валюте отображения

Wallets считает баланс кошелька при чтении (`GET /wallets`, `GET /wallets/{id}`) через `IAccountBalanceConverter`: сумма счетов, включая архивные (К8), по последним известным курсам; счёт без курса не входит и перечисляется в `excludedAccountIds`, дата курса — `balanceRatesAsOfDate`. Баланс кошелька не хранится — он меняется вместе с курсом без операций (ADR-0012 «Последствия»).

### 5. Части списания — дочерние строки операции

- Операция хранит `AccountId` (счёт C валюты операции) и `AppliedDelta` — эффект только на счёт C. Добрано с других счетов — дочерние `OperationSpillPart` (таблица `operations.operation_spill_parts`): `AccountId`, `CurrencyId` счёта, `Amount` (списано в валюте счёта, со знаком), `CoveredAmount` (покрыто в валюте C), `Rate` = |Amount| / CoveredAmount, `IsManualRate`. Инвариант: −AppliedDelta + Σ CoveredAmount = Amount.
- Удаление, восстановление и аудит — операции целиком (части — дочерние, как ноги у перевода). Части считаются сервером (`ExpenseSplitPolicy`) при создании и при правке суммы, даты, кошелька или валюты самой операции и хранятся; правки других операций их не пересчитывают (М11, К3). Клиент может прислать части явно (М7) — сервер проверяет: только расход, счета из того же кошелька и не счёт C, по одной части на счёт, суммы > 0, Σ CoveredAmount ≤ Amount.
- Очередь добирания: счёт C — в пределах положительного баланса; далее неархивные счета кошелька по убыванию свободных средств (баланс − резервы фондов через `IAccountReservedAmountSource`, К2 = Б) в пересчёте на C по текущему курсу, каждый — в пределах своих свободных средств; остаток — минус на счёте C (М6, вопрос 7). Счёт со свободными средствами без курса к C → без явных частей `400 rate-required`. Архивные счета в очередь не входят (*предложение*, CLARIFICATION К10).
- Предложение частей без записи — `POST /operations/expense-split` (та же политика).
- В9 (снятие резерва фонда расходом в счёт фонда или платежом кредита) — на каждом затронутом счёте (C и счета частей) на сумму части в валюте счёта, не больше аллокации; `FundLinkedRelease` получает `AccountId`.

### 6. Кросс-курсы — в ExchangeRates

Курсы по-прежнему хранятся к основной валюте ([ADR-0004](./0004-currencies-and-exchange-rates.md) §4). `ExchangeRateLookup`: нет прямой пары → `rate(from→P) / rate(to→P)`, дата — более ранняя из двух; то же для исторического курса (последний известный на дату). Потребители (Reporting, Budgeting, Funds, Operations, BalanceHistory, Wallets через `IAccountBalanceConverter`) получают кросс-курс без своих изменений. Для клиента — `GET /exchange-rates/rate?from=&to=` (`isCross`).

### 7. Перевод с конвертацией и созданием счёта получателя

`Transfer`: `SourceAccountId`, `TargetAccountId`, `Amount` (списание), `TargetAmount` (зачисление), `Rate` = TargetAmount / Amount; `SourceWalletId`/`TargetWalletId` остаются. Одна валюта — `TargetAmount = Amount` (Q10); разные — по умолчанию текущий кросс-курс, клиент может прислать свою сумму (М2). Получатель задаётся счётом либо кошельком и валютой (по умолчанию — валюта источника): нет счёта — `IWalletBalanceGateway.EnsureAccountAsync` создаёт его в той же транзакции (М15, К7). Удаление перевода созданный счёт не удаляет (у счёта есть история — нога перевода).

### 8. История баланса — слепки по счёту, график кошелька при запросе

`BalanceSnapshot` — по счёту, ключ (`AccountId`, дата), `WalletId` — колонка. Каскадный пересчёт, плановая задача и досоздание пропусков работают по счетам (`IWalletDirectory.GetAllAccountsAsync`, `IWalletOperationsLookup.GetDailyAccountDeltasUpToAsync`). График кошелька в валюте отображения (М13, К5) — `GET /wallets/{id}/display-balance-history`: BalanceHistory считает его при запросе из слепков счетов и исторических курсов `IExchangeRateLookup.GetHistoricalRateAsync` (курс этой даты, иначе последний известный на неё), ничего не хранит; счёт без курса на дату исключается из точки. Заявленный баланс и корректирующая сумма — по счёту, уникальность (счёт, дата).

### 9. Архив счёта

`IsArchived` у счёта (К8): счёт без операций удаляется (`DELETE …/accounts/{id}`, слепки и корректирующие суммы — вместе с ним, как у кошелька, ADR-0002 §2), счёт с операциями — `POST …/accounts/{id}/archive`. Архивный счёт остаётся в балансе кошелька, общей сумме, свободных средствах и истории; скрыт из выбора в клиенте. Резерв активного фонда запрещает удаление и архив (как у кошелька). *Предложение* (К10): последний неархивный счёт кошелька не архивируется; операция или перевод в валюте архивного счёта идёт на этот счёт (второго счёта той же валюты не бывает, М1); восстановления из архива нет, как и у кошелька.

### 10. Совместимость контракта

Для перенесённых кошельков (один счёт, валюта отображения = валюте счёта) старые поля и запросы дают прежний результат: старый SPA из кэша service worker работает до обновления. Старые поля помечены `deprecated` в `openapi.yaml` (`Wallet.currencyId`, `Wallet.initialBalance`, `PUT /wallets/{id}/currency`, `TransferCreateRequest.sourceWalletId`, `FundAllocationRequest.walletId`, `WalletFreeFunds.currencyId`) и удаляются в следующем minor. Запрос без счёта для кошелька с несколькими счетами — `400 account-required` (или `currency-required` для операции).

## Последствия

- До W1 члены портов «по счёту» — заглушки: вызывать их нельзя, старые члены работают как раньше; `dotnet build` и unit-тесты зелёные.
- W1 идёт параллельно по модулям: каждый бэкенд-вызов опирается только на сигнатуры §3 и подставляет фейки чужих портов в unit-тестах; сквозные интеграционные тесты — W2.
- В BalanceHistory, Funds и Operations появляется зависимость от ExchangeRates.Application (§3) — граф остаётся ацикличным.

## Отклонённые варианты

- **`Account` — отдельный агрегат модуля Wallets.** Инварианты «один счёт на валюту» и «последний счёт» потребовали бы согласования двух агрегатов в одной транзакции; выигрыша по конкурентности нет (один пользователь).
- **Новые id счетов + таблица соответствия кошелёк → счёт в миграциях.** Миграции модулей читали бы схему Wallets и зависели бы от порядка применения; `account_id = wallet_id` этого не требует.
- **Части списания — отдельные операции (по одной на счёт).** Удаление, восстановление и аудит пришлось бы связывать вручную, как до появления перевода; расход перестал бы быть одной записью для бюджета и фонда.
- **Кросс-курс в каждом потребителе.** Дублирование правила «дата — более ранняя из двух» в пяти модулях.
- **Хранить график кошелька в валюте отображения.** Устаревал бы при каждой загрузке исторического курса и смене валюты отображения; считается при запросе (М13).
