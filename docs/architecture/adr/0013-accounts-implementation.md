# ADR-0013: Счета — реализация (размещение, идентификаторы, порты, части списания, кросс-курсы)

> **Частично заменено [ADR-0032](./0032-wallet-reserves.md).** Обязательная привязка резерва к счёту, его валюта, ключ позиции и освобождение по счёту ниже могут отражать прежнюю модель. Для этих правил приоритет имеет ADR-0032.

## Статус

**Принято (2026-12-02), технические решения этапа 2.** Бизнес-правила — [ADR-0012](./0012-multi-currency-wallets.md) (М1–М18) и [ADR-0010](./0010-financial-planning.md) §4; ответы владельца К1–К10 — `docs/PROGRESS.md`, «Этап 2 — детальный план». Этот ADR бизнес-правил не меняет, только фиксирует, как они реализуются.

**Состояние реализации:** реализовано (2026-12-02): W0 — контракт (`docs/api/openapi.yaml`), `AccountId`, сигнатуры портов; W1 — реализация по модулям (backend и UI); W1.5 — сведение: старые члены портов «по кошельку» и заглушки W0 удалены, все порты §3 зарегистрированы в DI. Миграции — `AddAccounts` (Wallets, Operations), `SnapshotsPerAccount` (BalanceHistory), `AllocationsPerAccount` (Funds), см. `docs/database/schema.md`. Не выпущено; сквозные тесты и ревью — W2–W3 (`docs/PROGRESS.md`). Деплой-зависимое (окно деплоя, проверочные запросы после миграции) — `docs/database/schema.md`, «Этап 2: миграции счетов».

## Контекст

ADR-0012 вводит счёт — часть кошелька в одной валюте. Нужно решить, где живёт счёт, как без потерь перевести на счета данные пяти модулей (Wallets, Operations, BalanceHistory, Funds, Reporting) на проде, как модули узнают о счетах и курсах, не нарушая границ модулей ([ADR-0001](./0001-modular-monolith.md) §2), и как хранить расход, списанный с нескольких счетов.

## Решение

### 1. Счёт — дочерняя сущность агрегата `Wallet`

- `Account` живёт в модуле Wallets (таблица `wallets.accounts`) как дочерняя сущность `Wallet`, не отдельный агрегат: инварианты «не больше одного счёта на валюту, архивный тоже занимает валюту» (М1), «последний счёт не удаляется», «счёт с историей не удаляется, а архивируется» (М16, К8) проверяются внутри кошелька.
- Поля счёта: `AccountId`, `CurrencyId`, начальный и текущий баланс, `AccountingStartDate` (своя у счёта, М12, К4), `IsArchived`, `CreatedAt`. У `Wallet` появляется `DisplayCurrencyId` (М4, М14 — любая активная валюта); `CurrencyId` и балансы кошелька из модели уходят (колонки в БД остаются, см. §2).
- `Wallet.ApplyAccountDelta(accountId, delta)` проверяет валюту счёта. События: `WalletBalanceChanged` несёт `AccountId`; новые `AccountAdded` (с признаком «создан автоматически»), `AccountRemoved`, `AccountArchived`, `AccountUnarchived` (возврат из архива операцией, §9), `WalletDisplayCurrencyChanged`. Подписчики: Audit — все (сущность `Wallet`, действия `AccountAdded`, `AccountRemoved`, `AccountArchived`, `AccountUnarchived`, `DisplayCurrencyChanged`; у `BalanceChanged` — поле `Account[<accountId>].BalanceDelta`); BalanceHistory и Operations — `AccountRemoved` (удаление слепков и корректирующих сумм счёта); ExchangeRates — `AccountAdded`, `WalletDisplayCurrencyChanged` (сигнал обновления курсов и истории).
- События Operations получают необязательные `AffectedAccountIds` (счёт C и счета частей; у `OperationUpdated` — ещё прежние), `CorrectionRecalculated`/`CorrectionRemoved` — `AccountId`, `TransferCreated` — счета источника и получателя (объявлены в W0, заполняются с W1).
- Тип `AccountId` — в SharedKernel (как `WalletId`): на счёт ссылаются операции, слепки, аллокации и расходы фондов.

### 2. Счёт перенесённого кошелька получает id кошелька

- Миграция «кошелёк → один счёт» (М5) создаёт счёт с `id = wallet.id` (`AccountId.OfMigratedWallet`). Перенос ссылок в остальных схемах — `account_id = wallet_id`: миграции модулей не читают чужие схемы и не зависят от порядка применения (`Program.cs` применяет их в прежнем порядке).
- Первый счёт **нового** кошелька (создан вместе с ним, `POST /wallets`) получает id кошелька по тому же правилу: кошелёк с одним счётом выглядит одинаково, перенесён он или создан, а старые ссылки и запросы по `walletId` (совместимость, §10) указывают на этот счёт. Счета, добавленные позже (вручную или автоматически), получают новые id.
- SQL переноса идемпотентен (`ON CONFLICT DO NOTHING`, `WHERE account_id IS NULL`) и вынесен константой (как `DebtsToFundsTransfer.Sql`), чтобы его можно было повторить вручную. Ничего не удаляется: `wallets.currency_id`, `initial_balance_amount`, `current_balance_amount`, `wallet_id` в операциях, переводах, слепках, аллокациях, расходах и снятиях фондов остаются (`wallet_id` — денормализация для фильтров и истории); удаление — отдельным релизом с согласия владельца.
- Таблица миграций по модулям — `docs/PROGRESS.md`, «Этап 2», раздел 3.

### 3. Порты

Существующие порты получили члены «по счёту»; старые члены «по кошельку» удалены в W1.5 (`IWalletBalanceGateway.GetAsync/ApplyDeltaAsync`, `IWalletDirectory.GetAllWalletIdsAsync`, `IWalletTotalsSource.GetAllAsync`, `IWalletOperationsLookup.GetDailyDeltasUpToAsync`, прежняя перегрузка `IOperationRecorder.RecordAsync`, `IFundReservationsLookup.GetReservedByWalletAsync`, `IWalletBalanceOnDateLookup.GetBalanceOnDateAsync`). Новые порты — по способам ADR-0001 §2.

| Порт | Владелец объявления | Реализация | Что добавлено |
|---|---|---|---|
| `IWalletBalanceGateway` | Wallets.Application (способ 3) | Wallets.Infrastructure | `GetAccountAsync`, `GetAccountsAsync`, `EnsureAccountAsync` (создаёт счёт валюты, если его нет: К1, К7, вопрос 8; архивный счёт валюты возвращает из архива: К10, §9), `ApplyAccountDeltaAsync`; `AccountBalanceInfo`; `IWalletRepository.GetByAccountIdAsync` — внутри Wallets. Свежесть (ревью W3, C1): читающие члены возвращают состояние БД без отслеживания, пишущие перечитывают кошелёк, уже отслеживаемый в области запроса (если в нём нет несохранённых изменений), — дельта никогда не применяется к балансу, прочитанному до блокировки кошелька |
| `IWalletDirectory` | Wallets.Application | Wallets.Infrastructure | `GetAllAccountsAsync` — все счета для слепков |
| `IWalletCurrencySet` | Wallets.Application | Wallets.Infrastructure | основная валюта = валюта отображения основного кошелька, набор = валюты счетов ∪ валюты отображения; `GetPrimaryCurrencyIdAsync` — только основная валюта, одним запросом (кросс-курсы, §6) |
| `IWalletTotalsSource` | Wallets.Application | Wallets.Infrastructure | `GetAllWithAccountsAsync` — кошельки со счетами (архивные включены) |
| `IAccountBalanceConverter` | Wallets.Application (способ 4: ExchangeRates.Application → Wallets.Application, обратная ссылка — цикл) | ExchangeRates.Infrastructure | пересчёт балансов счетов в валюту отображения по последним курсам; счёт без курса исключается |
| `IAccountHistorySource` | Wallets.Application (способ 4) | Operations.Infrastructure | есть ли у счёта операции или части списания (К8: удалить или архивировать); `GetAccountsWithHistoryAsync` — для набора счетов двумя запросами (`GET /wallets` без N+1, ревью W3 R4) |
| `IAccountReservationProbe` | Wallets.Application (способ 4) | Funds.Infrastructure | есть ли резерв активного фонда на счёте |
| `IWalletOperationsLookup` | Operations.Application (способ 3) | Operations.Infrastructure | `GetDailyAccountDeltasUpToAsync` — суточные дельты счёта: основные строки + части списания |
| `IOperationFactsLookup` | Operations.Application | Operations.Infrastructure | `OperationFact` + `AccountId` (обязателен с ревью W3 N3: подстановки «счёт с id кошелька» в Funds и Debts удалены — такой счёт мог быть удалён), `Parts` (`OperationPartFact`) |
| `IOperationRecorder` | Operations.Application | Operations.Infrastructure | `RecordAsync(OperationRecordRequest)` — валюта и явные части; `RecordedOperation` + `AccountId` (обязателен), `Parts` |
| `IAccountReservedAmountSource` | Operations.Application (способ 4: Funds.Application → Operations.Application) | Funds.Infrastructure | резервы по счетам — для добирания только свободного (М10, К2 = Б) |
| `IFundReservationsLookup` | Funds.Application (способ 3) | Funds.Infrastructure | `GetReservedByAccountAsync` для Reporting |
| `IWalletBalanceOnDateLookup` | BalanceHistory.Application (способ 3) | BalanceHistory.Infrastructure | `GetAccountBalanceOnDateAsync` для исторической общей суммы |
| `IExchangeRateLookup` | ExchangeRates.Application (способ 3) | ExchangeRates.Infrastructure | сигнатура прежняя; пары без прямого курса — кросс-курс (§6) |

Новые ссылки проектов (W1, без циклов, проверяет `backend/scripts/check-architecture.mjs`): Operations.Application → ExchangeRates.Application (курс части и перевода), Funds.Application → ExchangeRates.Application (пересчёт резервов и расходов), BalanceHistory.Application → ExchangeRates.Application (исторический курс, §8). Остались без изменений и по-прежнему «по кошельку»: `IWalletHistorySource` (история кошелька для его удаления) и `IWalletReservationProbe` (резерв на любом счёте кошелька запрещает архив и удаление кошелька).

### 4. Баланс кошелька в валюте отображения

Wallets считает баланс кошелька при чтении (`GET /wallets`, `GET /wallets/{id}`) через `IAccountBalanceConverter`: сумма счетов, включая архивные (К8), по последним известным курсам; счёт без курса не входит и перечисляется в `excludedAccountIds`, дата курса — `balanceRatesAsOfDate`. Баланс кошелька не хранится — он меняется вместе с курсом без операций (ADR-0012 «Последствия»).

Reporting (`total-amount`, `free-funds`, `cash-flow-forecast`) суммирует счета (архивные включены) через `IWalletTotalsSource.GetAllWithAccountsAsync`, каждый — по курсу своей валюты к основной. Счёт без курса не входит в итоги: в `total-amount` и `free-funds` он перечислен в `excludedAccounts[]` (кошелёк, ни один счёт которого не учтён, — ещё и в `excludedWallets[]`); в `cash-flow-forecast` форма ответа прежняя, поэтому такой счёт кошелька, который в остальном учтён, попадает в `missingRates[]` (по позиции на счёт), а кошелёк без учтённых счетов — в `excludedWallets[]`. Ни одно исключение не молчаливое.

### 5. Части списания — дочерние строки операции

*Изменено [ADR-0014](./0014-unified-transaction-with-postings.md) §1 (issue #46, 0.9.0):* часть списания — проводка `Spill` транзакции расхода в `operations.postings` (вместе с проводкой `Main` счёта C); `AppliedDelta` и таблица `operation_spill_parts` больше не используются (таблица осталась в БД без маппинга). Очередь добирания, курсы и правила частей не изменились.

- Операция хранит `AccountId` (счёт C валюты операции) и `AppliedDelta` — эффект только на счёт C. Добрано с других счетов — дочерние `OperationSpillPart` (таблица `operations.operation_spill_parts`): `AccountId`, `CurrencyId` счёта, `Amount` (списано в валюте счёта, со знаком), `CoveredAmount` (покрыто в валюте C), `Rate` = |Amount| / CoveredAmount, `IsManualRate`. Инвариант: −AppliedDelta + Σ CoveredAmount = Amount.
- Удаление, восстановление и аудит — операции целиком (части — дочерние, как ноги у перевода; в аудите эффект частей виден через `AppliedDelta` и записи `BalanceChanged` по счетам). Части считаются сервером (`ExpenseSplitPolicy`) при создании и при правке суммы, даты, кошелька или валюты самой операции и хранятся; правки других операций их не пересчитывают (М11, К3). Клиент может прислать части явно (М7) — сервер проверяет: только расход, счета из того же кошелька и не счёт C, по одной части на счёт, суммы > 0, Σ CoveredAmount ≤ Amount.
- Очередь добирания: счёт C — в пределах положительного баланса; далее неархивные счета кошелька по убыванию свободных средств (баланс − резервы фондов через `IAccountReservedAmountSource`, К2 = Б) в пересчёте на C по текущему курсу, каждый — в пределах своих свободных средств; остаток — минус на счёте C (М6, вопрос 7). Счёт со свободными средствами без курса к C → без явных частей `400 rate-required`. Архивные счета в очередь не входят и не принимаются в явных частях (М18, К10 «Б»; правило — `ArchivedAccountRules.CanSpillFrom` в Operations). Счёт, дата начала учёта которого позже даты операции, тоже не входит в очередь и не принимается в явных частях (`invalid-parts`) — у него нет баланса на эту дату (Q13; выведено при реализации).
- Предложение частей без записи — `POST /operations/expense-split` (та же политика).
- В9 (снятие резерва фонда расходом в счёт фонда или платежом кредита) — на каждом затронутом счёте (C и счета частей) на сумму части в валюте счёта, не больше аллокации; `FundLinkedRelease` получает `AccountId`.

### 6. Кросс-курсы — в ExchangeRates

Курсы по-прежнему хранятся к основной валюте ([ADR-0004](./0004-currencies-and-exchange-rates.md) §4). `ExchangeRateLookup` (`ExchangeRateResolver`) считает любую пару через **текущую** основную валюту P (`IWalletCurrencySet.GetPrimaryCurrencyIdAsync`): `X→P` — хранимый курс (`isCross = false`), `P→X` — обратный ему, иначе `rate(from→P) / rate(to→P)`, дата — более ранняя из двух; то же для исторического курса (последний известный на дату). Курсы к другой валюте — остаток от прежней основной до ближайшего обновления, которое их удаляет (ADR-0004 §9), — не используются ни как «прямая пара», ни как общая цель кросс-курса: иначе после смены основной валюты курс части списания или зачисления перевода (хранится навсегда) мог бы посчитаться по устаревшим курсам или через произвольную общую валюту (ревью W3, R5). Без основной валюты (нет кошельков) курса между разными валютами нет. Следствие: после смены основной валюты (основной кошелёк сменился или сменил валюту отображения) и до фонового обновления курсов, которое запускается этим же событием (ADR-0004 §5), курсов между разными валютами нет — счета исключаются из пересчёта (`excludedAccountIds`), расход с добиранием и перевод с конвертацией требуют явных частей или `targetAmount` (`rate-required`); это видно клиенту, а не скрыто пересчётом по курсам прежней основной валюты. Для графиков `IExchangeRateLookup.GetHistoricalRatesAsync` отдаёт курсы всех дат диапазона за фиксированное число запросов (по два на ногу: ближайший курс до начала и строки диапазона), а не по запросу на день и счёт (ревью W3, R3). Потребители (Reporting, Budgeting, Funds, Operations, BalanceHistory, Wallets через `IAccountBalanceConverter`) получают кросс-курс без своих изменений. Для клиента — `GET /exchange-rates/rate?from=&to=` (`isCross`).

### 7. Перевод с конвертацией и созданием счёта получателя

*Изменено [ADR-0014](./0014-unified-transaction-with-postings.md) §3 (issue #46, 0.9.0):* перевод — не агрегат `Transfer` над двумя операциями, а транзакция вида `Transfer` с проводками `TransferSource` (−Amount) и `TransferTarget` (TargetAmount, `Rate`, `IsManualRate`). Конвертация, создание счёта получателя и правило Q10 не изменились; `SourceWalletId`/`TargetWalletId` — кошельки проводок. Без `targetAccountId` и `targetCurrencyId` валюта зачисления — валюта источника.

`Transfer`: `SourceAccountId`, `TargetAccountId`, `Amount` (списание), `TargetAmount` (зачисление), `Rate` = TargetAmount / Amount; `SourceWalletId`/`TargetWalletId` остаются. Одна валюта — `TargetAmount = Amount` (Q10); разные — по умолчанию текущий кросс-курс, клиент может прислать свою сумму (М2). Получатель задаётся счётом либо кошельком и валютой (по умолчанию — валюта источника): нет счёта — `IWalletBalanceGateway.EnsureAccountAsync` создаёт его в той же транзакции (М15, К7). Удаление перевода созданный счёт не удаляет (у счёта есть история — нога перевода).

### 8. История баланса — слепки по счёту, график кошелька при запросе

`BalanceSnapshot` — по счёту, ключ (`AccountId`, дата), `WalletId` — колонка. Каскадный пересчёт, плановая задача и досоздание пропусков работают по счетам (`IWalletDirectory.GetAllAccountsAsync`, `IWalletOperationsLookup.GetDailyAccountDeltasUpToAsync`). График кошелька в валюте отображения (М13, К5) — `GET /wallets/{id}/display-balance-history`: BalanceHistory считает его при запросе из слепков счетов и исторических курсов `IExchangeRateLookup.GetHistoricalRateAsync` (курс этой даты, иначе последний известный на неё), ничего не хранит; счёт без курса на дату исключается из точки. Точки — за [max(`from`, самая ранняя дата начала учёта счетов кошелька), min(`to`, сегодня)]: раньше первого счёта графика нет, будущих дат нет. Заявленный баланс и корректирующая сумма — по счёту, уникальность (счёт, дата).

### 9. Архив счёта

`IsArchived` у счёта (К8): счёт без операций удаляется (`DELETE …/accounts/{id}`, слепки и корректирующие суммы — вместе с ним, как у кошелька, ADR-0002 §2), счёт с операциями — `POST …/accounts/{id}/archive`. Архивный счёт остаётся в балансе кошелька, общей сумме, свободных средствах и истории; скрыт из выбора в клиенте. Резерв активного фонда запрещает удаление и архив (как у кошелька).

К10 решён владельцем — вариант «Б» (2026-12-02 14:20 UTC; ADR-0012 М18). Правила собраны в одном месте — `ArchivedAccountRules` (Wallets.Domain и Operations.Application):
- последний неархивный счёт кошелька нельзя ни архивировать, ни удалить — `409 account-is-last`;
- новая операция (в том числе исполнение плана, платёж кредита, расход фонда), правка операции, переносящая её на другой счёт, и перевод в валюте архивного счёта записываются на этот счёт (второго счёта той же валюты не бывает, М1) и **возвращают его из архива**: `IWalletBalanceGateway.EnsureAccountAsync` → `Wallet.EnsureAccount` снимает `IsArchived` и публикует `AccountUnarchived` (аудит `Wallet`/`AccountUnarchived`, поле `Account[<id>].IsArchived` true → false);
- восстановление удалённой операции и правка, оставляющая операцию на её счёте, счёт из архива не возвращают;
- архивные счета не участвуют в добирании (§5);
- отдельного эндпоинта «вернуть из архива» нет.

### 10. Совместимость контракта

Для перенесённых кошельков (один счёт, валюта отображения = валюте счёта) старые поля и запросы дают прежний результат: старый SPA из кэша service worker работает до обновления. Старые поля помечены `deprecated` в `openapi.yaml` (`Wallet.currencyId`, `Wallet.initialBalance`, `PUT /wallets/{id}/currency`, `TransferCreateRequest.sourceWalletId`, `FundAllocationRequest.walletId`, `WalletFreeFunds.currencyId`) и удаляются в следующем minor. Запрос без счёта для кошелька с несколькими счетами — `400 account-required` (или `currency-required` для операции).

**Выполнено (2026-12-04, issue #46, версия 0.9.0; [ADR-0014](./0014-unified-transaction-with-postings.md) §7):** все перечисленные устаревшие поля и `PUT /wallets/{id}/currency` удалены из кода и `openapi.yaml`; удалён и путь `PUT /wallets/{walletId}/stated-balances/{date}` без счёта. `currencyId` в `POST /operations` и в `IOperationRecorder` обязателен всегда (`400 currency-required`), `sourceAccountId` в `POST /transfers` и `accountId` в резерве фонда — тоже. Совместимости со старым SPA больше нет: он обновляется при запуске (`core/pwa/app-update.ts`).

## Последствия

- W1 шёл параллельно по модулям: каждый бэкенд-вызов опирался только на сигнатуры §3 и подставлял фейки чужих портов в unit-тестах; после сведения (W1.5) старых членов портов «по кошельку» нет, сквозные интеграционные тесты — W2.
- Ошибки Wallets, возникшие внутри команды другого модуля (`EnsureAccountAsync`, `ApplyAccountDeltaAsync`), Host отвечает тем же Problem Details, что и эндпоинты Wallets (`WalletsProblemDetails`): `400 wallet-validation-error`, `409 wallet-conflict`, `409 account-currency-exists`, `409 wallet-has-reservations`; «не найдено» — `500`, как у других модулей (`docs/api/api-design.md`, «Ошибки вложенных команд»).
- В BalanceHistory, Funds и Operations появляется зависимость от ExchangeRates.Application (§3) — граф остаётся ацикличным.

## Отклонённые варианты

- **`Account` — отдельный агрегат модуля Wallets.** Инварианты «один счёт на валюту» и «последний счёт» потребовали бы согласования двух агрегатов в одной транзакции; выигрыша по конкурентности нет (один пользователь).
- **Новые id счетов + таблица соответствия кошелёк → счёт в миграциях.** Миграции модулей читали бы схему Wallets и зависели бы от порядка применения; `account_id = wallet_id` этого не требует.
- **Части списания — отдельные операции (по одной на счёт).** Удаление, восстановление и аудит пришлось бы связывать вручную, как до появления перевода; расход перестал бы быть одной записью для бюджета и фонда.
- **Кросс-курс в каждом потребителе.** Дублирование правила «дата — более ранняя из двух» в пяти модулях.
- **Хранить график кошелька в валюте отображения.** Устаревал бы при каждой загрузке исторического курса и смене валюты отображения; считается при запросе (М13).
