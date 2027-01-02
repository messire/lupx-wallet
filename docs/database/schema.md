# Схема базы данных (PostgreSQL)

Источники: [ddd-model.md](../architecture/ddd-model.md), [high-level-architecture.md](../architecture/high-level-architecture.md), ADR-0001…ADR-0006.

Технические идентификаторы (схемы, таблицы, колонки) — на английском (`snake_case`, идиоматично для PostgreSQL); пояснения — на русском.

## Общие соглашения

- **Схема на модуль**, согласно ADR-0001: `wallets`, `reference_data`, `operations`, `balance_history`, `exchange_rates`, `audit`. `Reporting` собственной схемы не имеет (только читает).
- **Без внешних ключей между схемами разных модулей.** Ссылка на сущность другого модуля хранится как обычная колонка `uuid` (например, `operations.wallet_id`), без `REFERENCES` на чужую схему — ссылочная целостность обеспечивается на уровне приложения (ADR-0001). Внешние ключи **внутри одной схемы** (например, `operations.postings.transaction_id → operations.transactions.id`) используются как обычно.
- **Идентификаторы** — `uuid`, генерируются на стороне приложения (не `gen_random_uuid()` в БД), чтобы агрегат мог знать свой Id сразу после создания в памяти, до сохранения (типично для .NET/EF Core). Рекомендуется генератор с сортируемым префиксом (например, UUIDv7) для лучшей локальности индекса — конкретная библиотека выбирается на этапе реализации, не фиксируется здесь.
- **Денежные суммы и курсы** — тип `numeric` без фиксированных precision/scale (произвольная точность, ADR-0005). Округление — только на уровне отображения (UI), не хранения.
- **Даты** — два разных типа осознанно: `date` для бизнес-дат (`operation_date`, `snapshot_date`, `rate_date`, `accounting_start_date` — это календарные даты без времени и часового пояса, так задумано доменной моделью), `timestamptz` для технических моментов времени (`created_at`, `occurred_at`, `fetched_at`).
- **Конкурентный доступ** — оптимистичная блокировка через системную колонку PostgreSQL `xmin`, отображаемую в EF Core как `[Timestamp]`/`IsRowVersion()`; отдельная колонка `row_version` не заводится.
- **Именование** — таблицы и колонки в `snake_case`; EF Core сопоставляет их с PascalCase-сущностями через `EFCore.NamingConventions` (техническая деталь реализации, не бизнес-решение).

## Схема `reference_data`

```sql
CREATE SCHEMA reference_data;

CREATE TABLE reference_data.operation_behavior_kinds (
    id          uuid PRIMARY KEY,
    code        varchar(32)  NOT NULL UNIQUE,  -- 'Income' | 'Expense' | 'Transfer' | 'Adjustment'
    name        varchar(200) NOT NULL,
    created_at  timestamptz  NOT NULL DEFAULT now(),
    updated_at  timestamptz  NOT NULL DEFAULT now()
);
-- Строки сеются один раз миграцией (Income/Expense/Transfer/Adjustment); без CRUD через API/UI.
-- Issue #46 (ADR-0014 §2): таблица больше не маппится и кодом не читается — вид поведения хранится строкой
-- в operation_types.behavior_kind. Оставлена до contract-миграции (вопрос 1, docs/PROGRESS.md П46.7):
-- по ней читает backfill миграции Operations UnifiedTransactions.

CREATE TABLE reference_data.wallet_types (
    id          uuid PRIMARY KEY,
    name        varchar(200) NOT NULL,
    is_active   boolean      NOT NULL DEFAULT true,
    created_at  timestamptz  NOT NULL DEFAULT now(),
    updated_at  timestamptz  NOT NULL DEFAULT now()
);
-- Уникальность имени только среди активных — позволяет переиспользовать имя после деактивации старого элемента.
CREATE UNIQUE INDEX ux_wallet_types_active_name
    ON reference_data.wallet_types (lower(name)) WHERE is_active;

CREATE TABLE reference_data.operation_types (
    id                 uuid PRIMARY KEY,
    name               varchar(200) NOT NULL,
    behavior_kind      text         NOT NULL,  -- issue #46: 'Income' | 'Expense' | 'DeltaAdjustment' ('Transfer' — только старые деактивированные строки)
    behavior_kind_id   uuid         NULL REFERENCES reference_data.operation_behavior_kinds(id),  -- устарела, не маппится (contract-миграция — вопрос 1)
    is_active          boolean      NOT NULL DEFAULT true,
    created_at         timestamptz  NOT NULL DEFAULT now(),
    updated_at         timestamptz  NOT NULL DEFAULT now(),
    -- ADR-0018 (#65, миграция OperationTypeHierarchy): дерево типов по направлению
    parent_id          uuid         NULL,      -- родитель того же behavior_kind; NULL — корень
    sort_order         integer      NOT NULL DEFAULT 0,  -- ручной порядок среди соседей
    icon               varchar(40)  NULL,      -- ключ набора иконок UI
    color              varchar(7)   NULL,      -- #RRGGBB
    CONSTRAINT ck_operation_types_behavior_kind
        CHECK (behavior_kind IN ('Income', 'Expense', 'DeltaAdjustment', 'Transfer')),
    CONSTRAINT ck_operation_types_icon CHECK (icon IS NULL OR icon ~ '^[a-z0-9-]{1,40}$'),
    CONSTRAINT ck_operation_types_color CHECK (color IS NULL OR color ~ '^#[0-9A-Fa-f]{6}$'),
    CONSTRAINT ck_operation_types_not_own_parent CHECK (parent_id IS NULL OR parent_id <> id),
    CONSTRAINT ck_operation_types_sort_order CHECK (sort_order >= 0),
    CONSTRAINT fk_operation_types_parent FOREIGN KEY (parent_id)
        REFERENCES reference_data.operation_types (id) ON DELETE RESTRICT
);
-- ADR-0018 §5 п. 4: имя уникально (без учёта регистра) среди АКТИВНЫХ соседей одного родителя и направления;
-- одинаковые имена в разных ветках допустимы. Заменил глобальный ux_operation_types_active_name.
CREATE UNIQUE INDEX ux_operation_types_active_sibling_name
    ON reference_data.operation_types
       (behavior_kind, coalesce(parent_id, '00000000-0000-0000-0000-000000000000'::uuid), lower(name))
    WHERE is_active;
CREATE INDEX ix_operation_types_parent_id ON reference_data.operation_types (parent_id);
CREATE INDEX ix_operation_types_behavior_kind ON reference_data.operation_types (behavior_kind_id);  -- устаревший, остаётся с колонкой

-- Миграция OperationTypeHierarchy (без потери данных): существующие строки сохраняют id, behavior_kind и
-- is_active, становятся корнями (parent_id NULL); sort_order = row_number() OVER (PARTITION BY behavior_kind
-- ORDER BY name, created_at, id) - 1. Проверки дерева (цикл, направление, активный родитель, корни
-- DeltaAdjustment) — в домене (OperationTypeTree) под advisory-lock дерева направления
-- (pg_advisory_xact_lock(hashtextextended('operation-type-tree:<behavior>', 0))); индекс имён и FK — страховка БД.
-- Down восстанавливает глобальный индекс имён и падает, если два активных типа с одним именем живут в разных ветках.

-- Активные валюты пользователя (ADR-0004, §7). Наличие строки = валюта активна; колонки is_active нет
-- (состояния «деактивирована» у валюты нет; колонка удалена миграцией AvailableCurrenciesAndNoDeactivation).
CREATE TABLE reference_data.currencies (
    id          uuid PRIMARY KEY,
    code        varchar(16)  NOT NULL,   -- напр. 'USD'; код из списка доступных валют (available_currencies), проверяется приложением, без FK
    name        varchar(200) NOT NULL,   -- английское название сервиса; синхронизируется при обновлении списка доступных
    created_at  timestamptz  NOT NULL DEFAULT now(),
    updated_at  timestamptz  NOT NULL DEFAULT now()
);
-- Код валюты уникален (регистронезависимо) — не более одной активной валюты на код.
CREATE UNIQUE INDEX ux_currencies_code ON reference_data.currencies (upper(code));

-- Миграция 20261204190359_OperationBehaviorAsCode (issue #46, expand): behavior_kind заполнена из
-- operation_behavior_kinds.code ('Adjustment' → 'DeltaAdjustment'); типы с поведением 'Transfer' (системный
-- тип «Перевод» из #45 и созданные вручную) деактивированы — у перевода нет типа операции (ADR-0014 §2).
-- Создать тип с поведением 'Transfer' приложение не даёт (400), CHECK допускает его только ради старых строк.

-- Список доступных валют — копия списка сервиса курсов (ADR-0004, §7). Пользователем не управляется;
-- заменяется целиком при каждом обновлении курсов (upsert по code, отсутствующие в ответе удаляются).
-- Нужен только для списков выбора и проверки «код есть среди доступных». Без FK на currencies в обе
-- стороны: валюта, исчезнувшая из сервиса, остается активной; ссылка идет по коду.
CREATE TABLE reference_data.available_currencies (
    code          varchar(16)  PRIMARY KEY,
    name          varchar(200) NOT NULL,   -- английское название из сервиса
    refreshed_at  timestamptz  NOT NULL    -- момент последнего обновления списка, затронувшего строку
);

-- Настройки пользователя (ADR-0020 §1, R0 #84, миграция 20261212203628_UserSettings, только добавление).
-- Ровно одна строка с фиксированным ключом. time_zone_id — часовой пояс IANA бизнес-даты («сегодня» всего
-- приложения). Миграция вставляет 'UTC' с is_time_zone_default = true (прежнее поведение, UI показывает, что пояс не
-- выбран); любой явный выбор, включая UTC, ставит false. Смена пояса не меняет сохранённые даты и историю.
CREATE TABLE reference_data.user_settings (
    id                    uuid        PRIMARY KEY,
    time_zone_id          varchar(64) NOT NULL,
    is_time_zone_default  boolean     NOT NULL,
    created_at            timestamptz NOT NULL,
    updated_at            timestamptz NOT NULL,
    CONSTRAINT ck_user_settings_singleton CHECK (id = '00000000-0000-0000-0000-000000000001')
);
```

## Схема `wallets`

```sql
CREATE SCHEMA wallets;

CREATE TABLE wallets.wallets (
    id                      uuid PRIMARY KEY,
    name                    varchar(200) NOT NULL,
    wallet_type_id          uuid         NOT NULL,   -- reference_data.wallet_types.id, без FK (ADR-0001)
    purpose_description     text,
    display_currency_id     uuid         NOT NULL,   -- валюта отображения (ADR-0012 §4), reference_data.currencies.id, без FK; этап 2
    currency_id             uuid,                    -- УСТАРЕЛО (этап 2): валюта до переноса на счета; без маппинга, снимок на момент миграции
    initial_balance_amount  numeric,                 -- УСТАРЕЛО (этап 2): без маппинга, снимок на момент миграции
    accounting_start_date   date         NOT NULL,   -- дата кошелька: её получают первый счёт и счета, созданные автоматически (К4)
    current_balance_amount  numeric,                 -- УСТАРЕЛО (этап 2): без маппинга; балансы — в wallets.accounts
    include_in_total        boolean      NOT NULL DEFAULT true,
    is_primary              boolean      NOT NULL DEFAULT false,
    is_archived             boolean      NOT NULL DEFAULT false,
    display_order           integer      NOT NULL DEFAULT 0,
    color                   varchar(32),
    icon                    varchar(64),
    created_at              timestamptz  NOT NULL DEFAULT now(),
    updated_at              timestamptz  NOT NULL DEFAULT now(),

    -- инвариант Q7/Q8: основной кошелек не может быть архивным и обязан быть включен в общую сумму
    CONSTRAINT ck_wallets_primary_not_archived CHECK (NOT (is_primary AND is_archived)),
    CONSTRAINT ck_wallets_primary_included_in_total CHECK (NOT is_primary OR include_in_total)
);

-- инвариант Q7: в системе не более одного основного кошелька (в сочетании с прикладной логикой — гарантированно ровно один)
CREATE UNIQUE INDEX ux_wallets_single_primary ON wallets.wallets ((is_primary)) WHERE is_primary;

CREATE INDEX ix_wallets_display_order ON wallets.wallets (display_order) WHERE NOT is_archived;
CREATE INDEX ix_wallets_wallet_type ON wallets.wallets (wallet_type_id);
-- ix_wallets_currency удалён миграцией AddAccounts (этап 2)

-- Этап 2 (ADR-0012 §1, ADR-0013 §1): счёт — дочерняя сущность агрегата Wallet, по одному на валюту.
CREATE TABLE wallets.accounts (
    id                      uuid PRIMARY KEY,        -- у перенесённого кошелька и у первого счёта нового кошелька = wallets.id (ADR-0013 §2)
    wallet_id               uuid         NOT NULL REFERENCES wallets.wallets (id) ON DELETE CASCADE,
    currency_id             uuid         NOT NULL,   -- reference_data.currencies.id, без FK
    initial_balance_amount  numeric      NOT NULL,
    current_balance_amount  numeric      NOT NULL,   -- кэш: initial + Σ applied_delta операций счёта + Σ частей списания с него
    accounting_start_date   date         NOT NULL,   -- своя у счёта (М12, К4)
    is_archived             boolean      NOT NULL,   -- К8; возврат из архива — автоматически новой операцией (К10 «Б»)
    created_at              timestamptz  NOT NULL
);

-- М1: не больше одного счёта на валюту в кошельке (архивный тоже занимает валюту)
CREATE UNIQUE INDEX ux_accounts_wallet_currency ON wallets.accounts (wallet_id, currency_id);
CREATE INDEX ix_accounts_currency ON wallets.accounts (currency_id);
```

**Баланс кошелька не хранится** (ADR-0013 §4): `GET /wallets` считает его при чтении — сумма `accounts.current_balance_amount` (архивные включены) в `display_currency_id` по последним курсам. Колонки `currency_id`, `initial_balance_amount`, `current_balance_amount` у `wallets.wallets` после миграции `AddAccounts` стали nullable и не маппятся (данные — снимок на момент миграции); их удаление — отдельным релизом с согласия владельца. Валюта используется (ADR-0002 §4), если она — валюта счёта или валюта отображения кошелька.

`ux_wallets_single_primary` — частичный уникальный индекс на константном условии `is_primary = true`: PostgreSQL позволяет не более одной строки, где это условие истинно, что на уровне БД гарантирует инвариант «ровно один основной кошелек» (в сочетании с обязательностью выбора основного на уровне приложения — БД сама по себе не может заставить *хотя бы один* быть основным, только не более одного).

## Схема `operations`

С issue #46 ([ADR-0014](../architecture/adr/0014-unified-transaction-with-postings.md)) одно действие пользователя — одна строка `operations.transactions` и её проводки `operations.postings`. Доход, расход, корректировка дельтой, перевод и корректирующая сумма заявленного баланса различаются колонкой `kind`. Прежние таблицы `operations`, `operation_spill_parts` и `transfers` остаются в БД нетронутыми, но не маппятся — см. «Устаревшие таблицы» ниже.

```sql
CREATE SCHEMA operations;

-- Финансовая транзакция (агрегат Operation, ADR-0014 §1). Миграция 20261204192349_UnifiedTransactions.
CREATE TABLE operations.transactions (
    id                     uuid PRIMARY KEY,
    kind                   varchar(32)  NOT NULL,  -- 'Income' | 'Expense' | 'Transfer' | 'DeltaAdjustment' | 'StatedBalanceCorrection'
    operation_type_id      uuid,        -- reference_data.operation_types.id, без FK; NULL у перевода и корректирующей суммы
    amount                 numeric      NOT NULL,  -- сумма действия пользователя: доход/расход/перевод > 0 (перевод — списание G в валюте источника = сумма перевода + комиссия),
                                                   -- корректировка дельтой — со знаком, корректирующая сумма — рассчитана системой, со знаком
    currency_id            uuid         NOT NULL,  -- валюта amount (для перевода — валюта источника), без FK
    stated_balance_amount  numeric,     -- заявленный баланс X (факт от пользователя); NOT NULL только у корректирующей суммы
    fee_mode               varchar(16), -- комиссия перевода (#120): 'Fixed' | 'Percent'; NULL — без комиссии
    fee_value              numeric,     -- введённое значение: сумма (Fixed) или процент (Percent)
    fee_amount             numeric,     -- комиссия F в валюте источника, точно (не округляется); amount − fee_amount = сумма перевода N
    description            varchar(255), -- описание дохода/расхода (#130, UC-14a): без пробелов по краям, ≤ 255 символов; NULL — нет описания
    operation_date         date         NOT NULL,
    created_at             timestamptz  NOT NULL,
    updated_at             timestamptz  NOT NULL,
    deleted_at             timestamptz,  -- NULL = не удалена; мягкое удаление (ADR-0002 §3) — одно на всю транзакцию и все её проводки

    CONSTRAINT ck_transactions_kind CHECK (kind IN ('Income', 'Expense', 'Transfer', 'DeltaAdjustment', 'StatedBalanceCorrection')),
    CONSTRAINT ck_transactions_stated_balance CHECK ((kind = 'StatedBalanceCorrection') = (stated_balance_amount IS NOT NULL)),
    CONSTRAINT ck_transactions_operation_type CHECK ((kind IN ('Transfer', 'StatedBalanceCorrection')) = (operation_type_id IS NULL)),
    CONSTRAINT ck_transactions_correction_not_deleted CHECK (kind <> 'StatedBalanceCorrection' OR deleted_at IS NULL),
    CONSTRAINT ck_transactions_amount_positive CHECK (kind NOT IN ('Income', 'Expense', 'Transfer') OR amount > 0),
    -- комиссия перевода (#120, ADR-0014 §3): три колонки вместе, только у перевода, сверх суммы перевода: amount = G = N + F, 0 < F < amount, процент — от N
    CONSTRAINT ck_transactions_fee_shape CHECK ((fee_mode IS NULL) = (fee_value IS NULL) AND (fee_mode IS NULL) = (fee_amount IS NULL)),
    CONSTRAINT ck_transactions_fee_transfer_only CHECK (fee_mode IS NULL OR kind = 'Transfer'),
    CONSTRAINT ck_transactions_fee_mode CHECK (fee_mode IS NULL OR fee_mode IN ('Fixed', 'Percent')),
    CONSTRAINT ck_transactions_fee_amount CHECK (fee_mode IS NULL OR (fee_value > 0 AND fee_amount > 0 AND fee_amount < amount)),
    CONSTRAINT ck_transactions_fee_fixed CHECK (fee_mode IS DISTINCT FROM 'Fixed' OR fee_amount = fee_value),
    CONSTRAINT ck_transactions_fee_percent CHECK (fee_mode IS DISTINCT FROM 'Percent' OR (fee_value < 100 AND fee_amount * 100 = (amount - fee_amount) * fee_value)),
    -- описание (#130, миграция 20261216214829_AddOperationDescription): только у дохода и расхода, пустое хранится как NULL
    CONSTRAINT ck_transactions_description_kind CHECK (description IS NULL OR kind IN ('Income', 'Expense')),
    CONSTRAINT ck_transactions_description_not_blank CHECK (description IS NULL OR btrim(description) <> '')
);
CREATE INDEX ix_transactions_date ON operations.transactions (operation_date);
CREATE INDEX ix_transactions_operation_type ON operations.transactions (operation_type_id);
-- #130: поиск по описанию (GET /operations?search=, ILIKE '%…%') и подсказки (по operation_type_id) отдельного индекса не имеют:
-- подсказки сужает ix_transactions_operation_type, поиск — прочие фильтры; pg_trgm не используется.
-- Миграция аддитивная; Down отказывается (RAISE EXCEPTION), если хоть у одной транзакции есть описание, — данные не теряются молча.

-- Проводка: изменение баланса одного счёта внутри транзакции (дочерняя owned-сущность Posting).
CREATE TABLE operations.postings (
    id                uuid PRIMARY KEY,
    transaction_id    uuid         NOT NULL REFERENCES operations.transactions (id) ON DELETE CASCADE,
    role              varchar(32)  NOT NULL,  -- 'Main' | 'Spill' | 'TransferSource' | 'TransferTarget'
    wallet_id         uuid         NOT NULL,  -- wallets.wallets.id, без FK (денормализация: фильтры, блокировки)
    account_id        uuid         NOT NULL,  -- wallets.accounts.id, без FK
    currency_id       uuid         NOT NULL,  -- валюта счёта
    amount            numeric      NOT NULL,  -- знаковая сумма в валюте счёта: эффект на баланс счёта
    position          integer      NOT NULL,  -- порядок: основная проводка (Main/TransferSource) первой, части списания — в порядке добирания
    covered_amount    numeric,     -- только Spill: покрыто, в валюте транзакции
    rate              numeric,     -- Spill и TransferTarget: курс (Spill — |amount| / covered_amount; TransferTarget — target / source)
    is_manual_rate    boolean      NOT NULL,  -- курс задан пользователем (М7, М2)
    operation_date    date         NOT NULL,  -- копия transactions.operation_date (неизменяемая денормализация для индексов)
    transaction_kind  varchar(32)  NOT NULL,  -- копия transactions.kind (для уникальности заявленного баланса)

    CONSTRAINT ck_postings_role CHECK (role IN ('Main', 'Spill', 'TransferSource', 'TransferTarget')),
    CONSTRAINT ck_postings_transaction_kind CHECK (transaction_kind IN ('Income', 'Expense', 'Transfer', 'DeltaAdjustment', 'StatedBalanceCorrection')),
    CONSTRAINT ck_postings_spill CHECK (
        (role = 'Spill') = (covered_amount IS NOT NULL)
        AND (role <> 'Spill' OR (amount < 0 AND covered_amount > 0 AND rate > 0))),
    CONSTRAINT ck_postings_rate CHECK ((role IN ('Spill', 'TransferTarget')) = (rate IS NOT NULL)),
    CONSTRAINT ck_postings_transfer_source_negative CHECK (role <> 'TransferSource' OR amount < 0),
    CONSTRAINT ck_postings_transfer_target_positive CHECK (role <> 'TransferTarget' OR (amount > 0 AND rate > 0))
);
CREATE INDEX ix_postings_account_date ON operations.postings (account_id, operation_date);
CREATE INDEX ix_postings_wallet_date  ON operations.postings (wallet_id, operation_date);
-- Защита от двойного учёта: не больше одной проводки на счёт в транзакции. Ведущая колонка transaction_id обслуживает
-- и внешний ключ на транзакцию — отдельного индекса по transaction_id нет.
CREATE UNIQUE INDEX ux_postings_transaction_account ON operations.postings (transaction_id, account_id);
-- Не более одного заявленного баланса на пару (счёт, дата) (ADR-0003 §6, п.8); заменил ux_operations_account_correction_date.
CREATE UNIQUE INDEX ux_postings_correction_account_date ON operations.postings (account_id, operation_date, transaction_kind)
    WHERE role = 'Main' AND transaction_kind = 'StatedBalanceCorrection';
```

**Баланс счёта.** Текущий баланс счёта (`wallets.accounts.current_balance_amount`) — материализованная проекция: начальный баланс + Σ `postings.amount` счёта по транзакциям с `deleted_at IS NULL`, включая корректирующие суммы, части списания и стороны переводов. Суточные дельты для слепков (`IWalletOperationsLookup.GetDailyAccountDeltasUpToAsync`) считаются так же. Удаление и восстановление транзакции включают и исключают все её проводки вместе. Проводки — история счёта (`IAccountHistorySource`), включая удалённые транзакции: такой счёт не удаляется, только архивируется. Сверка баланса каждого счёта с проводками — `backend/scripts/issue46-reconcile-account-balances.sql` (только чтение, ожидается 0 строк).

**Форма по видам** (проверяет агрегат; CHECK закрепляют то, что выразимо на уровне строки):
- `Income` — одна проводка `Main` = +`amount` на счёте валюты операции;
- `Expense` — одна проводка `Main` (≤ 0; 0, если всё покрыто другими счетами) и 0..n `Spill` на других счетах кошелька; −`Main` + Σ `covered_amount` = `amount`;
- `DeltaAdjustment` — одна проводка `Main` = `amount` (знак любой); режим `Delta` не хранится — он следует из вида;
- `StatedBalanceCorrection` — одна проводка `Main` = `amount` (рассчитана системой), `stated_balance_amount` обязателен; без типа операции; мягко не удаляется (`ck_transactions_correction_not_deleted`), физически удаляется только вместе со счётом или кошельком (каскадно с проводкой);
- `Transfer` — ровно две проводки: `TransferSource` (−`amount`, валюта источника) и `TransferTarget` (> 0, валюта получателя, `rate`, `is_manual_rate`) на разных счетах; без типа операции. С комиссией (#120) проводки те же: −`amount` (полное списание G = сумма перевода N + комиссия) и +зачисление; при одной валюте зачисление = N = `amount − fee_amount` (проверяет агрегат). Комиссия — колонки `fee_*` транзакции, не проводка.

**Корректирующие суммы.** Нулевая корректирующая сумма существует, но из `GET /operations` исключается; порядок списка — по дате по убыванию, внутри дня корректирующая сумма первой. При гонке двух вводов на одну дату нарушение `ux_postings_correction_account_date` (`23505`) превращается в 409, обычный путь сериализуется advisory lock кошелька. Корректирующие суммы не считаются историей кошелька и использованием справочников.

**Про `amount` без CHECK на знак у корректировок.** У `DeltaAdjustment` и `StatedBalanceCorrection` сумма знаковая по смыслу; у остальных видов `ck_transactions_amount_positive` требует `amount > 0`. Знак проводок задаёт агрегат по виду, а не тип операции из другой схемы.

**Миграция `20261204192349_UnifiedTransactions`** (expand + backfill, одна транзакция миграции; SQL — `OperationsUnifiedTransactionsBackfill`) создаёт `transactions` и `postings` и переносит данные с сохранением всех id (ADR-0014 §5): обычная операция и корректирующая сумма → транзакция и проводка `Main` с тем же id (вид — по `is_correction` и по поведению типа через `operation_behavior_kinds`); часть списания → проводка `Spill` с id части; перевод → транзакция с id перевода, ноги → проводки `TransferSource`/`TransferTarget` с id ног, `is_manual_rate = false` (признак раньше не хранился). Старые таблицы не меняются. `Down` удаляет новые таблицы и падает с понятной ошибкой, если новая версия уже записала транзакцию, которой нет в старых таблицах или которая новее их (откат корректен только до первой записи новой версией).

**Миграция `20261216165019_AddTransferFee`** (#120, аддитивная): добавляет в `operations.transactions` три колонки `fee_mode`, `fee_value`, `fee_amount` (все `NULL` у существующих строк) и CHECK-и `ck_transactions_fee_*`. Данные не переносятся и не меняются: существующие переводы — без комиссии. `Down` удаляет колонки и CHECK-и, но сначала падает с ошибкой «AddTransferFee cannot be reverted: transfers with a fee exist», если есть перевод с комиссией (откат потерял бы данные). Проверка до и после миграции на копии прода (ADR-0016) — `backend/scripts/issue120-transfer-fee-verify.sql` (только чтение; первый результат — нарушения C1–C5, должен быть пустым; второй — сводка: переводы, суммы, число переводов с комиссией).

**Окно деплоя и сверка** (чек-лист релиза 0.9.0): после остановки старого контейнера — `backend/scripts/issue46-catchup.sql` (идемпотентный догоняющий перенос правок старой версии, сделанных после миграции), затем `backend/scripts/issue46-verify.sql` (проверки V1–V10, первый результат — нарушения, ожидается 0 строк) и `backend/scripts/issue46-reconcile-account-balances.sql` (преемник `stage2-reconcile-account-balances.sql`, который читает старые таблицы и для данных после 0.9.0 не годится).

### Устаревшие таблицы до issue #46 (не маппятся)

Описание ниже — историческое: так данные хранились до версии 0.9.0. Таблицы остаются до contract-миграции, которая удалит их только после выпуска, повторной сверки `issue46-verify.sql` на проде и явного согласия владельца (вопрос 1, `docs/PROGRESS.md` П46.7). Новая версия в них не пишет.

```sql
CREATE TABLE operations.transfers (
    id                   uuid PRIMARY KEY,
    source_wallet_id     uuid        NOT NULL,  -- wallets.wallets.id, без FK; с этапа 2 — денормализация для фильтров
    target_wallet_id     uuid        NOT NULL,
    source_account_id    uuid        NOT NULL,  -- этап 2: wallets.accounts.id, без FK
    target_account_id    uuid        NOT NULL,
    source_operation_id  uuid        NOT NULL,  -- FK добавляется ниже после создания operations (взаимная ссылка)
    target_operation_id  uuid        NOT NULL,
    amount                numeric     NOT NULL,  -- списание, в валюте источника
    currency_id           uuid        NOT NULL,  -- валюта источника, reference_data.currencies.id, без FK
    target_amount         numeric     NOT NULL,  -- этап 2: зачисление, в валюте получателя; курс = target_amount / amount (не хранится)
    target_currency_id    uuid        NOT NULL,  -- этап 2: валюта получателя
    transfer_date          date        NOT NULL,
    deleted_at             timestamptz,  -- NULL = не удален; мягкое удаление (ADR-0002 §3), совпадает с deleted_at обеих «ног»
    created_at             timestamptz NOT NULL DEFAULT now(),

    CONSTRAINT ck_transfers_amount_positive CHECK (amount > 0),
    CONSTRAINT ck_transfers_target_amount_positive CHECK (target_amount > 0),
    -- этап 2: счета разные (перевод между счетами одного кошелька разрешён); заменил ck_transfers_distinct_wallets
    CONSTRAINT ck_transfers_distinct_accounts CHECK (source_account_id <> target_account_id)
);
CREATE INDEX ix_transfers_source_wallet  ON operations.transfers (source_wallet_id);
CREATE INDEX ix_transfers_target_wallet  ON operations.transfers (target_wallet_id);
CREATE INDEX ix_transfers_source_account ON operations.transfers (source_account_id);
CREATE INDEX ix_transfers_target_account ON operations.transfers (target_account_id);

CREATE TABLE operations.operations (
    id                     uuid PRIMARY KEY,
    wallet_id              uuid         NOT NULL,  -- wallets.wallets.id, без FK; с этапа 2 — денормализация (кошелёк счёта)
    account_id             uuid         NOT NULL,  -- этап 2: счёт C валюты операции, wallets.accounts.id, без FK
    operation_type_id      uuid,        -- reference_data.operation_types.id, без FK; NULL только у корректирующей суммы (is_correction)
    amount                 numeric      NOT NULL,
    applied_delta_amount   numeric      NOT NULL,  -- фактически применённая к балансу счёта C знаковая дельта — см. ниже
    currency_id            uuid         NOT NULL,  -- reference_data.currencies.id, без FK; совпадает с валютой счёта account_id (проверка в приложении)
    operation_date         date         NOT NULL,
    adjustment_mode        varchar(16),  -- 'Delta' | NULL; режима 'Absolute' больше нет (ADR-0003 §6, п.9)
    transfer_id            uuid,        -- FK добавлена ниже как DEFERRABLE (взаимная ссылка с transfers)
    deleted_at             timestamptz, -- NULL = не удалена; мягкое удаление (ADR-0002 §3): строка остается в БД и в списках
    is_correction          boolean      NOT NULL DEFAULT false,  -- корректирующая сумма заявленного баланса (ADR-0003 §6) — см. «Про корректирующие суммы»
    stated_balance_amount  numeric,     -- заявленный баланс X (факт от пользователя); NOT NULL только у корректирующей суммы
    created_at              timestamptz  NOT NULL DEFAULT now(),
    updated_at              timestamptz  NOT NULL DEFAULT now(),

    CONSTRAINT ck_operations_adjustment_mode CHECK (adjustment_mode IN ('Delta') OR adjustment_mode IS NULL),
    CONSTRAINT ck_operations_correction_stated_balance CHECK (is_correction = (stated_balance_amount IS NOT NULL)),
    CONSTRAINT ck_operations_correction_shape CHECK (
        NOT is_correction
        OR (operation_type_id IS NULL AND adjustment_mode IS NULL AND transfer_id IS NULL AND deleted_at IS NULL)),
    CONSTRAINT ck_operations_regular_type CHECK (is_correction OR operation_type_id IS NOT NULL)
);

-- Циклическая зависимость operations.transfer_id <-> transfers.source/target_operation_id
-- (Transfer и обе его Operation создаются в одной транзакции, ссылаясь друг на друга) —
-- решена через DEFERRABLE INITIALLY DEFERRED: ограничения проверяются только при COMMIT
-- транзакции, поэтому порядок вставки трёх строк внутри неё не имеет значения (не нужен
-- отдельный проход "вставить с NULL -> обновить").
ALTER TABLE operations.operations
    ADD CONSTRAINT fk_operations_transfer FOREIGN KEY (transfer_id) REFERENCES operations.transfers(id)
        DEFERRABLE INITIALLY DEFERRED;

ALTER TABLE operations.transfers
    ADD CONSTRAINT fk_transfers_source_operation FOREIGN KEY (source_operation_id) REFERENCES operations.operations(id)
        DEFERRABLE INITIALLY DEFERRED,
    ADD CONSTRAINT fk_transfers_target_operation FOREIGN KEY (target_operation_id) REFERENCES operations.operations(id)
        DEFERRABLE INITIALLY DEFERRED,
    ADD CONSTRAINT uq_transfers_source_operation UNIQUE (source_operation_id),
    ADD CONSTRAINT uq_transfers_target_operation UNIQUE (target_operation_id);

CREATE INDEX ix_operations_wallet_date ON operations.operations (wallet_id, operation_date);
CREATE INDEX ix_operations_account_date ON operations.operations (account_id, operation_date);
CREATE INDEX ix_operations_operation_type ON operations.operations (operation_type_id);
CREATE INDEX ix_operations_transfer ON operations.operations (transfer_id) WHERE transfer_id IS NOT NULL;

-- Не более одного заявленного баланса на пару (счёт, дата): повторный ввод заменяет значение в той же строке (ADR-0003 §6, п.8).
-- Этап 2: заменил ux_operations_wallet_correction_date (кошелёк, дата); у перенесённого счёта id = id кошелька, поэтому уникальность та же.
CREATE UNIQUE INDEX ux_operations_account_correction_date ON operations.operations (account_id, operation_date) WHERE is_correction;

-- Этап 2 (ADR-0012 §2, ADR-0013 §5): части списания расхода — дочерние строки операции.
-- Инвариант (проверка в приложении): −applied_delta_amount + Σ covered_amount = amount.
CREATE TABLE operations.operation_spill_parts (
    id              uuid PRIMARY KEY,
    operation_id    uuid    NOT NULL REFERENCES operations.operations (id) ON DELETE CASCADE,
    account_id      uuid    NOT NULL,  -- счёт, с которого добрано (не счёт C), wallets.accounts.id, без FK
    currency_id     uuid    NOT NULL,  -- валюта этого счёта
    amount          numeric NOT NULL,  -- списано, в валюте счёта, со знаком
    covered_amount  numeric NOT NULL,  -- покрыто, в валюте операции
    rate            numeric NOT NULL,  -- |amount| / covered_amount
    is_manual_rate  boolean NOT NULL,  -- курс поправлен пользователем (М7)
    position        integer NOT NULL,  -- порядок частей в ответе API

    CONSTRAINT ck_operation_spill_parts_amount_negative CHECK (amount < 0),
    CONSTRAINT ck_operation_spill_parts_covered_positive CHECK (covered_amount > 0),
    CONSTRAINT ck_operation_spill_parts_rate_positive CHECK (rate > 0)
);
CREATE UNIQUE INDEX ux_operation_spill_parts_operation_account ON operations.operation_spill_parts (operation_id, account_id);
CREATE INDEX ix_operation_spill_parts_account ON operations.operation_spill_parts (account_id);
```

**Части списания и баланс счёта (этап 2).** `applied_delta_amount` — эффект только на счёт C (`account_id`); то, что добрано с других счетов, — строки `operation_spill_parts`, их `amount` — эффект на свой счёт. Текущий баланс счёта (`wallets.accounts.current_balance_amount`) = начальный + Σ `applied_delta_amount` не удалённых операций счёта + Σ `amount` частей списания с него у не удалённых операций; суточные дельты для слепков (`IWalletOperationsLookup.GetDailyAccountDeltasUpToAsync`) считаются так же. Удаление и восстановление операции включают и исключают части вместе с ней. Части — история счёта, с которого списаны (`IAccountHistorySource`): такой счёт не удаляется, только архивируется.

**Про `applied_delta_amount`.** Добавлена при реализации среза Operations (не было в первой версии схемы) — хранит фактически применённую к `wallets.current_balance_amount` знаковую дельту, отдельно от пользовательского ввода (`amount` + `adjustment_mode`). Нужна, чтобы `UpdateOperation`/`DeleteOperation` могли корректно отменить именно тот эффект, который был применён ранее (а `RestoreOperation` — применить его заново). Для обычных операций, включая корректировку дельтой (`adjustment_mode = 'Delta'`), `applied_delta_amount` выводится из `amount` и поведения типа операции; хранится как зафиксированный эффект, чтобы не зависеть от последующих изменений справочника. У корректирующей суммы `amount = applied_delta_amount` — рассчитанная системой сумма со знаком. Режима `Absolute` больше нет: прежняя абсолютная корректировка считала дельту от баланса кошелька в момент ввода и замораживала её — теперь абсолютное значение задаётся заявленным балансом, а его сумма пересчитывается (см. ниже). Подробности — `Operations.Domain.Operation` и `Operations.Application.OperationEffectCalculator` (только `Delta`).

**Про корректирующие суммы.** Заявленный баланс ([ADR-0003](../architecture/adr/0003-balance-history.md), §6) и его корректирующая сумма хранятся одной строкой `operations.operations` с `is_correction = true` ([ADR-0003](../architecture/adr/0003-balance-history.md), §7, п.1; отдельной таблицы нет). `DEFAULT false` у `is_correction` задаёт миграция (значение для уже существующих строк); в модели EF значения по умолчанию нет — приложение всегда записывает признак явно. Колонка `stated_balance_amount` — заявленный баланс X на конец дня `operation_date` (введено пользователем, система не меняет); `amount` = `applied_delta_amount` — сумма со знаком, равная X минус баланс на конец дня `operation_date` без неё (рассчитано системой, пересчитывается при любом изменении операций кошелька с датой ≤ `operation_date`). У корректирующей строки нет типа операции, режима корректировки, перевода и признака удаления — это гарантируют CHECK-ограничения:
- `ck_operations_correction_stated_balance` — `is_correction` ⇔ `stated_balance_amount IS NOT NULL`;
- `ck_operations_correction_shape` — корректирующая строка без `operation_type_id`, `adjustment_mode`, `transfer_id` и `deleted_at` (мягкое удаление ей не подлежит, ADR-0002 §3);
- `ck_operations_regular_type` — у обычной строки `operation_type_id` обязателен (колонка стала nullable только ради корректирующей суммы);
- `ck_operations_adjustment_mode` — `adjustment_mode` ∈ {`Delta`} или NULL.

Уникальный частичный индекс `ux_operations_account_correction_date` (до этапа 2 — `ux_operations_wallet_correction_date`) обеспечивает не более одного заявленного баланса на пару (счёт, дата); при гонке двух одновременных вводов нарушение уникальности (`23505`) превращается в 409, обычный путь сериализуется advisory lock кошелька. Корректирующие строки не считаются историей кошелька и использованием справочников (`IWalletHistorySource` и `IReferenceItemUsageProbe` их исключают), входят в порт `IWalletOperationsLookup` как обычные дельты (поэтому слепки, баланс на дату и историческая общая сумма их учитывают), физически удаляются только вместе с кошельком, а `currency_id` следует за валютой кошелька. Нулевая корректирующая строка существует, но из `GET /operations` исключается (`is_correction AND amount = 0`); порядок списка — `(operation_date, is_correction, created_at)` по убыванию (сначала новые). Новых индексов, кроме `ux_…`, нет.

**Миграция `AddStatedBalanceCorrections`** (Operations; преобразование данных — `migrationBuilder.Sql`) превращает прежние абсолютные корректировки (`adjustment_mode = 'Absolute'`) в заявленные балансы ([ADR-0003](../architecture/adr/0003-balance-history.md), §6; решение пользователя 2026-09-30: существующие данные тестовые, «Итог» п.2). Порядок:
1. Добавляются колонки `is_correction`, `stated_balance_amount`; `operation_type_id` становится nullable.
2. Среди **не удалённых** строк `Absolute` в каждой паре (кошелёк, дата) берётся самая поздняя по `(created_at, id)`: она становится корректирующей — `stated_balance_amount := amount`, `amount := applied_delta_amount` (прежний эффект до сверки), `operation_type_id := NULL`, `adjustment_mode := NULL`, `is_correction := true`.
3. Остальные строки `Absolute` (более ранние дубли на ту же дату и мягко удалённые) становятся обычной корректировкой дельтой: `adjustment_mode := 'Delta'`, `amount := applied_delta_amount`. Их эффект на баланс сохраняется в точности; дубли на дату D поглощаются суммой на D.
4. Создаются CHECK-ограничения и индекс.
5. `Down`: при наличии строк с `is_correction` падает с исключением БД (`RAISE EXCEPTION`: откат невозможен без потери заявленных балансов) и ничего не теряет; иначе удаляет колонки и ограничения, возвращает `operation_type_id NOT NULL` и прежний CHECK режима. Строки, ставшие `Delta`, обратно в `Absolute` не превращаются.

Преобразование теряет только `operation_type_id` преобразованных строк, а также X у дублей и удалённых строк (значения остаются в записях аудита `Created`). После миграции фоновая сверка при старте приложения (`ReconcileWalletCorrections`) пересчитывает суммы от баланса на дату D (суммы `Absolute` считались от текущего баланса кошелька) и приводит `wallets.current_balance_amount` к `initial_balance_amount + Σ applied_delta_amount`. Перед слиянием в `master` проверить боевую базу на такие строки (изменение данных — «Критичный стоп», п.2 `CLAUDE.md`, только если они там есть; в пустых базах стопа нет).

**Про `deleted_at`.** Мягкое удаление операций и переводов ([ADR-0002](../architecture/adr/0002-record-lifecycle.md), §3): одна nullable-колонка одновременно служит признаком удаления (`IS NOT NULL`) и моментом удаления; `NULL` — запись не удалена. Физического удаления строк `operations`/`transfers` нет; «ноги» перевода получают то же значение `deleted_at`, что и сам перевод. Удаленные строки остаются видимыми в списках и учитываются при определении истории кошелька и использования элемента справочника, но исключаются из расчета баланса (слепки, баланс на дату, общая сумма) — фильтр `deleted_at IS NULL` применяется явно в запросах расчета, а не глобально. Значение `updated_at` при удалении и восстановлении не меняется. Новых индексов нет: выборки по-прежнему идут по `ix_operations_wallet_date`. Добавление nullable-колонки не затрагивает существующие строки (все — «не удалены»).

**Про `operations.amount` без CHECK на знак.** Сознательно не ограничен на уровне БД (в отличие от `transfers.amount > 0`): направление влияния на баланс (прибавить/вычесть) для Income/Expense/Transfer определяется через `operation_type_id → behavior_kind_id`, лежащий в другой схеме (`reference_data`) — проверка знака требовала бы либо кросс-схемной ссылки (запрещено ADR-0001), либо триггера с кросс-схемным запросом (хрупко). Для `Adjustment` со значением `Delta` сумма может быть отрицательной по смыслу (уменьшение баланса), поэтому единый CHECK на положительность был бы и технически проблематичным, и семантически неверным. Валидация знака/направления суммы выполняется в Domain-слое модуля `Operations` в момент создания/редактирования операции.

## Схема `balance_history`

```sql
CREATE SCHEMA balance_history;

CREATE TABLE balance_history.balance_snapshots (
    account_id      uuid        NOT NULL,  -- этап 2: wallets.accounts.id, без FK
    wallet_id       uuid        NOT NULL,  -- wallets.wallets.id, без FK; с этапа 2 — денормализация (кошелёк счёта)
    snapshot_date   date        NOT NULL,
    balance_amount  numeric     NOT NULL,
    currency_id     uuid        NOT NULL,  -- валюта счёта, reference_data.currencies.id, без FK
    created_at      timestamptz NOT NULL DEFAULT now(),
    updated_at      timestamptz NOT NULL DEFAULT now(),

    PRIMARY KEY (account_id, snapshot_date)  -- раздел 5: не более одной записи на счёт и дату (до этапа 2 — на кошелёк и дату)
);

CREATE INDEX ix_balance_snapshots_wallet_date_desc
    ON balance_history.balance_snapshots (wallet_id, snapshot_date DESC);
```

Составной первичный ключ `(account_id, snapshot_date)` напрямую отражает идентичность агрегата `BalanceSnapshot` из DDD-модели — отдельного суррогатного `id` не заводится, он не нужен: снепшот нигде не адресуется по отдельному Id, только по паре. С этапа 2 слепки хранятся по счёту (ADR-0012 М13, ADR-0013 §8); график кошелька в валюте отображения (`GET /wallets/{id}/display-balance-history`) считается при запросе из слепков счетов и исторических курсов и не хранится.

## Схема `exchange_rates`

```sql
CREATE SCHEMA exchange_rates;

CREATE TABLE exchange_rates.latest_exchange_rates (
    from_currency_id  uuid        NOT NULL,  -- reference_data.currencies.id, без FK
    to_currency_id    uuid        NOT NULL,
    rate               numeric     NOT NULL CHECK (rate > 0),
    fetched_at         timestamptz NOT NULL,  -- «дата и время последнего успешного обновления» (раздел 2)
    is_manual          boolean     NOT NULL DEFAULT false,  -- курс введён пользователем (#142, ADR-0031 §5)

    PRIMARY KEY (from_currency_id, to_currency_id),
    CONSTRAINT ck_latest_rates_distinct_currencies CHECK (from_currency_id <> to_currency_id)
);

CREATE TABLE exchange_rates.historical_exchange_rates (
    from_currency_id  uuid        NOT NULL,
    to_currency_id    uuid        NOT NULL,
    rate_date          date        NOT NULL,
    rate                numeric     NOT NULL CHECK (rate > 0),
    fetched_at           timestamptz NOT NULL,
    is_manual            boolean     NOT NULL DEFAULT false,  -- курс на дату введён пользователем (#142, ADR-0031 §5)

    PRIMARY KEY (from_currency_id, to_currency_id, rate_date),
    CONSTRAINT ck_historical_rates_distinct_currencies CHECK (from_currency_id <> to_currency_id)
);

-- Какой диапазон дат истории уже загружен для пары (ADR-0004, §9). Одна строка на пару.
CREATE TABLE exchange_rates.historical_rate_coverage (
    from_currency_id  uuid        NOT NULL,  -- reference_data.currencies.id, без FK
    to_currency_id    uuid        NOT NULL,
    covered_from      date        NOT NULL,  -- левая граница загруженного диапазона
    covered_to        date        NOT NULL,  -- правая граница; продлевается до сегодняшнего дня
    updated_at        timestamptz NOT NULL,

    PRIMARY KEY (from_currency_id, to_currency_id),
    CONSTRAINT ck_historical_coverage_distinct_currencies CHECK (from_currency_id <> to_currency_id),
    CONSTRAINT ck_historical_coverage_range CHECK (covered_from <= covered_to)
);
```

**Миграция #142 (`ManualExchangeRates`, ADR-0031 §5).** Добавляет `is_manual boolean NOT NULL DEFAULT false` в `latest_exchange_rates` и `historical_exchange_rates`; существующие строки — курсы источника (`false`). Ручной курс (`PUT /exchange-rates/manual`) пишется upsert'ом в те же таблицы с `is_manual = true`; обновление из источника той же пары (и даты) ставит `false`. `Down` удаляет колонки (значения курсов остаются).

Две отдельные таблицы курсов, а не одна с nullable-датой: разный жизненный цикл. `latest_exchange_rates` — upsert одной строки на пару при каждом обновлении. `historical_exchange_rates` — **загружаемая история**, а не накопление по требованию: ее заполняет фоновая дозагрузка (ADR-0004, §9) для активных валют к основной за период от самой ранней даты начала учета (по всем кошелькам, включая архивные, с запасом в несколько дней слева) до сегодняшнего дня; строки записываются upsert'ом по `(from_currency_id, to_currency_id, rate_date)` — повторная загрузка того же дня обновляет курс (таблица не append-only). Чтение курсов (`GET /reporting/total-amount`) идет только из этой таблицы: курс на дату или ближайший более ранний; к сервису при чтении обращений нет (§8). Строки для дат без публикации курса (выходные) не создаются.

`historical_rate_coverage` делает дозагрузку идемпотентной и возобновляемой: диапазон `[covered_from; covered_to]` непрерывен, поэтому прерванный проход продолжается с места остановки, а повторный запрашивает только недостающие края; заведомо пустой ранний период (у сервиса нет данных раньше некоторой даты) фиксируется сдвигом `covered_from` и больше не перезапрашивается. Покрытие и история пар не к текущей основной валюте или с неактивной валютой удаляются в конце прохода дозагрузки; при удалении валюты (`CurrencyDeleted`) — в той же транзакции, вместе с курсами пары.

При смене основной валюты (смена основного кошелька или валюты основного кошелька) история и покрытие пар к прежней основной валюте удаляются, пары к новой загружаются за весь период заново: пока дозагрузка не завершена, исторические курсы за часть дат отсутствуют, и кошельки без курса исключаются из исторической общей суммы.

## Схема `audit`

```sql
CREATE SCHEMA audit;

CREATE TABLE audit.audit_entries (
    id                    uuid        PRIMARY KEY,
    entity_type           varchar(64) NOT NULL,   -- 'Wallet' | 'Operation' | 'Transfer' | 'BalanceSnapshot' | 'ExchangeRateQuote' | 'WalletType' | 'OperationType' | 'Currency'
    entity_id             uuid        NOT NULL,
    action                 varchar(32) NOT NULL,   -- 'Created' | 'Updated' | 'Deleted' | 'Restored' | 'Archived' | 'Deactivated' | 'SnapshotCreated' | 'SnapshotUpdated' | 'SnapshotDeleted' | 'RatesUpdated' | 'RateUpdateFailed' | 'HistoryLoaded' | 'Closed' | 'Reserved' | 'Released' | 'SpendingRecorded' (Fund) | 'Cancelled' | 'PaymentRecorded' (Loan) | ...
    occurred_at             timestamptz NOT NULL DEFAULT now(),
    actor_kind               varchar(16) NOT NULL CHECK (actor_kind IN ('User', 'System')),
    actor_system_process     varchar(128),
    changes                   jsonb       NOT NULL DEFAULT '[]'::jsonb  -- [{ "field": "...", "oldValue": "...", "newValue": "..." }, ...]
);

CREATE INDEX ix_audit_entries_entity ON audit.audit_entries (entity_type, entity_id, occurred_at DESC);

-- Неизменяемость журнала (раздел 6: «история аудита не должна теряться») — защита на уровне БД в дополнение к слою приложения.
CREATE RULE audit_entries_no_update AS ON UPDATE TO audit.audit_entries DO INSTEAD NOTHING;
CREATE RULE audit_entries_no_delete AS ON DELETE TO audit.audit_entries DO INSTEAD NOTHING;
```

**Про `action` без справочной таблицы.** В отличие от `OperationBehaviorKind` (который пользователь явно видит и с которым связывает свои типы операций), `action` — чисто техническая классификация внутри модуля Audit, никогда не выбирается пользователем и не расширяется без изменения кода ни одного из модулей-издателей событий. Поэтому здесь достаточно `varchar` без CHECK на конкретный список значений (список расширяется при добавлении новых доменных событий без миграции БД) — в отличие от `wallet_types`/`operation_types`/`currencies`, это не пользовательский справочник.

**Про `changes jsonb`.** Список измененных полей (VO `AuditFieldChange` из `ddd-model.md`) хранится как JSONB-массив, а не в отдельной нормализованной таблице — так как список полей разный для каждого `entity_type` и запросы вида «найти все изменения конкретного поля» не входят в бизнес-сценарии (UC-25 — только просмотр истории конкретной записи целиком). Если такая потребность появится, это будет пересмотрено отдельно.

## Схема `planning`

Модуль Planning — плановые операции ([ADR-0010](../architecture/adr/0010-financial-planning.md), §6).

```sql
CREATE SCHEMA planning;

CREATE TABLE planning.planned_transactions (
    id                    uuid         PRIMARY KEY,
    operation_type_id     uuid         NOT NULL,  -- reference_data.operation_types.id, без FK; поведение Income/Expense
    direction             varchar(16)  NOT NULL,  -- 'Income' | 'Expense' — из поведения типа операции (оно неизменно)
    amount                numeric      NOT NULL CHECK (amount > 0),
    currency_id           uuid         NOT NULL,  -- reference_data.currencies.id, без FK
    wallet_id             uuid,                   -- wallets.wallets.id, без FK; кошелек по умолчанию, в валюте плана
    description           varchar(500),
    start_date            date         NOT NULL,  -- дата первого наступления
    recurrence_frequency  varchar(16),            -- 'Daily' | 'Weekly' | 'Monthly' | 'Yearly'; NULL — разовая
    recurrence_interval   integer,                -- N >= 1; задан вместе с частотой
    recurrence_until      date,                   -- окончание «до даты» (включительно)
    recurrence_count      integer,                -- окончание «после K повторов» (K >= 1, первое наступление входит)
    recurrence_day_of_month integer,              -- только Monthly: число месяца 1–31 (нет в месяце — последний день); NULL — число из start_date (ADR-0010 §6)
    status                varchar(16)  NOT NULL,  -- 'Active' | 'Finished'
    created_at            timestamptz  NOT NULL,
    updated_at            timestamptz  NOT NULL,
    finished_at           timestamptz,
    loan_id               uuid,                   -- R1b: debts.loans.id, без FK; явная связь с кредитом
    loan_link_state       varchar(16),            -- R1b: 'Pending' | 'Confirmed' | 'Rejected' | 'Independent'; задан вместе с loan_id
    fund_id               uuid                    -- R1b: funds.funds.id, без FK; платёж по цели (освобождает резерв фонда)
    -- ck_planned_transactions_loan_link_complete: (loan_id IS NULL) = (loan_link_state IS NULL).
    -- ck_planned_transactions_recurrence_*: частота и интервал задаются вместе; until и count
    -- взаимоисключающие и без частоты не задаются; interval и count >= 1;
    -- day_of_month задаётся только при частоте 'Monthly', от 1 до 31.
);
CREATE INDEX ix_planned_transactions_created        ON planning.planned_transactions (created_at, id);
CREATE INDEX ix_planned_transactions_wallet         ON planning.planned_transactions (wallet_id) WHERE wallet_id IS NOT NULL;
CREATE INDEX ix_planned_transactions_operation_type ON planning.planned_transactions (operation_type_id);
CREATE INDEX ix_planned_transactions_currency       ON planning.planned_transactions (currency_id);
CREATE INDEX ix_planned_transactions_loan           ON planning.planned_transactions (loan_id) WHERE loan_id IS NOT NULL;  -- R1b
CREATE INDEX ix_planned_transactions_fund           ON planning.planned_transactions (fund_id) WHERE fund_id IS NOT NULL;  -- R1b

-- Отклонения наступления (OccurrenceOverride): одна строка на исходную дату наступления.
CREATE TABLE planning.occurrence_overrides (
    planned_transaction_id  uuid    NOT NULL REFERENCES planning.planned_transactions (id) ON DELETE CASCADE,
    occurrence_date         date    NOT NULL,  -- исходная дата по расписанию
    is_skipped              boolean NOT NULL,
    moved_to_date           date,              -- перенос; NULL — не перенесено
    amount                  numeric CHECK (amount IS NULL OR amount > 0),  -- измененная сумма; NULL — сумма плана
    PRIMARY KEY (planned_transaction_id, occurrence_date)
);

-- Сумма плана с даты (PlannedAmountChange, ADR-0010 §6, В12): действует для наступлений с исходной датой
-- от effective_from до следующей записи.
CREATE TABLE planning.planned_amount_changes (
    planned_transaction_id  uuid    NOT NULL REFERENCES planning.planned_transactions (id) ON DELETE CASCADE,
    effective_from          date    NOT NULL,
    amount                  numeric NOT NULL CHECK (amount > 0),
    PRIMARY KEY (planned_transaction_id, effective_from)
);

-- Исполнения наступлений (OccurrenceExecution): связь с реальной операцией.
CREATE TABLE planning.occurrence_executions (
    id                      uuid        PRIMARY KEY,
    planned_transaction_id  uuid        NOT NULL REFERENCES planning.planned_transactions (id) ON DELETE CASCADE,
    occurrence_date         date        NOT NULL,
    operation_id            uuid        NOT NULL,  -- operations.transactions.id, без FK
    amount                  numeric     NULL,      -- issue #46: устарела, не маппится, новыми исполнениями не пишется (NULL); CHECK снят
    executed_at             timestamptz NOT NULL
);
CREATE INDEX ix_occurrence_executions_occurrence ON planning.occurrence_executions (planned_transaction_id, occurrence_date);
CREATE UNIQUE INDEX ux_occurrence_executions_operation ON planning.occurrence_executions (operation_id);
```

**Связи R1b (ADR-0022).** Миграция `20261212214000_PlannedTransactionLinks` — только добавление nullable-колонок, фильтрованных индексов и CHECK; существующие планы остаются без связей (независимые потоки). `loan_id`/`fund_id` — ссылки на другие схемы без FK: удаление кредита или фонда снимает связь подпиской Planning (аудит `LoanLinkChanged`/`FundLinkChanged`).

**Наступления не хранятся.** Они вычисляются из `start_date` и `recurrence_*` при каждом запросе; хранятся только отклонения и исполнения. Строка `occurrence_overrides` без отклонений (не пропущено, не перенесено, сумма плана) удаляется. Сумма наступления: `occurrence_overrides.amount`, иначе `amount` последней строки `planned_amount_changes` с `effective_from` не позже исходной даты, иначе `planned_transactions.amount`. При изменении расписания отклонения дат, которых в нем больше нет, удаляются; исполненные наступления обязаны остаться в расписании.

**Исполненная сумма не хранится** (issue #46, ADR-0014; миграция `20261204180000_ExecutionAmountFromFacts`). Исполненная сумма — всегда текущая сумма транзакции через `IOperationFactsLookup`; засчитывается, только если транзакция не удалена, её вид совпадает с направлением плана (`Expense`/`Income`) и валюта — валюте плана. Иначе исполнение даёт 0 и показывается как `isOperationDeleted = true`. Удаление, восстановление и редактирование операции исполнения отражаются без подписки на события и без изменения строк `planning`. Колонка `amount` стала NULL-допустимой (CHECK `ck_occurrence_executions_amount_positive` снят) и остаётся только для данных до 0.9.0; удаление — contract-миграцией (вопрос 1). `Down` восстанавливает сумму из `operations.transactions` (затем из `operations.operations`) и падает, если взять её неоткуда. PK (`id`) не менялся: `operation_id` и так уникален.

**Конкурентный доступ.** Команды над планом блокируют его строку (`SELECT … FOR UPDATE`) до конца транзакции — два одновременных исполнения одного наступления не превысят ожидаемую сумму.

**Планы расходов** (issue #67, [ADR-0019](../architecture/adr/0019-spending-plans.md); миграция `20261207121016_AddSpendingPlans`, только добавление таблицы):

```sql
CREATE TABLE planning.spending_plans (
    id                  uuid          PRIMARY KEY,
    name                varchar(200)  NOT NULL,
    currency_id         uuid          NOT NULL,             -- reference_data.currencies.id, без FK
    amount              numeric       NOT NULL,             -- B
    start_date          date          NOT NULL,
    end_date            date          NOT NULL,
    finished_on         date          NULL,                 -- досрочное завершение
    wallet_ids          uuid[]        NOT NULL,             -- пусто — все кошельки; id удалённого кошелька остаётся
    operation_type_ids  uuid[]        NOT NULL,             -- пусто — все расходы; тип — вместе с потомками
    created_at          timestamptz   NOT NULL,
    updated_at          timestamptz   NOT NULL,
    deleted_at          timestamptz   NULL,                 -- мягкое удаление (ADR-0002)
    CONSTRAINT ck_spending_plans_amount_positive CHECK (amount > 0),
    CONSTRAINT ck_spending_plans_period CHECK (start_date <= end_date AND end_date - start_date < 366),
    CONSTRAINT ck_spending_plans_finished_on CHECK (finished_on IS NULL OR (finished_on >= start_date AND finished_on <= end_date))
);
CREATE INDEX ix_spending_plans_currency        ON planning.spending_plans (currency_id);
CREATE INDEX ix_spending_plans_operation_types ON planning.spending_plans USING gin (operation_type_ids);
```

Дневные итоги не хранятся — считаются Reporting при чтении. Области — массивы `uuid[]` в порядке выбора без повторов: читаются вместе с планом; слияние типов переводит ссылки одним `UPDATE` (`array_replace` с удалением дублей) в транзакции слияния. Команды над планом блокируют его строку (`SELECT … FOR UPDATE`).

**Сохранённые финансовые планы** (R4, [ADR-0024](../architecture/adr/0024-r4-saved-financial-plan.md); миграция `20261213005301_FinancialPlans` — две новые таблицы; #114 — миграция `20261216041953_OpenFinancialPlans`, ADR-0024 §6, только добавление и смена значений):

```sql
CREATE TABLE planning.financial_plans (
    id               uuid          PRIMARY KEY,
    name             varchar(200)  NOT NULL,
    period_from      date          NOT NULL,             -- первое число первого месяца
    period_to        date          NOT NULL,             -- последний день последнего месяца
    currency_id      uuid          NOT NULL,             -- reference_data.currencies.id, без FK
    scope            varchar(32)   NOT NULL,             -- SpendableIncluded | IncludedInTotal
    status           varchar(16)   NOT NULL,             -- Open | Archived (#114; до миграции Draft | Active | Archived)
    legacy_status    varchar(16)   NULL,                 -- #114: статус до миграции (dry-run и Down); NULL у планов, созданных после неё
    version          integer       NOT NULL,             -- токен оптимистичной конкурентности (EF concurrency token)
    latest_revision  integer       NOT NULL,             -- #114: номер последней записи истории (общий счётчик)
    activated_at     timestamptz   NULL,                 -- исторические данные до #114, в API не отдаётся
    archived_at      timestamptz   NULL,
    created_at       timestamptz   NOT NULL,
    updated_at       timestamptz   NOT NULL,
    deleted_at       timestamptz   NULL,                 -- мягкое удаление
    template         jsonb         NOT NULL,             -- версии записей шаблона: [{effectiveFrom, kind, sourceId, name?, amount?, operationTypeIds?}]; amount — у Everyday, DebtRepayment/GoalSaving и BudgetCategory (#143: лимит категории, нет ключа — сумма не задана)
    overrides        jsonb         NOT NULL,             -- переопределения: [{month, kind, sourceId, …, excluded}]; BudgetCategory (#143): amount месяца, currencyId — только у суммы, перенесённой без курса
    CONSTRAINT ck_financial_plans_period  CHECK (period_from <= period_to AND extract(day from period_from) = 1 AND period_to - period_from < 366),
    CONSTRAINT ck_financial_plans_scope   CHECK (scope IN ('SpendableIncluded', 'IncludedInTotal')),
    CONSTRAINT ck_financial_plans_status  CHECK (status IN ('Open', 'Archived')),
    CONSTRAINT ck_financial_plans_version CHECK (version >= 1 AND latest_revision >= 0)
);
-- #114: неуникальный индекс поиска занятых периодов (ux_financial_plans_single_active удалён).
CREATE INDEX ix_financial_plans_open_period ON planning.financial_plans (scope, period_from, period_to)
    WHERE status = 'Open' AND deleted_at IS NULL;
-- #114: страховка «один открытый план на календарный месяц и область» (ADR-0024 §2). Проверяется только строка,
-- которая становится занимающей (Open, не удалена) или меняет период/scope; под тем же advisory-ключом, что и команды
-- (0x4C57_4650_5045_5244, «LWFPPERD»). Нарушение — SQLSTATE 23P01, CONSTRAINT ex_financial_plans_open_period.
-- Пересечения данных до #114 миграцию и правку статей не ломают.
CREATE FUNCTION planning.financial_plans_open_period_guard() RETURNS trigger …;
CREATE TRIGGER trg_financial_plans_open_period BEFORE INSERT OR UPDATE ON planning.financial_plans
    FOR EACH ROW EXECUTE FUNCTION planning.financial_plans_open_period_guard();

CREATE TABLE planning.financial_plan_revisions (     -- #114: история изменений плана
    id                 uuid         PRIMARY KEY,
    financial_plan_id  uuid         NOT NULL REFERENCES planning.financial_plans (id) ON DELETE RESTRICT,
    number             integer      NOT NULL CHECK (number >= 1),
    kind               varchar(16)  NOT NULL,           -- Approved (утверждено до #114) | Change (автоматическая запись)
    action             varchar(32)  NULL,               -- Change: Created | ParametersChanged | TemplateChanged | MonthChanged | Archived
    plan_version       integer      NULL,               -- Change: версия плана после изменения
    recorded_at        timestamptz  NOT NULL,           -- у существующих (Approved) ← approved_at
    as_of              date         NOT NULL,
    approved_at        timestamptz  NULL,               -- Approved
    parameters         jsonb        NOT NULL,           -- определение плана (Approved — на момент утверждения; Change — после изменения)
    expansion          jsonb        NULL,               -- Approved: развёртка по месяцам с датой/курсом/coverage
    changes            jsonb        NULL,               -- Change: что изменилось в самом плане
    CONSTRAINT ck_financial_plan_revisions_kind CHECK (
        (kind = 'Approved' AND approved_at IS NOT NULL AND expansion IS NOT NULL)
        OR (kind = 'Change' AND action IS NOT NULL))
);
CREATE UNIQUE INDEX ux_financial_plan_revisions_number ON planning.financial_plan_revisions (financial_plan_id, number);

CREATE TABLE planning.financial_plan_intents (       -- #114 для #115 (S3): зафиксированное плановое намерение, ADR-0024 §5
    financial_plan_id  uuid          NOT NULL REFERENCES planning.financial_plans (id) ON DELETE RESTRICT,
    month              date          NOT NULL,          -- первый день месяца плана
    kind               varchar(32)   NOT NULL,          -- PlannedTransaction | Loan | Fund | BudgetCategory
    source_id          uuid          NOT NULL,
    occurrence_key     varchar(100)  NOT NULL,          -- дата наступления yyyy-MM-dd; кредит — дата пункта; фонд — scheduleId:revision:yyyy-MM-dd;
                                                        -- категория — yyyy-MM; '*' — маркер «источник месяца зафиксирован»
    occurrence_date    date          NULL,
    amount             numeric       NULL,              -- номинал в валюте источника (только Known)
    currency_id        uuid          NULL,
    state              varchar(16)   NOT NULL,          -- Known | Removed | NotApplicable | Captured (маркер) | Unknown
    captured_at        timestamptz   NOT NULL,
    captured_as_of     date          NOT NULL,          -- бизнес-дата фиксации
    CONSTRAINT pk_financial_plan_intents PRIMARY KEY (financial_plan_id, month, kind, source_id, occurrence_key),
    CONSTRAINT ck_financial_plan_intents_amount CHECK ((state = 'Known' AND amount IS NOT NULL AND currency_id IS NOT NULL) OR (state <> 'Known' AND amount IS NULL)),
    CONSTRAINT ck_financial_plan_intents_state CHECK (state IN ('Known', 'Removed', 'NotApplicable', 'Captured', 'Unknown'))
);

CREATE TABLE planning.financial_plan_pending_explicit_funds (  -- замечание Codex к PR #119: явные изменения фонда до фиксации, ADR-0024 §5
    id                 uuid          PRIMARY KEY,
    fund_id            uuid          NOT NULL,          -- id фонда, без FK (другой модуль)
    financial_plan_id  uuid          NULL,              -- NULL — все планы со ссылкой на фонд; иначе только этот план (его фиксация не удалась)
    requested_at       timestamptz   NOT NULL
);
```

**Фиксация намерения (`financial_plan_intents`, #115).** Единственный писатель — фоновый сервис Planning `FinancialPlanIntentCaptureService` (при старте, ежедневно в 12:00 UTC по всем неудалённым планам с открытым месяцем, включая архивные, и по сигналам источников после фиксации их транзакций); в транзакциях команд строки не пишутся, сбой фиксации команду не откатывает. Пишутся только открытые месяцы (последний день ≥ бизнес-даты); строки закрытого месяца не переписываются и не удаляются. Маркер `*` (`Captured`) означает «месяц источника зафиксирован»: без строк наступлений — план 0; `NotApplicable` хранится маркером (Surplus, Manual без плана). Фонд без явного сигнала изменения планирования (`FundUpdated.PlanningChanged`, план резервирования, отмена/восстановление остатка) только дополняется недостающими ключами; ссылка, убранная из открытого месяца, удаляет его строки (повторное включение — первая фиксация). `Unknown` — номинал взноса не вычислен (нет курса или дата прошла до первой фиксации без записи исполнения): читается как неизвестная часть, не 0. Явный сигнал фонда дополнительно пишется строкой `financial_plan_pending_explicit_funds` в транзакции команды фонда; проходы применяют такие строки как явные и удаляют их, при сбое фиксации плана строка остаётся для этого плана — сбой или перезапуск не теряют явное изменение (миграция `FinancialPlanPendingExplicitFunds`, только добавление). Backfill закрытых месяцев не выполняется. Миграция `FinancialPlanIntents` — только добавление (`CREATE TABLE IF NOT EXISTS`); `Down` удаляет таблицу лишь пустой, зафиксированные данные сохраняются.

Ссылки записей (плановые операции, кредиты, фонды, категории, типы операций) — id без FK, в `jsonb`: удалённый источник остаётся в плане и показывается недоступным. Записи истории только вставляются (каждая успешная команда — в своей транзакции; no-op и отказ не пишут). Команды берут строку плана `FOR UPDATE`; создание и смена периода/scope — сначала `pg_advisory_xact_lock` периодов, затем проверка конфликтов (`409 financial-plan-period-overlap`); устаревшая версия — `409`.

**Миграция #143 (`PlanCategoryLimitAmounts`, ADR-0030).** Только данные, схема не меняется. `Up`: для каждой строки `financial_plan_intents` с `kind = 'BudgetCategory'`, `state = 'Known'` (не маркер `'*'`), у которой статья действует в этом месяце плана и не исключена, в `financial_plans.overrides` пишется запись месяца `{kind, sourceId, amount, month}`: сумма в валюте плана как есть, в другой валюте — по `exchange_rates.latest_exchange_rates`, округление до 2 знаков; курса нет — сумма в валюте бюджета и `currencyId`. Месяцы без известной суммы и шаблон не трогаются (нет суммы — не 0); запись месяца, уже имеющая сумму, не перезаписывается (повторный запуск безопасен); `version`, история и аудит не меняются. С #143 строки `BudgetCategory` в `financial_plan_intents` больше не пишутся и не читаются (остаются как история). `Down` — пустой: суммы остаются в плане, данные не удаляются.

**Миграция #114 (`OpenFinancialPlans`).** `Up`: `legacy_status ← status`, `Draft`/`Active` → `Open` (`Archived` и мягко удалённые — как есть), новый CHECK, удаление `ux_financial_plans_single_active`, индекс, функция и триггер; колонки истории в ревизиях (существующие → `kind = 'Approved'`, `recorded_at = approved_at`), `approved_at`/`expansion` — nullable, CHECK по `kind`. Операторы данных идемпотентны (`WHERE legacy_status IS NULL`, `WHERE status IN ('Draft','Active')`, `WHERE kind IS NULL`). `Down` ничего не удаляет: записи `Change` переносятся в `planning.financial_plan_history_backup` (создаётся, только если они есть; при повторном `Up` не возвращаются), `latest_revision` ← номер последней оставшейся утверждённой ревизии (0 — нет), `status ← coalesce(legacy_status, 'Draft')` для открытых, прежние CHECK и индекс. Повторный `Up` при наличии backup-таблицы поднимает `latest_revision` до максимального номера в ней (номера истории не повторяются). Таблица фиксации намерения (`financial_plan_intents`, ADR-0024 §5) — отдельной миграцией этапа S3 (`FinancialPlanIntents`, выше). Dry-run до выкладки — `backend/scripts/issue114-financial-plans-dry-run.sql` (только чтение, до и после миграции; бизнес-дата обязательна: `-v as_of=YYYY-MM-DD`).

**Удаление.** План без исполнений удаляется физически вместе с `occurrence_overrides` и `planned_amount_changes` (каскад); план с исполнениями только переводится в `Finished` (ADR-0010, §8). Удаление кошелька обнуляет `wallet_id` у его планов. Тип операции и валюта плана (любого статуса) считаются использованными (ADR-0002, §4).

## Схема `budgeting`

Модуль Budgeting ([ADR-0010](../architecture/adr/0010-financial-planning.md), §5): справочник категорий расходов и месячные бюджеты. Ссылки на типы операций и валюты — без внешних ключей (другие схемы).

```sql
CREATE SCHEMA budgeting;

-- Пользовательский справочник категорий расходов (В1). Жизненный цикл — ADR-0002 §4.
CREATE TABLE budgeting.expense_categories (
    id          uuid         PRIMARY KEY,
    name        varchar(200) NOT NULL,
    is_active   boolean      NOT NULL,
    is_necessary boolean     NOT NULL DEFAULT false,   -- R1b: обязательная категория (лимит — в обязательной траектории)
    created_at  timestamptz  NOT NULL,
    updated_at  timestamptz  NOT NULL
);
CREATE UNIQUE INDEX ux_expense_categories_active_name
    ON budgeting.expense_categories (lower(name)) WHERE is_active;

-- Выбранные узлы дерева типов (поведение Expense) в категории; узел охватывает свою ветку (#141, ADR-0010 §5).
-- Узел явно назначен не более чем одной категории. Избыточные потомки той же категории удалены миграцией NormalizeBranchMembership.
CREATE TABLE budgeting.expense_category_operation_types (
    expense_category_id  uuid NOT NULL REFERENCES budgeting.expense_categories (id) ON DELETE CASCADE,
    operation_type_id    uuid NOT NULL,   -- reference_data.operation_types.id, без FK
    PRIMARY KEY (expense_category_id, operation_type_id)
);
CREATE UNIQUE INDEX ux_expense_category_operation_types_operation_type
    ON budgeting.expense_category_operation_types (operation_type_id);

-- Бюджет на месяц в валюте; один на пару (месяц, валюта).
CREATE TABLE budgeting.budgets (
    id           uuid        PRIMARY KEY,
    month        date        NOT NULL CHECK (EXTRACT(DAY FROM month) = 1),   -- первое число месяца
    currency_id  uuid        NOT NULL,   -- reference_data.currencies.id, без FK
    created_at   timestamptz NOT NULL,
    updated_at   timestamptz NOT NULL
);
CREATE UNIQUE INDEX ux_budgets_month_currency ON budgeting.budgets (month, currency_id);
CREATE INDEX ix_budgets_currency ON budgeting.budgets (currency_id);

-- Лимит категории внутри бюджета (CategoryLimit).
CREATE TABLE budgeting.budget_category_limits (
    budget_id            uuid    NOT NULL REFERENCES budgeting.budgets (id) ON DELETE CASCADE,
    expense_category_id  uuid    NOT NULL REFERENCES budgeting.expense_categories (id) ON DELETE RESTRICT,
    limit_amount         numeric NOT NULL CHECK (limit_amount >= 0),   -- в валюте бюджета
    PRIMARY KEY (budget_id, expense_category_id)
);
CREATE INDEX ix_budget_category_limits_category ON budgeting.budget_category_limits (expense_category_id);

-- R1b (ADR-0020 §2, ADR-0022): явный выбор бюджетов месяца; один глобальный набор на месяц.
CREATE TABLE budgeting.budget_month_selections (
    id          uuid        PRIMARY KEY,   -- детерминирован от месяца (одна запись аудита на месяц)
    month       date        NOT NULL,
    budget_ids  uuid[]      NOT NULL,      -- budgeting.budgets.id без FK: удалённый бюджет остаётся в наборе (предупреждение)
    created_at  timestamptz NOT NULL,
    updated_at  timestamptz NOT NULL,
    CONSTRAINT ck_budget_month_selections_first_day CHECK (date_part('day', month) = 1)
);
CREATE UNIQUE INDEX ux_budget_month_selections_month ON budgeting.budget_month_selections (month);
```

- Миграция `20261212214409_BudgetSelectionsAndNecessary` (R1b) — только добавление: колонка `is_necessary` (существующие категории — `false`) и таблица `budget_month_selections` (пустая; нет строки — автоматический режим «все бюджеты месяца»). Пустой набор не хранится: строка удаляется.

- Исполнение бюджета не хранится: считается при запросе из операций (`IOperationFactsLookup`) и исторических курсов (`IExchangeRateLookup`).
- Тип операции, входящий в категорию (активную или нет), и валюта бюджета считаются «используемыми» для правил удаления ReferenceData (`BudgetingReferenceItemUsageProbe`).
- Категория, на которую ссылается лимит, не удаляется (`ON DELETE RESTRICT`, в приложении — 409 с предложением деактивации). Бюджет удаляется физически вместе с лимитами.

## Схема `funds`

Фонды и резервирование денег ([ADR-0010](../architecture/adr/0010-financial-planning.md), §4). Резерв не меняет балансы кошельков — это только пометка «эти деньги заняты». С В13 (2026-12-02) фонд — это и накопление, и долг: расходы фонда (`fund_spendings`) — бывшие погашения долгов (миграция Funds `MergeDebtsIntoFunds`).

```sql
CREATE SCHEMA funds;

CREATE TABLE funds.funds (
    id              uuid PRIMARY KEY,
    name            varchar(200) NOT NULL,
    target_amount   numeric      NOT NULL,
    currency_id     uuid         NOT NULL,          -- reference_data.currencies.id (без FK между схемами)
    linked_debt_id  uuid,                            -- УСТАРЕЛО (В13): связь с долгом до переноса долгов в фонды; кодом не читается и не пишется, оставлена до решения владельца
    linked_loan_id  uuid,                            -- Debts: кредит (без FK)
    creditor_name   varchar(200),                    -- кому должны, свободный текст (В13)
    start_date      date,                            -- дата начала долга/накопления (В13)
    status          varchar(16)  NOT NULL,           -- 'Active' | 'Closed'
    created_at      timestamptz  NOT NULL,
    updated_at      timestamptz  NOT NULL,           -- токен оптимистичной блокировки агрегата
    closed_at       timestamptz,
    -- R3 (ADR-0023, миграция 20261212234258_FundStrategiesAndContributions): срок, приоритет, стратегия и расписание взносов.
    target_date               date,                         -- дата обеспечения цели (не дата платежа)
    priority                  integer     NOT NULL DEFAULT 0, -- 0..100, больше — раньше
    strategy                  varchar(16) NOT NULL DEFAULT 'Manual',  -- 'Manual' | 'Fixed' | 'Deadline' | 'Surplus'
    contribution_wallet_id    uuid,                         -- счёт взносов: кошелёк (без FK) ...
    contribution_currency_id  uuid,                         -- ... и валюта счёта; id счёта не хранится
    contribution_day          integer,                      -- 1..31, в коротком месяце — последний день
    contribution_amount       numeric,                      -- только Fixed, в валюте счёта
    contribution_start_date   date,                         -- начало, как задано пользователем
    schedule_revision         integer     NOT NULL DEFAULT 1,
    schedule_effective_from   date,                         -- первая дата текущей ревизии автоматического расписания
    -- #125/#126 (ADR-0027 §1, §4; миграция 20261216215106_FundKindAndReserveJournal): тип фонда и начало журнала резервов.
    kind                      varchar(16) NOT NULL DEFAULT 'Unclassified',  -- 'Unclassified' | 'Goal' | 'Debt'
    reserve_journal_from      date,                         -- журнал резервов полон с этой даты; NULL — с начала фонда (новые фонды)
    CONSTRAINT ck_funds_target_positive CHECK (target_amount > 0),
    CONSTRAINT ck_funds_status          CHECK (status IN ('Active', 'Closed')),
    CONSTRAINT ck_funds_closed_at       CHECK ((status = 'Closed') = (closed_at IS NOT NULL)),
    CONSTRAINT ck_funds_strategy        CHECK (strategy IN ('Manual', 'Fixed', 'Deadline', 'Surplus')),
    CONSTRAINT ck_funds_priority        CHECK (priority BETWEEN 0 AND 100),
    -- ck_funds_deadline_target_date удалён миграцией DropFundDeadlineTargetDateCheck (v0.20.0): strategy — только история, срок необязателен
    CONSTRAINT ck_funds_contribution_schedule CHECK (
        (strategy = 'Manual' AND contribution_wallet_id IS NULL AND contribution_currency_id IS NULL AND contribution_day IS NULL
            AND schedule_effective_from IS NULL)
        OR (strategy <> 'Manual' AND contribution_wallet_id IS NOT NULL AND contribution_currency_id IS NOT NULL
            AND contribution_day BETWEEN 1 AND 31 AND schedule_effective_from IS NOT NULL)),
    CONSTRAINT ck_funds_contribution_amount CHECK (
        (strategy = 'Fixed' AND contribution_amount > 0) OR (strategy <> 'Fixed' AND contribution_amount IS NULL)),
    CONSTRAINT ck_funds_kind CHECK (kind IN ('Unclassified', 'Goal', 'Debt')),                -- #125
    CONSTRAINT ck_funds_kind_debt_no_loan CHECK (kind <> 'Debt' OR linked_loan_id IS NULL)   -- #125: долг не связан с кредитом
);
CREATE INDEX ix_funds_created_at  ON funds.funds (created_at);
CREATE INDEX ix_funds_currency    ON funds.funds (currency_id);
CREATE INDEX ix_funds_linked_loan ON funds.funds (linked_loan_id) WHERE linked_loan_id IS NOT NULL;

-- #157 (ADR-0032 §2; миграция 20270102043715_ReservePositions): строка — позиция резерва фонда.
CREATE TABLE funds.fund_allocations (
    id          uuid        NOT NULL,                -- #157: стабильный ID позиции (прежний суррогатный id сохранён, пустые заполнены)
    fund_id     uuid        NOT NULL REFERENCES funds.funds (id) ON DELETE CASCADE,
    wallet_id   uuid        NOT NULL,                -- wallets.wallets.id (без FK между схемами)
    account_id  uuid        NULL,                    -- счёт адресной позиции (wallets.accounts.id, без FK); NULL — весь кошелёк (#157)
    currency_id uuid        NOT NULL,                -- валюта позиции = валюта amount (до #157 — валюта счёта; миграция её сохранила)
    amount      numeric     NOT NULL,                -- номинал в валюте позиции
    initial_amount numeric  NOT NULL DEFAULT 0,      -- #97: резерв на дату перехода R3 (начальный факт сверки), не меняется
    created_at  timestamptz NOT NULL,
    updated_at  timestamptz NOT NULL,
    CONSTRAINT pk_fund_allocations PRIMARY KEY (id),  -- #157: заменил ключ (fund_id, account_id) issue #46
    CONSTRAINT ck_fund_allocations_amount_non_negative CHECK (amount >= 0),
    CONSTRAINT ck_fund_allocations_initial_amount_non_negative CHECK (initial_amount >= 0)  -- #97
);
-- #157: одна позиция на фонд, область и валюту — и при NULL в account_id.
CREATE UNIQUE INDEX ux_fund_allocations_account_position ON funds.fund_allocations (fund_id, account_id, currency_id) WHERE account_id IS NOT NULL;
CREATE UNIQUE INDEX ux_fund_allocations_wallet_position  ON funds.fund_allocations (fund_id, wallet_id, currency_id)  WHERE account_id IS NULL;
CREATE INDEX ix_fund_allocations_account ON funds.fund_allocations (account_id);
CREATE INDEX ix_fund_allocations_wallet ON funds.fund_allocations (wallet_id);

-- В13: расход фонда (бывшее погашение долга) — связь с обычной операцией расхода.
CREATE TABLE funds.fund_spendings (
    operation_id             uuid        NOT NULL,   -- operations.transactions.id (без FK между схемами); PK с issue #46
    fund_id                  uuid        NOT NULL REFERENCES funds.funds (id) ON DELETE CASCADE,
    manual_rate              numeric,                -- этап 2 (М8): единиц валюты фонда за 1 единицу валюты операции; NULL — по текущему курсу
    manual_rate_currency_id  uuid,                   -- issue #46: валюта операции, к которой относится manual_rate; NULL, если ручного курса нет
    created_at               timestamptz NOT NULL,
    -- issue #46: копии операции устарели — NULL-допустимые, не маппятся, новыми записями не пишутся (contract-миграция — вопрос 1)
    id                       uuid        NULL,       -- при переносе долгов — id погашения debts.debt_repayments
    wallet_id                uuid        NULL,
    account_id               uuid        NULL,
    amount                   numeric     NULL,       -- CHECK ck_fund_spendings_amount_positive снят
    currency_id              uuid        NULL,
    spending_date            date        NULL,
    fund_kind                varchar(16) NOT NULL DEFAULT 'Unclassified',  -- #125/#126 (критик C2): тип фонда на момент записи расхода
    CONSTRAINT pk_fund_spendings PRIMARY KEY (operation_id),  -- заменил PK по id и ux_fund_spendings_operation
    CONSTRAINT ck_fund_spendings_manual_rate_positive CHECK (manual_rate IS NULL OR manual_rate > 0),
    CONSTRAINT ck_fund_spendings_fund_kind CHECK (fund_kind IN ('Unclassified', 'Goal', 'Debt'))
);
CREATE INDEX ix_fund_spendings_fund ON funds.fund_spendings (fund_id);

-- #126 (ADR-0027 §4; миграция 20261216215106_FundKindAndReserveJournal): датированный журнал изменений резерва — только добавление.
CREATE TABLE funds.fund_reserve_entries (
    id            uuid        PRIMARY KEY,
    fund_id       uuid        NOT NULL,              -- funds.funds.id (без FK: журнал — история, строки не удаляются вместе с аллокациями)
    allocation_id uuid        NOT NULL,              -- #157: позиция строки (fund_allocations.id, без FK — журнал история)
    wallet_id     uuid        NOT NULL,              -- кошелёк позиции (без FK)
    account_id    uuid        NULL,                  -- счёт позиции (без FK); NULL — общая позиция кошелька (#157)
    currency_id   uuid        NOT NULL,              -- валюта позиции = валюта amount
    amount        numeric     NOT NULL,              -- со знаком: > 0 — резерв, < 0 — снятие; в валюте позиции
    business_date date        NOT NULL,              -- бизнес-дата сохранения изменения (пояс пользователя), не дата наступления
    reason        varchar(48) NOT NULL,              -- 'Reserve:<FundReserveReason>' | 'Release:<FundReleaseReason>'
    operation_id  uuid,                              -- операция, снявшая/вернувшая резерв (расход фонда, платёж кредита), иначе NULL
    recorded_at   timestamptz NOT NULL,
    fund_kind     varchar(16) NOT NULL DEFAULT 'Unclassified',  -- критик C2: тип фонда на момент строки, не текущий
    CONSTRAINT ck_fund_reserve_entries_amount    CHECK (amount <> 0),
    CONSTRAINT ck_fund_reserve_entries_fund_kind CHECK (fund_kind IN ('Unclassified', 'Goal', 'Debt'))
);
CREATE INDEX ix_fund_reserve_entries_fund ON funds.fund_reserve_entries (fund_id);
CREATE INDEX ix_fund_reserve_entries_date ON funds.fund_reserve_entries (business_date);
CREATE INDEX ix_fund_reserve_entries_allocation ON funds.fund_reserve_entries (allocation_id);

-- В9: сколько резерва фонда сейчас «снято» одной операцией — расходом фонда или платежом связанного кредита.
CREATE TABLE funds.fund_linked_releases (
    id            uuid        NULL,                  -- issue #46: устарела, не маппится
    fund_id       uuid        NOT NULL REFERENCES funds.funds (id) ON DELETE CASCADE,
    operation_id  uuid        NOT NULL,              -- operations.transactions.id — расход-платёж (без FK между схемами)
    allocation_id uuid        NOT NULL REFERENCES funds.fund_allocations (id) ON DELETE CASCADE,  -- #157: позиция
    wallet_id     uuid        NOT NULL,              -- кошелёк позиции, с которой снят резерв (без FK)
    account_id    uuid        NULL,                  -- счёт позиции (без FK); NULL — общая позиция (#157)
    source_account_id uuid    NOT NULL,              -- #159: счёт-источник части платежа (без FK)
    amount        numeric     NOT NULL,              -- освобождено сейчас в валюте позиции (0 после отмены операции)
    source_amount numeric     NOT NULL,              -- #159: сколько части платежа ушло на эту строку, в валюте счёта-источника
    rate          numeric     NULL,                  -- #159: курс источник → позиция; NULL при одной валюте
    rate_kind     text        NOT NULL,              -- #159: Same | Payment | Manual | Historical
    rate_date     date        NULL,                  -- #159: дата исторического курса (только Historical)
    created_at    timestamptz NOT NULL,
    updated_at    timestamptz NOT NULL,
    CONSTRAINT pk_fund_linked_releases PRIMARY KEY (fund_id, operation_id, allocation_id, source_account_id),  -- #159: вместо (…, allocation_id) #157
    CONSTRAINT ck_fund_linked_releases_amount_non_negative CHECK (amount >= 0),
    CONSTRAINT ck_fund_linked_releases_source_amount_non_negative CHECK (source_amount >= 0),
    CONSTRAINT ck_fund_linked_releases_rate_kind CHECK (rate_kind IN ('Same', 'Payment', 'Manual', 'Historical'))
);
CREATE INDEX ix_fund_linked_releases_operation ON funds.fund_linked_releases (operation_id);
CREATE INDEX ix_fund_linked_releases_allocation ON funds.fund_linked_releases (allocation_id);

-- #159 (GPT_FIX 0201 к #174): обработанный платёж целиком — повтор и изменение различаются по отпечатку фактов, а не по строкам.
CREATE TABLE funds.payment_release_facts (
    operation_id  uuid         PRIMARY KEY,           -- расход-платёж (без FK между схемами)
    fingerprint   varchar(64)  NOT NULL,              -- SHA-256 (hex) фактов платежа: кошелёк, валюта, дата, проводки, ручной курс
    is_released   boolean      NOT NULL,              -- распределение действует; false после отмены операции
    created_at    timestamptz  NOT NULL,
    updated_at    timestamptz  NOT NULL
);

-- ADR-0017 §14 (миграция 20261206192340_AddFundReservePlans): планы резервирования — плановые пополнения фонда.
CREATE TABLE funds.fund_reserve_plans (
    id            uuid        PRIMARY KEY,
    fund_id       uuid        NOT NULL REFERENCES funds.funds (id) ON DELETE CASCADE,
    account_id    uuid        NOT NULL,              -- счёт любой валюты (без FK между схемами)
    currency_id   uuid        NOT NULL,              -- валюта счёта (= валюта amount), хранится с планом
    amount        numeric     NOT NULL,              -- в валюте счёта
    frequency     varchar(16) NOT NULL,              -- 'Once' | 'Monthly'
    start_date    date        NOT NULL,
    end_date      date        NULL,                  -- только для Monthly; NULL — бессрочно
    created_at    timestamptz NOT NULL,
    updated_at    timestamptz NOT NULL,
    revision                    integer NOT NULL DEFAULT 1,      -- R3: ревизия расписания (смена start_date/frequency)
    effective_from              date,                            -- R3: первая дата текущей ревизии
    tracking_start              date,                            -- R3: раньше не планируется (без ретроактивных взносов)
    reconcile_on_tracking_start boolean NOT NULL DEFAULT false,  -- R3: legacy-план — наступление в tracking_start требует сверки
    CONSTRAINT ck_fund_reserve_plans_amount_positive CHECK (amount > 0),
    CONSTRAINT ck_fund_reserve_plans_frequency CHECK (frequency IN ('Once', 'Monthly')),
    CONSTRAINT ck_fund_reserve_plans_end_date CHECK (end_date IS NULL OR (frequency = 'Monthly' AND end_date >= start_date))
);
CREATE INDEX ix_fund_reserve_plans_fund ON funds.fund_reserve_plans (fund_id);

-- R3 (ADR-0023): исполнение наступления взноса — одна запись на ключ, не удаляется (история).
CREATE TABLE funds.fund_contribution_executions (
    id                  uuid        PRIMARY KEY,
    fund_id             uuid        NOT NULL REFERENCES funds.funds (id) ON DELETE CASCADE,
    schedule_id         uuid        NOT NULL,          -- id плана резервирования или фонда (стратегия)
    schedule_kind       varchar(16) NOT NULL,          -- 'ReservePlan' | 'Strategy'
    revision            integer     NOT NULL,
    original_date       date        NOT NULL,          -- исходная дата наступления (ключ)
    account_id          uuid        NOT NULL,          -- счёт исполнения (без FK)
    currency_id         uuid        NOT NULL,          -- валюта счёта = валюта сумм
    planned_amount      numeric,                       -- сумма наступления при первом исполнении; NULL — Surplus
    executed_amount     numeric     NOT NULL,          -- итог исполненного (0 — исполнение отменено)
    is_reconciliation   boolean     NOT NULL,          -- сверка legacy-взноса: резерв уже был, аллокация не создавалась
    reconciled_amount   numeric     NOT NULL DEFAULT 0, -- #97: часть executed_amount, привязанная сверкой к начальному резерву
    awaits_reconciliation boolean   NOT NULL DEFAULT false, -- #97/#103: несверенный взнос дня перехода, сохранённый под исходным ключом с исходными суммой/счётом/валютой (смена ревизии, суммы, счёта, удаление плана)
    remainder_cancelled boolean     NOT NULL,          -- недоисполненный остаток отменён явно
    created_at          timestamptz NOT NULL,
    updated_at          timestamptz NOT NULL,
    CONSTRAINT ck_fund_contribution_executions_kind CHECK (schedule_kind IN ('ReservePlan', 'Strategy')),
    CONSTRAINT ck_fund_contribution_executions_revision CHECK (revision >= 1),
    CONSTRAINT ck_fund_contribution_executions_executed CHECK (executed_amount >= 0),
    CONSTRAINT ck_fund_contribution_executions_planned CHECK (planned_amount IS NULL OR (planned_amount > 0 AND executed_amount <= planned_amount)),
    CONSTRAINT ck_fund_contribution_executions_reconciled CHECK (reconciled_amount >= 0 AND reconciled_amount <= executed_amount AND (is_reconciliation OR reconciled_amount = 0)),  -- #97
    CONSTRAINT ck_fund_contribution_executions_awaits_reconciliation CHECK (NOT awaits_reconciliation OR (is_reconciliation AND executed_amount = 0 AND reconciled_amount = 0))  -- #97
);
CREATE UNIQUE INDEX ux_fund_contribution_executions_key
    ON funds.fund_contribution_executions (fund_id, schedule_id, revision, original_date);
```

- **Одна аллокация на пару (фонд, счёт)** (до этапа 2 — на пару (фонд, кошелек)). Повторный резерв увеличивает `amount`, снятие — уменьшает. Снятая до нуля аллокация не удаляется: это история резервов, из-за которой фонд нельзя удалить физически (только закрыть, ADR-0010 §8). Закрытие фонда обнуляет все его аллокации.
- **Валюта аллокации** — валюта счёта (`currency_id`, этап 2, ADR-0012 М3): резервировать можно со счёта любой валюты; в валюту фонда аллокация пересчитывается по текущему курсу при чтении (не хранится). До этапа 2 валюта аллокации была валютой фонда, поэтому перенесённые аллокации получили `currency_id` фонда.
- **Зарезервировано по счёту** = сумма `amount` аллокаций счёта по фондам со `status = 'Active'`. Свободные средства и дефицит обеспечения резерва вычисляются при чтении (текущий баланс берется из `wallets.accounts`), не хранятся.
- **Расходы фонда (В13), `fund_spendings`.** Строка — только связь фонда с транзакцией и ручной курс. Учтён ли расход, решается при чтении по фактам транзакции (`IOperationFactsLookup`, удалённые включены): транзакция не удалена и имеет вид `Expense` (с issue #46 — по виду, а не по знаку суммы; с этапа 2 — в любой валюте). Сумма, кошелёк, счёт и дата берутся из транзакции в текущем виде — копий нет (issue #46). В валюту фонда — по `manual_rate`, пока валюта операции равна `manual_rate_currency_id`; иначе по текущему курсу (М8). Связь без транзакции (недостижимо при целостных данных, проверка V7 `issue46-verify.sql`) не показывается и не учитывается. `spent`, `remaining`, `toReserve`, `isReached` не хранятся. Фонд с расходами (включая расходы удалённых операций) не удаляется и не меняет валюту.
- **Снятие резерва платежом (В9), `fund_linked_releases`.** Расход фонда (`POST /funds/{id}/spendings`, в той же команде) снимает резерв самого фонда, платёж по кредиту (событие `LoanPaymentRecorded`) — активных фондов, связанных с этим кредитом; с этапа 2 — на каждом счёте, затронутом операцией (счёт C и счета частей списания), на сумму части в валюте счёта — не больше аллокации, старые фонды первыми; снятое записывается строкой на (фонд, операция, счёт). Мягкое удаление операции (`OperationDeleted`) возвращает снятое в активные фонды (старые первыми) в пределах свободных средств счёта после удаления; `amount` уменьшается на возвращённое, невозвращённое остаётся снятым. Восстановление операции (`OperationRestored`) снимает резерв заново, как новый платёж на текущую сумму транзакции (с issue #46 — и для платежа по кредиту: сумма из факта в валюте кредита, а не сохранённая копия), но не больше остатка до цели/остатка кредита, и увеличивает `amount` той же строки. Закрытые фонды не участвуют. Таблица — дочерняя сущность агрегата `Fund` (тот же токен `updated_at`). Изменение суммы операции-платежа (`OperationUpdated`) снятый резерв не пересчитывает. **С #159** возврат, восстановление и правку определяют строки освобождения (ниже): возврат — весь номинал один раз, правка перераспределяет.
- **Планы резервирования (ADR-0017 §14), `fund_reserve_plans`.** Дочерняя сущность агрегата `Fund` (тот же токен `updated_at` фонда). План резерв не создаёт и аллокации не меняет — он учитывается только в прогнозе `GET /reporting/financial-plan`. Наступления не хранятся: `Once` — в `start_date`, `Monthly` — каждый месяц в число `start_date` (в коротком месяце — последний день) до `end_date` включительно. `currency_id` — валюта счёта на момент сохранения (валюта счёта неизменна, ADR-0014 §7): сумма плана остаётся показуемой и после удаления счёта (тогда `walletId` в API — `null`). Закрытие фонда планы не удаляет, удаление фонда удаляет их каскадом. Миграция только добавляет таблицу (backward-compatible).
- **Стратегии и взносы (R3, ADR-0023).** Миграция `20261212234258_FundStrategiesAndContributions` — только добавление: колонки фонда и плана с умолчаниями (существующие фонды — `Manual`, приоритет 0), таблица `fund_contribution_executions`, CHECK и уникальный индекс ключа наступления. Существующим планам резервирования миграция ставит `tracking_start = effective_from` = бизнес-дата миграции (пояс из `reference_data.user_settings`, если таблица есть, иначе UTC) и `reconcile_on_tracking_start = true`: старые связи «резерв ↔ наступление» не угадываются, наступление в `tracking_start` ждёт сверки пользователем. Исполнение меняет аллокацию на разницу итоговой суммы в той же транзакции фонда (токен `updated_at` фонда); одновременная вставка того же ключа ловится индексом `ux_fund_contribution_executions_key` (`409`). Записи исполнений не удаляются при расходах, снятии резерва и смене расписания; удаляются только каскадом с фондом.
- **Атрибуция сверки (release blocker #97, ADR-0023 §6).** Миграция `20261213133132_ReconciliationAttribution` — только добавление: `fund_allocations.initial_amount` (резерв на счёте на дату перехода; для фондов с legacy-планами — `amount` минус `executed_amount − reconciled_amount` исполнений этого счёта, иначе 0) и `fund_contribution_executions.reconciled_amount` (у существующих сверок = `executed_amount`), CHECK-ограничения. Сверка не может поднять свою часть выше `initial_amount` минус части других сверок фонда на этом счёте. Строки и ID не удаляются и не переименовываются. Миграция `20261213140350_ReconciliationObligation` — только добавление: `fund_contribution_executions.awaits_reconciliation` (существующие строки — `false`) и CHECK. Строка с `awaits_reconciliation = true` создаётся, когда план с несверенным взносом дня перехода получает новую ревизию, дату окончания раньше перехода или фонд переходит на автоматическую стратегию: взнос сохраняется под прежним ключом и ждёт сверки (ADR-0023 §6, решение владельца 2026-12-13); первая сверка снимает пометку.
- **Тип фонда и журнал резервов (#125/#126, [ADR-0027](../architecture/adr/0027-fund-kinds-debt-queue-and-plan-budget-items.md) §1, §4, §8).** Миграция `20261216215106_FundKindAndReserveJournal` — только добавление: `funds.kind` (у всех существующих фондов `'Unclassified'`, тип не угадывается — в том числе по `linked_debt_id`; инвентаризация legacy-связей — `backend/scripts/issue125-legacy-fund-links-inventory.sql`, только чтение), `funds.reserve_journal_from` (у существующих — бизнес-дата миграции в поясе `reference_data.user_settings.time_zone_id`, без таблицы/пояса — UTC; критик N3), `fund_spendings.fund_kind` (существующие — `'Unclassified'`), таблица `fund_reserve_entries`, CHECK и индексы. Журнал пишется `FundsUnitOfWork` в той же транзакции из событий `FundReserved`/`FundReleased`; строка получает бизнес-дату сохранения и тип фонда в этот момент (`fund_kind`), расход фонда — тип при записи (`fund_spendings.fund_kind`): смена типа позже не переписывает факт и возвраты закрытых месяцев статьи плана (критик C2). Факт взносов статьи — причины `Reserve:Manual`, `Reserve:Contribution`, `Release:ContributionUndone`; ручное снятие (`Release:Manual`), закрытие фонда (`Release:FundClosed`) и снятие расходом или платежом (`Release:LinkedPayment`) взносами не считаются (критик C1). Месяц, начавшийся раньше `reserve_journal_from`, по факту — `Partial`. **`Down`** отказывает (`RAISE EXCEPTION`, ничего не меняя), если у фонда выбран тип, в журнале есть хотя бы одна строка или у расхода записан тип ≠ `Unclassified` (критик N7 — как `AddOperationDescription.Down`); иначе удаляет таблицу, колонки и CHECK.
- **Графики взносов удалены (#139, [ADR-0028](../architecture/adr/0028-fund-contribution-schedules-removed.md)).** Схема не меняется, новой миграции нет: таблицы `fund_reserve_plans`, `fund_contribution_executions` и колонки `funds.strategy`, `contribution_*`, `schedule_revision`, `schedule_effective_from` (с их CHECK-ограничениями) остаются и кодом больше не пишутся — EF отображает колонки фонда теневыми свойствами, таблицы — конфигурациями только для чтения. `fund_contribution_executions` читается Reporting'ом как история: плановый номинал прошлых месяцев legacy-ссылки `Fund` и часть исполнения до `reserve_journal_from` (факт закрытых месяцев); `fund_reserve_plans` не читается. Факт взносов — `fund_reserve_entries`. Удаление этих таблиц и колонок — отдельное решение с миграцией, отказывающей в `Down` (данные теряются).
- **Строки освобождения платежом (#159, [ADR-0032](../architecture/adr/0032-wallet-reserves.md) §4).** Строка `fund_linked_releases` — (фонд, операция, позиция, счёт-источник): освобождено в валюте позиции, часть платежа в валюте счёта, курс и его вид. Отмена операции возвращает ровно `amount` каждой строки один раз (без ограничения свободными средствами — заменяет прежнее правило В9 выше) и обнуляет `amount`, источник и курс остаются; правка — виртуальная отмена и новое распределение в одной транзакции. Миграция `20270102063356_PaymentReleaseLines` (Funds): новые колонки добавляются NULL-допустимыми, заполняются `source_account_id = account_id`, `source_amount = amount`, `rate_kind = 'Same'` (суммы существующих строк, в том числе нулевых и частично возвращённых, не меняются), затем NOT NULL, новый PK и CHECK. До записи `PaymentReleaseLines.ProblemsReportSql` (строка без счёта) → `RAISE EXCEPTION` со списком; итоги по валютам позиций (`TotalsReportSql`: строк, нулевых, сумма) — `RAISE NOTICE` до и после. **`Down`** до записи отказывает (`DownProblemsReportSql`), если строка не помещается в прежнюю схему: несколько счетов-источников одной позиции в операции, `rate_kind <> 'Same'`, `source_account_id IS DISTINCT FROM account_id` (общая позиция с NULL счёта тоже); иначе удаляет колонки и возвращает PK `(fund_id, operation_id, allocation_id)` без потерь. Та же миграция создаёт пустую `payment_release_facts` (обработанный платёж: отпечаток фактов и признак действующего распределения; существующие строки освобождения не меняются и до первой обработки платежа идут по прежнему правилу); `Down` удаляет её после проверок.
- **Позиции резерва (#157, [ADR-0032](../architecture/adr/0032-wallet-reserves.md) §2, §5).** Миграция `20270102043715_ReservePositions` (Funds): `fund_allocations.id` — стабильный ID позиции (непустой прежний id сохраняется, пустой заполняется `gen_random_uuid()`), PK по `id`; `account_id` допускает NULL (позиция всего кошелька); уникальность — два частичных индекса (`ux_fund_allocations_account_position`, `ux_fund_allocations_wallet_position`); `fund_reserve_entries.allocation_id` и `fund_linked_releases.allocation_id` (FK на позицию, PK `(fund_id, operation_id, allocation_id)`) заполняются по (фонд, счёт). Суммы, валюты и счета не меняются, нулевые позиции с историей остаются. До записи миграция проверяет `ReservePositions.ProblemsReportSql` (строка журнала или снятие без позиции, журнал в другой валюте, дубли прежних id) и при находках останавливается с `RAISE EXCEPTION` и списком ID; итоги по валютам (`PositionTotalsReportSql`) выводятся `RAISE NOTICE` до и после. **`Down`** возвращает прежние ключи, `id` остаётся NULL-допустимой колонкой, не отображаемой EF. Граница обратимости: `Down` без потерь (позиции, в том числе нулевые с историей, строки журнала и снятия платежами сохраняют строки, суммы, валюты и счета), пока каждая позиция адресная, одна на фонд и счёт и в валюте своего счёта. Иначе — общая позиция, вторая позиция фонда на счёте или адресная позиция в другой валюте, чем счёт, — `Down` до любой записи отказывает (`RAISE EXCEPTION` со списком ID позиций, тот же список даёт `ReservePositions.DownProblemsReportSql`), и прежняя схема восстанавливается только из согласованной копии (§5). Проверка валюты читает `wallets.accounts.currency_id`.
- **Конкурентный доступ.** Создание и увеличение резерва выполняются под тем же advisory lock кошелька, что и команды Operations/Wallets (`pg_advisory_xact_lock(hashtextextended(wallet_id, 0))`), поэтому два резерва на один кошелек не могут оба пройти проверку свободных средств. Параллельное изменение одного фонда отсекается проверкой `updated_at` (EF Core concurrency token) → `409`.

## Схема `debts`

Модуль Debts (ADR-0010 §3): кредиты с графиком (#8). Справочника кредиторов нет с #140 (ADR-0026 §11, миграция Debts `LoanCreditorName`): кредитор — название `debts.loans.creditor_name`. Денег схема не хранит: платёж — обычная транзакция расхода в `operations.transactions`, здесь только связь по `operation_id`.

**Устаревшие таблицы `debts.debts` и `debts.debt_repayments` (В13, 2026-12-02).** Долги перенесены в фонды миграцией Funds `MergeDebtsIntoFunds` (см. [api-design.md](../api/api-design.md), «Перенос долгов в фонды»). Таблицы остаются в БД без изменений как резервная копия исходных данных: код их не читает и не пишет (миграция Debts `RemoveDebtMapping` только убирает их из модели EF, схему не меняет), Миграция `LoanCreditorName` (#140) скопировала в `debts.debts.creditor_name` название кредитора и сняла FK `fk_debts_creditor` вместе со справочником; `creditor_id` остаётся прежним значением без ссылки. Удаление таблиц и `funds.funds.linked_debt_id` — отдельное решение владельца.

```sql
CREATE SCHEMA debts;

-- debts.creditors удалена миграцией LoanCreditorName (#140).

CREATE TABLE debts.debts (
    id               uuid PRIMARY KEY,
    creditor_id      uuid         NOT NULL,  -- id удалённого справочника, без FK с #140
    creditor_name    varchar(200) NULL,      -- #140: копия названия кредитора
    name             varchar(200) NOT NULL,
    currency_id      uuid         NOT NULL,  -- reference_data.currencies.id, без FK
    original_amount  numeric      NOT NULL CHECK (original_amount > 0),
    start_date       date         NOT NULL,
    cancelled_at     timestamptz  NULL,      -- NOT NULL = статус Cancelled
    created_at       timestamptz  NOT NULL,
    updated_at       timestamptz  NOT NULL
);
CREATE INDEX ix_debts_creditor    ON debts.debts (creditor_id);
CREATE INDEX ix_debts_currency    ON debts.debts (currency_id);
CREATE INDEX ix_debts_created_at  ON debts.debts (created_at);

CREATE TABLE debts.debt_repayments (
    id              uuid PRIMARY KEY,
    debt_id         uuid        NOT NULL REFERENCES debts.debts (id) ON DELETE CASCADE,
    operation_id    uuid        NOT NULL,  -- operations.operations.id, без FK
    wallet_id       uuid        NOT NULL,  -- wallets.wallets.id, без FK
    amount          numeric     NOT NULL CHECK (amount > 0),  -- сумма на момент связи
    repayment_date  date        NOT NULL,
    created_at      timestamptz NOT NULL
);
CREATE UNIQUE INDEX ux_debt_repayments_operation ON debts.debt_repayments (operation_id);
CREATE INDEX ix_debt_repayments_debt ON debts.debt_repayments (debt_id);

CREATE TABLE debts.loans (
    id               uuid PRIMARY KEY,
    creditor_name    varchar(200) NOT NULL,  -- #140: кредитор кредита, без справочника
    name             varchar(200) NOT NULL,
    currency_id      uuid         NOT NULL,  -- reference_data.currencies.id, без FK
    amount_to_repay  numeric      NOT NULL CHECK (amount_to_repay > 0),  -- #121: копия Σ графика, пишется только агрегатом; ≠ Σ — legacy (ADR-0026 §7)
    start_date       date         NOT NULL,
    cancelled_at     timestamptz  NULL,
    created_at       timestamptz  NOT NULL,
    updated_at       timestamptz  NOT NULL,
    default_wallet_id          uuid NULL,  -- R1b: wallets.wallets.id, без FK; кошелёк платежей (сбрасывается при удалении кошелька)
    expense_operation_type_id  uuid NULL,  -- R1b: reference_data.operation_types.id, без FK; тип расхода платежей (тип «используется»)
    next_schedule_position     integer NOT NULL DEFAULT 0,  -- #121 (ADR-0026 §4, ревью N4): следующая свободная позиция графика, позиции не переиспользуются
    CONSTRAINT ck_loans_creditor_name CHECK (creditor_name = btrim(creditor_name) AND char_length(creditor_name) BETWEEN 1 AND 200)  -- #140
);
CREATE INDEX ix_loans_currency    ON debts.loans (currency_id);
CREATE INDEX ix_loans_created_at  ON debts.loans (created_at);

-- Issue #46: график — owned-коллекция значений LoanScheduleEntry без собственного id.
CREATE TABLE debts.loan_schedule_items (
    loan_id   uuid    NOT NULL REFERENCES debts.loans (id) ON DELETE CASCADE,
    position  integer NOT NULL,  -- ключ пункта (ADR-0026 §4): не перенумеровывается при правке суммы и структуры; порядок при равных датах
    due_date  date    NOT NULL,
    amount    numeric NOT NULL CHECK (amount > 0),
    is_executed boolean NOT NULL DEFAULT false,  -- ADR-0026 §10: пункт исполнен при создании кредита (дата раньше бизнес-даты создания), без платежей/операций
    id        uuid    NULL,      -- issue #46: устарела, не маппится
    CONSTRAINT pk_loan_schedule_items PRIMARY KEY (loan_id, position)  -- заменил PK по id; дубли position перенумерованы миграцией (V9)
);
CREATE INDEX ix_loan_schedule_items_loan_date ON debts.loan_schedule_items (loan_id, due_date);

-- #121 (ADR-0026 §10, решение владельца 2026-12-16): миграция Debts 20261216174939_LoanScheduleItemExecuted — аддитивная
-- ADD COLUMN is_executed boolean NOT NULL DEFAULT false; существующие строки получают false (данные и показатели не меняются),
-- Down удаляет колонку. true ставится только при создании кредита; любая запись графика сохраняет пункт с флагом как есть.
-- Остаток = max(0, amount_to_repay − учтённые платежи − Σ amount исполненных пунктов). Проверка — dry-run, результат (в).
-- #121 (ревью N4, ADR-0026 §4): миграция Debts 20261216190536_LoanNextSchedulePosition — аддитивная
-- ADD COLUMN debts.loans.next_schedule_position integer NOT NULL DEFAULT 0 и заполнение max(position)+1 (0 для пустого графика);
-- данные не теряются, Down удаляет колонку. Новые пункты PUT/«Заполнить график» получают позиции с неё — позиция удалённого пункта
-- не достаётся другому. Аудит графика: «#позиция дата:сумма[:executed]».
-- #121 (ADR-0026 §1–§9): прочая схема не меняется. Новая модель: amount_to_repay = Σ loan_schedule_items.amount, оба пишутся
-- в одной записи агрегата. Legacy (пустой график или Σ ≠ amount_to_repay) вычисляется при чтении, не хранится; до явного
-- согласования пользователем читается по прежним правилам. Классификация данных — read-only backend/scripts/issue121-loans-dry-run.sql.
-- Запись графика: SELECT … FROM debts.loans … FOR UPDATE, затем SELECT 1 FROM operations.transactions WHERE id = ANY(…) ORDER BY id FOR SHARE.

CREATE TABLE debts.loan_payments (
    operation_id  uuid        NOT NULL,  -- operations.transactions.id, без FK; PK с issue #46
    loan_id       uuid        NOT NULL REFERENCES debts.loans (id) ON DELETE CASCADE,
    created_at    timestamptz NOT NULL,
    -- issue #46: копии операции устарели — NULL-допустимые, не маппятся (contract-миграция — вопрос 1)
    id            uuid        NULL,
    wallet_id     uuid        NULL,
    amount        numeric     NULL,
    payment_date  date        NULL,
    CONSTRAINT pk_loan_payments PRIMARY KEY (operation_id),  -- заменил PK по id и ux_loan_payments_operation
    CONSTRAINT ck_loan_payments_amount_positive CHECK (amount IS NULL OR amount > 0)
);
CREATE INDEX ix_loan_payments_loan ON debts.loan_payments (loan_id);
```

**Что не хранится.** Остаток, статус `Repaid` и статусы пунктов графика («оплачен / частично / просрочен / ожидается») вычисляются при чтении. Источник — факты операций (`IOperationFactsLookup`, удалённые операции включены). Платёж учитывается, если транзакция не удалена, имеет вид `Expense` (с issue #46 — по виду, а не по знаку суммы) и в валюте кредита; сумма, кошелёк и дата берутся из транзакции в текущем виде — копий в `loan_payments` нет (issue #46). Поэтому мягкое удаление или восстановление операции в Operations не требует синхронизации этой схемы.

**Жизненный цикл (ADR-0010 §8).** Кредит со связанными платежами (включая платежи удалённых операций) не удаляется — `cancelled_at` переводит его в `Cancelled`. Без платежей запись удаляется физически, график — каскадом. Кредитор, на которого ссылается кредит или устаревшая запись долга, не удаляется (`ON DELETE RESTRICT` + проверка в приложении), а деактивируется.

**Блокировка.** Команды платежа и изменения берут `SELECT ... FOR UPDATE` по строке кредита до чтения остатка, поэтому два параллельных платежа не превысят остаток.

## Этап 2: миграции счетов (ADR-0012, ADR-0013 §2)

Перенос «кошелёк → один счёт» (М5) на проде, без потерь и без удаления данных. Счёт перенесённого кошелька получает `id` кошелька, поэтому ссылки в остальных схемах переносятся как `account_id = wallet_id`: миграции модулей не читают чужие схемы и не зависят от порядка применения (порядок в `Program.cs` прежний: Wallets → … → Operations → BalanceHistory → … → Funds → Debts → Planning).

| Модуль | Миграция | Схема | Перенос данных (константа SQL) |
|---|---|---|---|
| Wallets | `20261202142434_AddAccounts` | таблица `accounts` (`ux_accounts_wallet_currency`, `ix_accounts_currency`); `wallets.display_currency_id`; `currency_id`, `initial_balance_amount`, `current_balance_amount` → nullable, без маппинга; `ix_wallets_currency` удалён | `WalletsToAccountsTransfer.Sql`: счёт `id = wallet.id` с валютой, балансами, датой начала учёта и `created_at` кошелька (только для кошельков без счетов, `ON CONFLICT DO NOTHING`); `display_currency_id = currency_id`; затем `display_currency_id NOT NULL` |
| Operations | `20261202143337_AddAccounts` | `operations.account_id`; `transfers.source_account_id`, `target_account_id`, `target_amount`, `target_currency_id`; таблица `operation_spill_parts`; `ix_operations_account_date`; `ux_operations_account_correction_date` вместо `ux_operations_wallet_correction_date`; `ck_transfers_distinct_accounts` вместо `ck_transfers_distinct_wallets`; `ck_transfers_target_amount_positive`; `ix_transfers_source_account`, `ix_transfers_target_account` | `OperationsAccountsTransfer.Sql`: `account_id = wallet_id`, `source/target_account_id = source/target_wallet_id`, `target_amount = amount`, `target_currency_id = currency_id` (`WHERE … IS NULL`); затем `SET CONSTRAINTS ALL IMMEDIATE` (отложенные FK между `operations` и `transfers` проверяются до `ALTER`) и NOT NULL |
| BalanceHistory | `20261202142304_SnapshotsPerAccount` | `balance_snapshots.account_id`; PK `(account_id, snapshot_date)` вместо `(wallet_id, snapshot_date)` | `SnapshotsPerAccountTransfer.Sql`: `account_id = wallet_id` (`WHERE account_id IS NULL`); `Down` падает, если у кошелька уже есть слепки нескольких счетов на одну дату (ничего не сливается молча) |
| Funds | `20261202142840_AllocationsPerAccount` | `account_id` в `fund_allocations`, `fund_linked_releases`, `fund_spendings`; `currency_id` в `fund_allocations`, `fund_spendings`; `fund_spendings.manual_rate` (+ `ck_fund_spendings_manual_rate_positive`); `ux_fund_allocations_fund_account`, `ix_fund_allocations_account`, `ux_fund_linked_releases_fund_operation_account` вместо индексов по кошельку | `AllocationsPerAccountTransfer.Sql`: `account_id = wallet_id` во всех трёх таблицах; `currency_id` аллокаций и расходов = валюта фонда (до этапа 2 они были только в валюте фонда); затем NOT NULL |
| Planning, Debts, Budgeting, ExchangeRates, Audit, ReferenceData | — | — | не нужны: `wallet_id` остаётся, кросс-курсы считаются при чтении |

- **Идемпотентность.** EF применяет каждую миграцию один раз; SQL переноса написан с `WHERE … IS NULL` / `NOT EXISTS` / `ON CONFLICT DO NOTHING` и вынесен константой, чтобы его можно было повторить вручную без дублей.
- **Ничего не удаляется.** Остаются `wallets.currency_id`, `initial_balance_amount`, `current_balance_amount` (снимок на момент миграции), `wallet_id` в операциях, переводах, слепках, аллокациях, расходах и снятиях фондов (денормализация для фильтров и истории), `transfers.amount`/`currency_id` (= списание). Удаление — отдельным релизом с согласия владельца.
- **Откат (`Down`) не теряет данные этапа 2 молча (ревью W3, R1).** Каждая миграция этапа падает (ошибкой БД, ничего не теряя), пока есть данные, которые прежняя схема не удержит: Operations — части списания, `account_id <> wallet_id`, переводы внутри кошелька или с конвертацией; BalanceHistory — слепки нескольких счетов кошелька на одну дату; Wallets — второй или архивный счёт, счёт со своим `id`, кошелёк без счёта, валюта отображения ≠ валюте счёта (иначе `Down` копирует валюту, балансы и дату начала учёта единственного счёта обратно в легаси-колонки кошелька — баланс после миграции не откатывается к снимку дня миграции); Funds — аллокация или расход на счёте с `id <> wallet_id`, в валюте не фонда, расход с `manual_rate`.
- **Окно деплоя.** Старый контейнер до health-check нового продолжает обслуживать запросы. Вставки старым кодом после NOT NULL падают с `500` (не теряются молча). Но **правка, удаление и восстановление операции** старым кодом меняют только существующие строки `operations` и легаси-колонку `wallets.wallets.current_balance_amount` — коммит успешен, а `wallets.accounts.current_balance_amount` не меняется; операция, вставленная старым кодом между миграциями Wallets и Operations, получает `account_id = wallet_id`, а её дельта остаётся в легаси-колонке. Такое расхождение ошибкой не видно, поэтому после переключения обязательна сверка всех счетов с журналом (ниже). Режима обслуживания нет.
- **Сверка балансов счетов с журналом после деплоя** (чек-лист релиза 0.8.0; *с 0.9.0 — `backend/scripts/issue46-reconcile-account-balances.sql` по проводкам `operations.postings`, см. раздел «Схема `operations`» и «Issue #46: миграции» ниже; `stage2-…` читает старые таблицы и для данных после 0.9.0 не годится*): `backend/scripts/stage2-reconcile-account-balances.sql` — для **каждого** счёта `current_balance_amount = initial_balance_amount + Σ applied_delta_amount неудалённых операций счёта (обычные операции, ноги переводов, корректирующие суммы) + Σ amount частей списания с этого счёта у неудалённых операций`; ожидается 0 строк. Найденные строки разобрать (аудит, время запроса относительно деплоя) и только по согласованию с владельцем выровнять баланс по журналу (образец `UPDATE` — в конце файла). Тот же инвариант проверяет `AssertWalletInvariantAsync` в интеграционных тестах.
- **Проверки после миграции на проде** (чек-лист релиза): число счетов = числу кошельков, у каждого счёта `id = wallet_id`; нет строк с `account_id IS NULL` в `operations.operations`, `operations.transfers` (`source/target_account_id`), `balance_history.balance_snapshots`, `funds.fund_allocations`, `funds.fund_spendings`, `funds.fund_linked_releases`; `wallets.accounts.current_balance_amount` совпадает со старой `wallets.wallets.current_balance_amount`; нет операций, у которых `currency_id` отличается от валюты кошелька на момент миграции (до этапа 2 таких быть не должно); `dotnet ef migrations has-pending-model-changes` — пусто по всем `DbContext`.

## Issue #46: миграции единой транзакции (ADR-0014 §8)

Все миграции — expand: ничего не удаляют, старые таблицы и колонки перестают маппиться. Удаление (contract) — отдельным PR после выпуска, повторной сверки `issue46-verify.sql` на проде и явного согласия владельца (вопрос 1, `docs/PROGRESS.md` П46.7).

| Модуль | Миграция | Что делает |
|---|---|---|
| ReferenceData | `20261204190359_OperationBehaviorAsCode` | `operation_types.behavior_kind` (`ck_operation_types_behavior_kind`) из `operation_behavior_kinds.code`; типы с поведением `Transfer` деактивируются; `behavior_kind_id` NULL-допустимая |
| Operations | `20261204192349_UnifiedTransactions` | таблицы `transactions`, `postings`; перенос данных с сохранением id (`OperationsUnifiedTransactionsBackfill`) |
| Planning | `20261204180000_ExecutionAmountFromFacts` | `occurrence_executions.amount` NULL-допустимая, CHECK снят |
| Funds | `20261204191533_NaturalKeysAndFactsOnly` | `fund_spendings`: PK `operation_id`, `manual_rate_currency_id` (заполнена из `currency_id` при `manual_rate IS NOT NULL`), копии NULL-допустимые, CHECK суммы снят; `fund_allocations` PK `(fund_id, account_id)`; `fund_linked_releases` PK `(fund_id, operation_id, account_id)`; `id` NULL-допустимые |
| Debts | `20261204191806_LoanValuesAndFactsOnly` | `loan_schedule_items`: дубли `(loan_id, position)` перенумерованы по `(due_date, position, id)`, PK `(loan_id, position)`; `loan_payments`: PK `operation_id`, копии NULL-допустимые, CHECK → `amount IS NULL OR amount > 0`; `id` NULL-допустимые |

- **Откат (`Down`).** Корректен только до первой записи новой версией. Operations: удаляет новые таблицы и падает, если новая версия уже записала транзакцию, которой нет в старых таблицах. Funds, Debts, Planning: восстанавливают суррогатные `id` и копии сначала из `operations.transactions` с проводкой `Main`, затем из `operations.operations`; если взять неоткуда — `RAISE EXCEPTION … cannot be reverted`, ничего не меняется.
- **Окно деплоя.** Старый контейнер до health-check нового пишет в старые таблицы. Меры: деплой без активности пользователя; после остановки старого контейнера — `backend/scripts/issue46-catchup.sql` (идемпотентный, прерывается, если новая версия уже писала), затем `issue46-verify.sql` (V1–V10, первый результат — нарушения, ожидается 0 строк) и `issue46-reconcile-account-balances.sql` (ожидается 0 строк). Тип операции, созданный старым кодом в окне, упадёт на `NOT NULL behavior_kind` — catch-up для справочника не нужен.
- **V8 (информационно).** Расход фонда, платёж по кредиту или исполнение плана, у которых транзакция не того вида (например, позже переведена в отрицательную корректировку дельтой), раньше учитывались по знаку суммы, теперь не учитываются — список показать владельцу до выкатки.

## Сводная таблица: схема ↔ модуль ↔ таблицы

| Схема | Модуль | Таблицы |
|---|---|---|
| `reference_data` | ReferenceData | `wallet_types`, `operation_types`, `currencies`, `available_currencies`, `user_settings` (ADR-0020 §1); устаревшая без маппинга — `operation_behavior_kinds` (issue #46) |
| `wallets` | Wallets | `wallets`, `accounts` (этап 2) |
| `operations` | Operations | `transactions`, `postings` (issue #46); устаревшие без маппинга — `operations`, `transfers`, `operation_spill_parts` |
| `balance_history` | BalanceHistory | `balance_snapshots` |
| `exchange_rates` | ExchangeRates | `latest_exchange_rates`, `historical_exchange_rates`, `historical_rate_coverage` |
| `audit` | Audit | `audit_entries` |
| `planning` | Planning | `planned_transactions`, `occurrence_overrides`, `occurrence_executions`, `spending_plans`, `financial_plans`, `financial_plan_revisions` (R4) |
| `budgeting` | Budgeting | `expense_categories`, `expense_category_operation_types`, `budgets`, `budget_category_limits`, `budget_month_selections` |
| `funds` | Funds | `funds`, `fund_allocations`, `fund_spendings`, `fund_linked_releases`, `fund_reserve_plans` |
| `debts` | Debts | `creditors`, `loans`, `loan_schedule_items`, `loan_payments`; устаревшие без маппинга — `debts`, `debt_repayments` (В13) |

`Reporting` не владеет таблицами — читает через узкие read-контракты остальных модулей или (как будущая оптимизация) через SQL-представления, объединяющие несколько схем на чтение.
