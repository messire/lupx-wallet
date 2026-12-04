# Issue #46, поток S2 — ReferenceData

Ветка `i46-s2`. Основание: `docs/PROGRESS.md` (П46.2 Р1/Р14, П46.4 п.1, П46.5 строка S2, П46.8), ADR-0014 §2, `docs/api/openapi.yaml`.

## Что сделано

**Домен.**
- `OperationType.Behavior: OperationKind` (SharedKernel) вместо `BehaviorKindId`. `OperationType.Create` принимает только `Income`, `Expense`, `DeltaAdjustment` (`OperationKinds.IsOperationTypeBehavior`), иначе `OperationTypeBehaviorNotAllowedException` (400).
- Удалены: сущность `OperationBehaviorKind` (коды и фиксированные GUID), `OperationType.SystemTransferId`, `IsSystem`, `EnsureNotSystem`, `SystemOperationTypeProtectedException`. Тип с любым именем, в том числе «Перевод», деактивируется и удаляется по общим правилам.
- Новый `Domain/OperationTypeBehaviors.cs` — вычисляемый список видов поведения с русскими названиями (Доход, Расход, Ручная корректировка) и строгий разбор кода из API.

**Application / API** (по `openapi.yaml`).
- `GET /operation-behavior-kinds` → `[{code, name}]` из `OperationKinds.OperationTypeBehaviors`, без id и без обращения к БД.
- `OperationType`: `behaviorKind` (строка) вместо `behaviorKindId`/`isSystem`. `POST /operation-types` принимает `behaviorKind`. Код `Transfer`, `StatedBalanceCorrection`, прежний `Adjustment`, число или пустое значение — 400.
- `GET /operation-types?behaviorKind=` вместо `behaviorKindId`. Недопустимое значение — 400.
- Из deactivate и delete убраны ответы 409 для системного типа.

**`IOperationTypeLookup`** (S0).
- `OperationTypeLookup.GetAsync` строит результат целевым конструктором `(Id, Name, OperationKind Behavior, IsActive)`.
- `[Obsolete]`-члены S0 не удалены. `FindActiveByBehaviorKindCodeAsync` оставлен до S6. Он понимает старые коды, а для `Transfer` ничего не находит, потому что миграция деактивировала такие типы.
- Мост `LegacyBehaviorCodes` теперь сам хранит старые коды и 4 GUID: доменного класса больше нет. Это единственное место в коде, где они остались. Удаляется в S6.

**Инфраструктура.**
- `OperationTypeConfiguration`: колонка `behavior_kind text NOT NULL`, CHECK `ck_operation_types_behavior_kind IN ('Income','Expense','DeltaAdjustment','Transfer')`. FK и индекс на `behavior_kind_id` больше не маппятся.
- Удалены `OperationBehaviorKindConfiguration`, `OperationBehaviorKindRepository`, `IOperationBehaviorKindRepository` и `DbSet`.

**Миграция `20261204190359_OperationBehaviorAsCode`** (expand + backfill, ничего не удаляет).
- Up:
  1. Добавляет `behavior_kind`.
  2. Заполняет её из `operation_behavior_kinds.code`, `Adjustment` → `DeltaAdjustment`.
  3. Ставит `NOT NULL` и CHECK.
  4. Деактивирует типы с поведением `Transfer`: системный `5f3b0c1e-…` и созданные вручную. `updated_at = now()`.
  5. Делает `behavior_kind_id` NULL-допустимой. FK, индекс и таблица `operation_behavior_kinds` остаются: по ним читает backfill Operations (S1), удалить их можно только contract-миграцией (ВОПРОС 1).
- Down:
  1. Восстанавливает `behavior_kind_id` из кода, в том числе для типов, созданных новым кодом.
  2. Возвращает `NOT NULL`.
  3. Реактивирует системный тип перевода, если его имя свободно.
  4. Удаляет `behavior_kind`.
- Миграция `SeedSystemTransferOperationType` (#45) сохранена ради истории, обновлён только её комментарий.
- `dotnet ef migrations has-pending-model-changes` — изменений нет.

**Currency / AvailableCurrency** — не объединялись (Р1), их код и правила не менялись.

## Проверка

- `dotnet build` — 0 ошибок.
- Unit-тесты: 1034/1034 (все). В `ReferenceData/OperationTypeTests`:
  - поведение и запрет `Transfer`/`StatedBalanceCorrection`;
  - тип с именем «Перевод» не защищён;
  - вычисляемый список и строгий разбор;
  - старый конструктор `OperationTypeLookupResult`.
- Интеграционные тесты `ReferenceData/**`: все зелёные.
  - `ReferenceDataApiTests`: вычисляемый список без id; создание с `behaviorKind` и проверка через `IOperationTypeLookup`; 400 для недопустимых кодов; фильтр `?behaviorKind=`; после сброса системного типа нет.
  - Новый `OperationBehaviorAsCodeMigrationTests` на старых данных: откат к `SeedSystemTransferOperationType`, вставка строк в старом формате (доход, расход, `Adjustment`, системный и пользовательский перевод, неактивный тип), Up, проверка; повторный Up, Down, снова Up.
- Вручную на отдельной БД `s2_manual`: `ef database update` до предыдущей миграции, вставка старых строк через psql, Up, проверка, Down, проверка, Up. Результат совпал с ожидаемым: смысл строк и старые id сохранены.

## Изменения вне зоны S2 (минимальные, без них не собрать или не пройти тесты зоны)

- `tests/LupexWallet.IntegrationTests/Infrastructure/ApiTestFixture.cs`. Пересев системного типа на самом деле находился здесь, а не в `LupexWalletApiFactory`. Пересев удалён. `operation_behavior_kinds` по-прежнему исключена из Respawn: таблица остаётся в БД для backfill и тестов.
- `tests/LupexWallet.IntegrationTests/Infrastructure/TestDataBuilder.cs` (общий хелпер IT):
  - `OperationBehaviorKindResponse(Code, Name)`;
  - удалён `GetBehaviorKindIdAsync`;
  - `CreateOperationTypeAsync(code)` отправляет `behaviorKind`, сигнатура прежняя, `"Adjustment"` по-прежнему принимается и отправляется как `DeltaAdjustment`.
  
  Возможен конфликт слияния с S1, если S1 тоже правит этот файл.

## Отклонения и что осталось другим потокам

- **`OperationBehaviorKindId` (SharedKernel) не удалён**, остаётся `[Obsolete]`. На него ссылаются `[Obsolete]`-члены S0 (`OperationTypeLookupResult`: старый конструктор и `BehaviorKindId`), которые потокам удалять запрещено, а также unit-тесты чужих модулей: Operations, Funds, Debts, Budgeting, Planning. Удаление переходит к S6 вместе с мостом `LegacyBehaviorCodes`.
- **Тесты переводов S1 в этой ветке падают ожидаемо.** IT переводов Operations и MultiCurrency (`TransfersApiTests`, `MultiCurrencyTestHelpers`, вызовы `CreateOperationTypeIdAsync("Transfer")`) рассчитаны на активный системный тип «Перевод». После миграции и без пересева его нет, а тип `Transfer` нельзя создать. Старый `CreateTransferCommand` получает `null` из `FindActiveByBehaviorKindCodeAsync`. Это закрывает S1: перевод без типа операции.
  Полный прогон IT в ветке: 443 из 485 зелёные, 42 падают, и все они связаны с переводом или с типом `Transfer`:
  - S1: `TransfersApiTests` (20), `MultiCurrency/TransferAndAccountScenariosTests` (4), `StatedBalanceConcurrencyTests` (6), а также по одному тесту в `OperationsApiTests`, `StatedBalanceApiTests`, `ArchivedAccountApiTests`, `StaleAccountReadTests`, `RecordLifecycleConcurrency/AtomicityTests` и `ReconcileAccountBalancesScriptTests`;
  - чужие модули (по одному тесту): `Audit/AuditApiTests`, `BalanceHistory/BalanceHistoryApiTests`, `Reporting/ReportingApiTests`;
  - S3b: `Budgeting/BudgetingApiTests` и `Planning/PlanningApiTests.Create_Validation`, где тип с поведением `Transfer` создаётся как «недопустимый» пример; его нужно заменить проверкой, что `Transfer` недопустим уже при создании типа.
- **Окно деплоя.** Пока работает старый контейнер, он создаёт типы с `behavior_kind_id` без `behavior_kind`, и такая вставка упадёт на `NOT NULL`. Новый контейнер создаёт типы без `behavior_kind_id`, и старый код их не увидит. Последствия ограничены созданием типа в момент деплоя. Смягчение — деплой без активности (П46.4). Catch-up для справочника не нужен: строк без `behavior_kind` быть не может.
- **Frontend (S5):** `isSystem`, `behaviorKindId` и `listOperationBehaviorKinds` с id больше не приходят.
