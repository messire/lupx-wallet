# Issue #46, поток S5 — Frontend (итог)

Ветка `i46-s5`. Контракт — `docs/api/openapi.yaml` после S0 (ADR-0014). `docs/PROGRESS.md` не редактировался: итог для сведения в S6/S9 — этот файл.

## Что сделано

**Модели и сервисы API (`frontend/src/app/data-access/**`).**
- `operations`: типы `OperationKind`, `OperationTypeBehavior`, `PostingRole`, `Posting`, `OperationTransferInfo`; `Operation` — `kind`, `postings`, `transfer` вместо `isCorrection`/`transferId`/`parts`. `CreateOperationRequest.currencyId` обязателен. Фильтр `kind` в `list()`. `setStatedBalance(walletId, accountId, date, amount)` — только путь со счётом, путь `/wallets/{id}/stated-balances/{date}` удалён.
- `transfers`: `Transfer` без `sourceOperationId`/`targetOperationId`, с `isManualRate`; `CreateTransferRequest.sourceAccountId` обязателен, `sourceWalletId` удалён.
- `reference-data`: `OperationType.behaviorKind` (строка; `Transfer` — только у деактивированного типа до #46) вместо `behaviorKindId`/`isSystem`; `OperationBehaviorKind` = `{code, name}`; `listOperationTypes({ behaviorKind })`, `createOperationType(name, behaviorKind)`.
- `wallets`: удалены `Wallet.currencyId`, `Wallet.initialBalance` (метода `PUT /wallets/{id}/currency` во FE не было). `reporting`: удалён `WalletFreeFunds.currencyId`. `funds`: `FundAllocationRequest.accountId` обязателен, `walletId` удалён. `debts`: `Payment` без `id` (ключ — `operationId`, в списке платежей `track payment.operationId`).

**Экраны.**
- Вид поведения берётся из `type.behaviorKind`, отдельный запрос `GET /operation-behavior-kinds` убран там, где нужен был только для сопоставления id → код: бюджеты, кредиты, фонды, планы, дашборд, деталь кошелька, «Операции». Список видов запрашивают только формы создания типа (справочники и диалог «+ добавить новый»): значения — `Income`/`Expense`/`DeltaAdjustment`, фильтр «кроме Transfer» больше не нужен, бейдж «Системный» убран.
- Форма операции: сегмент «Корректировка» = `DeltaAdjustment` (в т. ч. `?kind=DeltaAdjustment` в URL), валюта обязательна (ошибка «Выберите валюту»), запрос всегда с `currencyId`.
- «Указать баланс»: счёт обязателен при выбранном кошельке; поиск корректирующей суммы дня — `GET /operations?kind=StatedBalanceCorrection`.
- «Операции»: вид строки, знак и цвет — по `operation.kind`, а не по типу операции. Части списания — по проводкам `Spill`. Перевод — **одной строкой**: бейдж «Перевод», в колонке «Кошелек» — «Кошелёк A (EUR) → Кошелёк B (USD)» (один кошелёк — «Кошелёк A: EUR → USD»), сумма «100.00 EUR → 110.00 USD» (одна сумма при одной валюте). Действия перевода: «Открыть перевод» (`/operations/transfers?walletId=<источник>`) и «История изменений» (`entityType=Transfer`, id перевода = id транзакции). Правка, удаление и восстановление перевода — по-прежнему на экране «Переводы» (формы разных действий раздельны).
- Деталь кошелька: перевод — одна строка «Перевод: A → B» с суммой стороны этого кошелька (−100 EUR у источника, +110 USD у получателя; обе суммы — при переводе между счетами одного кошелька). Странице кошельков добавлен вход `wallets` для имени второго кошелька.
- Дашборд: «последние операции» по-прежнему без переводов (теперь по `kind`), сумма — с кодом валюты операции, а не кошелька.

**Переключение «одна строка / две строки» (вопрос 2 владельцу, П46.7).** Единственная точка — `frontend/src/app/shared/transfers/transfer-rows.ts`, константа `TRANSFER_ROW_MODE` (`'single'` — вариант A, по умолчанию; `'perSide'` — вариант B: строка на каждую сторону со знаковой суммой, в истории кошелька — только стороны этого кошелька). Список «Операции» и деталь кошелька строят строки через `toOperationRows`. Вариант C (не показывать в общем списке) потребует ещё фильтра в `toOperationRows` — не сделан.

**Тесты.** Unit-тесты переписаны под контракт (фикстуры `kind`/`postings`/`transfer`, `behaviorKind`, обязательные `currencyId`/`accountId`, без запроса видов поведения); новые: `shared/transfers/transfer-rows.spec.ts`, строка перевода в «Операции», фильтр `kind`, отображение старого типа «Перевод». `ng build` — успешно (предупреждения о бюджете SCSS были и раньше); `ng test --watch=false` — 84 файла, 1038 тестов, все проходят; `check:boundaries` — без нарушений.

**e2e (не запускались — backend S1–S4 ещё не готов).** `fixtures.ts`: удалён `ensureTransferOperationType` (перевод не требует типа операции), поле формы типа — `behaviorKind`; `transfers.spec.ts`, `multi-currency.spec.ts` — без него; `stated-balance.spec.ts` — корректирующие суммы по `kind=StatedBalanceCorrection`; `transfers.spec.ts` — новый сценарий «перевод в „Операции“ одной строкой». Сценарии по ярлыку вида «Ручная корректировка» предполагают, что S2 сохранит это русское название для `DeltaAdjustment`.

## Правки вне путей S5 (минимальные, без них не собирается)

- `features/balance-history/pages/balance-history-page/balance-history-page.component.ts` — убран запасной `wallet.currencyId`.
- `features/exchange-rates/pages/exchange-rates-page/exchange-rates-page.component.ts` и его spec — `wallet.currencyId` → `displayCurrencyId`.
- e2e `fixtures.ts` — см. выше (общий помощник для спек S5).

## Открытые вопросы

- Вопрос 2 (П46.7): по умолчанию вариант A; переключение — `TRANSFER_ROW_MODE`.
- Фильтр «Вид» (например, «только переводы») в UI «Операции» не добавлялся: в требованиях его нет, а `?kind=` в URL экрана уже занят сегментом формы. API-клиент фильтр поддерживает.
