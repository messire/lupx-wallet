# Issue #46, поток S3a: Funds + Debts — итог

Ветка `i46-s3a`. Основа — контракты S0 (`OperationFact.Kind`/`Postings`, `RecordedOperation`, `OperationTypeLookupResult.Behavior`, `OperationRestored.WalletIds`). План — `docs/PROGRESS.md`, П46.2 (Р5–Р9), П46.4 п. 3–4, П46.5 (S3a).

## Что сделано

**Расход — по виду транзакции, не по знаку (ADR-0014 §4).**
- `PaymentFacts.IsLiveExpense` = `!IsDeleted && Kind == Expense`. Корректировка дельтой со знаком минус, перевод и корректирующая сумма расходом не считаются.
- `AccountShare.Of(...)` — проводки с отрицательной суммой по счетам (счёт C первым); общая реализация для `OperationFact` и `RecordedOperation`.
- `FundSpendingRecorder`/`ExpensePaymentRecorder` проверяют `Behavior == OperationKind.Expense`.
- В Funds и Debts не осталось обращений к `[Obsolete]`-членам контрактов S0 (CS0618 нет ни в коде, ни в тестах зоны).

**Р5 — связи без копий операции.**
- `FundSpending`: только `FundId`, `OperationId` (ключ), `ManualRate`, `ManualRateCurrencyId`, `CreatedAt`. Кошелёк, счёт C, сумма, валюта и дата — из факта транзакции (`FundSpendingValuation`). Ручной курс применяется, пока валюта операции равна `ManualRateCurrencyId` (`FundSpending.ManualRateFor`); иначе текущий курс (политика М8 не менялась).
- `LoanPayment`: только `OperationId` (ключ) и `CreatedAt`. `PaymentDto`/`PaymentResponse` без `id` (ключ — `operationId`), кошелёк/сумма/дата — из факта.
- Связь без факта (недостижимо при целостных данных, проверка V7) не показывается и не учитывается.

**Р6 — восстановление платежа по кредиту.** `IDebtObligationsLookup.LinkedObligationPayment` без `WalletId`; `Amount` — текущая сумма операции из факта в валюте кредита (`null`, если операция теперь в другой валюте). Правило то же, что у расхода фонда (ADR-0010 §3, «edited amount is picked up as is»). Кошелёк для снятия резерва при восстановлении — `OperationRestored.WalletIds[0]`. Правила подсчёта при правке/удалении/восстановлении не менялись.

**Р7, Р8 — естественные ключи.** `FundAllocation` — PK `(fund_id, account_id)`; `FundLinkedRelease` — PK `(fund_id, operation_id, account_id)`, объём снятого резерва и частичное восстановление прежние. Параллельный первый резерв ловится по `pk_fund_allocations` (409, как раньше по уникальному индексу).

**Р9 — график кредита.** `LoanScheduleItem` удалён; график — owned-коллекция значений `LoanScheduleEntry(DueDate, Amount)` с `Position` (порядок ввода), PK `(loan_id, position)`. Равенство значения — по дате и сумме (позиция — место в графике). `Loan.ScheduleItems` → `Loan.Schedule`. Замена графика целиком пишет строки с теми же ключами — EF обрабатывает как обновление (проверено IT).

**Р3/Р2.** `FundAllocationRequest.walletId` удалён, `accountId` обязателен (без него — 400 fund-validation-error). `ReserveFundCommand`/`ReleaseFundCommand` принимают `Guid AccountId`; `FundAccountResolver` — только по счёту; `FundAccountRequiredException`, `FundAccountWalletMismatchException` и тип `account-required` в Funds удалены. `FundAllocation.FollowAccountCurrency` удалён (валюта счёта неизменяема, ADR-0014 §7).

**Creditor** — оставлен справочником (Р4), не трогался.

## Миграции (только expand, ничего не удаляется)

- Funds `20261204191533_NaturalKeysAndFactsOnly`: `fund_spendings` — новая `manual_rate_currency_id` (заполнена из `currency_id` при `manual_rate IS NOT NULL`), `id, wallet_id, account_id, amount, currency_id, spending_date` NULL-допустимые и не маппятся, CHECK `amount > 0` снят, PK → `operation_id` (вместо `ux_fund_spendings_operation`); `fund_allocations` PK → `(fund_id, account_id)` (вместо `ux_fund_allocations_fund_account`), `id` NULL; `fund_linked_releases` PK → `(fund_id, operation_id, account_id)` (вместо уникального индекса), `id` NULL.
- Debts `20261204191806_LoanValuesAndFactsOnly`: `loan_schedule_items` — дубли `(loan_id, position)` перенумеровываются по `(due_date, position, id)` (V9), PK → `(loan_id, position)`, `id` NULL; `loan_payments` — `id, wallet_id, amount, payment_date` NULL, CHECK → `amount IS NULL OR amount > 0`, PK → `operation_id`. Таблицы `debts.debts`/`debt_repayments` не тронуты.
- `Down` обеих: восстанавливает суррогатные `id` (`gen_random_uuid()`), заполняет копии связей, созданных новой версией, из `operations.operations` (если там есть операция); если копию взять неоткуда — `RAISE EXCEPTION`, ничего не меняется (откат корректен только до первой записи новой версией, ADR-0014 §8).
- `dotnet ef migrations has-pending-model-changes` — пусто для Funds и Debts.

## Тесты

- Unit: 1016/1016. Новые/переписанные: `Debts/TransactionFacts.cs` (построитель фактов целевым конструктором), `AccountShareTests` (+ «расход по виду, не по знаку»), `RecordFundSpendingCommandHandlerTests` (+ ручной курс перестаёт действовать после смены валюты операции; расход, ставший корректировкой дельтой, не учитывается), `LinkedReserveReviewFixesTests`, `FundSpendingTests`, `FundTests` (вместо теста `FollowAccountCurrency`), `ReservationPolicyTests` (резолвер только по счёту), `LoanTests`.
- Integration (весь набор): 479/479 на локальном PostgreSQL. Новые: `Funds/NaturalKeysAndFactsOnlyMigrationTests` (Up на старой форме для Funds и Debts, перенумерация позиций, Down с восстановлением id, Down-guard), `LinkedReserveReviewFixesApiTests.RestoreLoanPayment_OfAnEditedPayment_IsWorthTheOperationsCurrentAmount` (Р6). `FundsApiTests` — резерв/снятие по `accountId`, старая форма `walletId` → 400. Хелпер `FundsTestHelpers.ReserveFundAsync` берёт единственный счёт кошелька из `GET /wallets/{id}`.

## Правки вне зоны

- `backend/tests/LupexWallet.IntegrationTests/Reporting/PlanningReportsApiTests.cs` (зона S3b), одна строка: локальный `ReserveAsync` шлёт `AccountId` вместо удалённого `WalletId` (первый счёт кошелька имеет id кошелька).

## Для S6 / других потоков

- После S1 новые расходы фондов и платежи не попадут в `operations.operations`. Тогда `Down` миграций S3a для связей, созданных новой версией, будет падать (`... cannot be reverted`) — это ожидаемо, но тест `Wallets/Stage2DownGuardsTests.FundsDown_WithASpendingAtAManualRate_Fails` (зона S4) ждёт текст `AllocationsPerAccount cannot be reverted` и упадёт. Варианты для S6: (A) расширить `Down` чтением `operations.transactions`/`postings` по фактической схеме S1; (B) принять в тесте любое из двух сообщений.
- `docs/api/openapi.yaml` (S0): описания `/funds/{id}/reserve` и `/release` ещё упоминают «старую форму `{walletId, amount}`» и `account-required` — противоречит схеме `FundAllocationRequest` без `walletId`. Поправить в S9.
- `PaymentResponse.amount.currencyId` по-прежнему — валюта кредита, даже если операцию перевели в другую валюту (поведение не менялось).
- Документация (S9): ddd-model (`FundSpending`, `LoanPayment`, `LoanScheduleEntry`, естественные ключи), `schema.md` (ключи, NULL-колонки, `manual_rate_currency_id`), ADR-0010 §3–§4 (Р6), api-design (`Payment` без `id`, `accountId` обязателен).
- Contract-миграция (ВОПРОС 1): удалить из `fund_spendings` `id, wallet_id, account_id, amount, currency_id, spending_date`; из `fund_allocations`/`fund_linked_releases`/`loan_schedule_items` — `id`; из `loan_payments` — `id, wallet_id, amount, payment_date`.
