-- Issue #46 (ADR-0014 §8, docs/PROGRESS.md П46.4): догоняющий перенос правок старой версии после миграции UnifiedTransactions.
--
-- Зачем: в окне деплоя старый контейнер ещё пишет в operations.operations / operation_spill_parts / transfers, а
-- миграция уже скопировала их в operations.transactions / postings. Скрипт повторяет перенос (идемпотентно) и переносит
-- то, что старая версия изменила после него.
--
-- Когда: после того как старый контейнер остановлен и ДО того, как новой версией начали пользоваться; затем
-- backend/scripts/issue46-verify.sql и backend/scripts/issue46-reconcile-account-balances.sql.
--   psql "$DATABASE_URL" -v ON_ERROR_STOP=1 -f backend/scripts/issue46-catchup.sql
-- Повторный запуск безопасен (второй прогон ничего не меняет).
--
-- Что переносится:
--   1. новые строки старых таблиц (операции, корректировки, части списания, переводы) — тот же SQL, что в миграции
--      (OperationsUnifiedTransactionsBackfill.Sql; тест UnifiedTransactionsMigrationTests сверяет копию);
--   2. обычная операция/корректировка, изменённая старой версией (updated_at старой строки новее или отличается
--      deleted_at): поля транзакции обновляются, её проводки удаляются и создаются заново из старой строки и её частей;
--   3. удаление/восстановление перевода (deleted_at);
--   4. корректировка, физически удалённая старой версией: её транзакция удаляется (вместе с проводками);
--   5. Funds: manual_rate_currency_id расходов фонда с ручным курсом, записанных старой версией.
-- Ограничения:
--   - суммы/даты/ноги перевода после переноса не синхронизируются (старая версия перевод не редактирует);
--   - если новая версия уже записала данные, скрипт прерывается (guard ниже): транзакция не Корректировка без строки в
--     старых таблицах — признак записи новой версии. Корректировку, созданную новой версией, guard отличить не может —
--     поэтому скрипт запускается строго до начала работы новой версии.
--   - балансы счетов (wallets.accounts) скрипт не меняет: расхождения показывает issue46-reconcile-account-balances.sql.

BEGIN;

-- ---- Guard: новая версия ещё не писала ----
DO $$
DECLARE
    foreign_rows bigint;
BEGIN
    SELECT count(*) INTO foreign_rows
    FROM operations.transactions t
    WHERE CASE WHEN t.kind = 'Transfer' THEN
              NOT EXISTS (SELECT 1 FROM operations.transfers tr WHERE tr.id = t.id)
          WHEN t.kind = 'StatedBalanceCorrection' THEN false
          ELSE
              NOT EXISTS (SELECT 1 FROM operations.operations o WHERE o.id = t.id AND o.transfer_id IS NULL)
          END;

    IF foreign_rows > 0 THEN
        RAISE EXCEPTION 'issue46-catchup: % transaction(s) have no row in the pre-#46 tables — the new version has already written; catch-up is not applicable.', foreign_rows;
    END IF;
END $$;

-- Порядок: сначала шаги 2 и 4 (изменённые и физически удалённые записи, уже перенесённые миграцией), затем шаг 1
-- (новые строки). Иначе часть списания, которую старая версия пересоздала с новым id на том же счёте, при повторе
-- переноса нарушила бы ux_postings_transaction_account до того, как шаг 2 перестроит проводки этой транзакции.

-- ---- 2. Обычные операции и корректировки, изменённые старой версией ----
DROP TABLE IF EXISTS pg_temp.issue46_type_behavior;
CREATE TEMP TABLE issue46_type_behavior (id uuid PRIMARY KEY, code text NOT NULL);
DO $$
BEGIN
    IF to_regclass('reference_data.operation_types') IS NULL THEN
        RETURN;
    END IF;

    IF EXISTS (SELECT 1 FROM information_schema.columns
               WHERE table_schema = 'reference_data' AND table_name = 'operation_types' AND column_name = 'behavior_kind') THEN
        EXECUTE 'INSERT INTO issue46_type_behavior (id, code)
                 SELECT id, behavior_kind FROM reference_data.operation_types WHERE behavior_kind IS NOT NULL
                 ON CONFLICT (id) DO NOTHING';
    END IF;

    IF to_regclass('reference_data.operation_behavior_kinds') IS NOT NULL
       AND EXISTS (SELECT 1 FROM information_schema.columns
                   WHERE table_schema = 'reference_data' AND table_name = 'operation_types' AND column_name = 'behavior_kind_id') THEN
        EXECUTE 'INSERT INTO issue46_type_behavior (id, code)
                 SELECT ot.id, CASE bk.code WHEN ''Adjustment'' THEN ''DeltaAdjustment'' ELSE bk.code END
                 FROM reference_data.operation_types ot
                 JOIN reference_data.operation_behavior_kinds bk ON bk.id = ot.behavior_kind_id
                 ON CONFLICT (id) DO NOTHING';
    END IF;
END $$;

DROP TABLE IF EXISTS pg_temp.issue46_changed;
CREATE TEMP TABLE issue46_changed AS
SELECT o.id
FROM operations.operations o
JOIN operations.transactions t ON t.id = o.id
WHERE o.transfer_id IS NULL
  AND (o.updated_at > t.updated_at OR o.deleted_at IS DISTINCT FROM t.deleted_at);

UPDATE operations.transactions t
SET kind = CASE
        WHEN o.is_correction THEN 'StatedBalanceCorrection'
        WHEN o.adjustment_mode IS NOT NULL THEN 'DeltaAdjustment'
        WHEN tb.code IN ('Income', 'Expense', 'DeltaAdjustment') THEN tb.code
        WHEN o.applied_delta_amount < 0
             OR EXISTS (SELECT 1 FROM operations.operation_spill_parts sp WHERE sp.operation_id = o.id) THEN 'Expense'
        ELSE 'Income'
    END,
    operation_type_id = CASE WHEN o.is_correction THEN NULL ELSE o.operation_type_id END,
    amount = o.amount,
    currency_id = o.currency_id,
    stated_balance_amount = o.stated_balance_amount,
    operation_date = o.operation_date,
    updated_at = o.updated_at,
    deleted_at = o.deleted_at
FROM operations.operations o
LEFT JOIN issue46_type_behavior tb ON tb.id = o.operation_type_id
WHERE t.id = o.id AND o.id IN (SELECT id FROM issue46_changed);

DELETE FROM operations.postings p WHERE p.transaction_id IN (SELECT id FROM issue46_changed);

INSERT INTO operations.postings
    (id, transaction_id, role, wallet_id, account_id, currency_id, amount, position, covered_amount, rate, is_manual_rate,
     operation_date, transaction_kind)
SELECT o.id, o.id, 'Main', o.wallet_id, o.account_id, o.currency_id, o.applied_delta_amount, 0, NULL, NULL, false,
       t.operation_date, t.kind
FROM operations.operations o
JOIN operations.transactions t ON t.id = o.id
WHERE o.id IN (SELECT id FROM issue46_changed);

INSERT INTO operations.postings
    (id, transaction_id, role, wallet_id, account_id, currency_id, amount, position, covered_amount, rate, is_manual_rate,
     operation_date, transaction_kind)
SELECT sp.id, o.id, 'Spill', o.wallet_id, sp.account_id, sp.currency_id, sp.amount, sp.position + 1, sp.covered_amount,
       sp.rate, sp.is_manual_rate, t.operation_date, t.kind
FROM operations.operation_spill_parts sp
JOIN operations.operations o ON o.id = sp.operation_id
JOIN operations.transactions t ON t.id = o.id
WHERE o.id IN (SELECT id FROM issue46_changed);

DROP TABLE IF EXISTS pg_temp.issue46_changed;
DROP TABLE IF EXISTS pg_temp.issue46_type_behavior;

-- ---- 4. Корректировки, физически удалённые старой версией ----
DELETE FROM operations.postings p
USING operations.transactions t
WHERE p.transaction_id = t.id AND t.kind = 'StatedBalanceCorrection'
  AND NOT EXISTS (SELECT 1 FROM operations.operations o WHERE o.id = t.id);

DELETE FROM operations.transactions t
WHERE t.kind = 'StatedBalanceCorrection'
  AND NOT EXISTS (SELECT 1 FROM operations.operations o WHERE o.id = t.id);

-- ---- 1. Повтор переноса (ON CONFLICT DO NOTHING) ----
-- BEGIN backfill (копия OperationsUnifiedTransactionsBackfill.Sql)
DROP TABLE IF EXISTS pg_temp.issue46_type_behavior;
CREATE TEMP TABLE issue46_type_behavior (id uuid PRIMARY KEY, code text NOT NULL);
DO $$
BEGIN
    IF to_regclass('reference_data.operation_types') IS NULL THEN
        RETURN;
    END IF;

    IF EXISTS (SELECT 1 FROM information_schema.columns
               WHERE table_schema = 'reference_data' AND table_name = 'operation_types' AND column_name = 'behavior_kind') THEN
        EXECUTE 'INSERT INTO issue46_type_behavior (id, code)
                 SELECT id, behavior_kind FROM reference_data.operation_types WHERE behavior_kind IS NOT NULL
                 ON CONFLICT (id) DO NOTHING';
    END IF;

    IF to_regclass('reference_data.operation_behavior_kinds') IS NOT NULL
       AND EXISTS (SELECT 1 FROM information_schema.columns
                   WHERE table_schema = 'reference_data' AND table_name = 'operation_types' AND column_name = 'behavior_kind_id') THEN
        EXECUTE 'INSERT INTO issue46_type_behavior (id, code)
                 SELECT ot.id, CASE bk.code WHEN ''Adjustment'' THEN ''DeltaAdjustment'' ELSE bk.code END
                 FROM reference_data.operation_types ot
                 JOIN reference_data.operation_behavior_kinds bk ON bk.id = ot.behavior_kind_id
                 ON CONFLICT (id) DO NOTHING';
    END IF;
END $$;

INSERT INTO operations.transactions
    (id, kind, operation_type_id, amount, currency_id, stated_balance_amount, operation_date, created_at, updated_at, deleted_at)
SELECT o.id, 
CASE
    WHEN o.is_correction THEN 'StatedBalanceCorrection'
    WHEN o.adjustment_mode IS NOT NULL THEN 'DeltaAdjustment'
    WHEN tb.code IN ('Income', 'Expense', 'DeltaAdjustment') THEN tb.code
    WHEN o.applied_delta_amount < 0
         OR EXISTS (SELECT 1 FROM operations.operation_spill_parts sp WHERE sp.operation_id = o.id) THEN 'Expense'
    ELSE 'Income'
END,
       CASE WHEN o.is_correction THEN NULL ELSE o.operation_type_id END,
       o.amount, o.currency_id, o.stated_balance_amount, o.operation_date, o.created_at, o.updated_at, o.deleted_at
FROM operations.operations o
LEFT JOIN issue46_type_behavior tb ON tb.id = o.operation_type_id
WHERE o.transfer_id IS NULL
ON CONFLICT (id) DO NOTHING;

INSERT INTO operations.postings
    (id, transaction_id, role, wallet_id, account_id, currency_id, amount, position, covered_amount, rate, is_manual_rate,
     operation_date, transaction_kind)
SELECT o.id, o.id, 'Main', o.wallet_id, o.account_id, o.currency_id, o.applied_delta_amount, 0, NULL, NULL, false,
       t.operation_date, t.kind
FROM operations.operations o
JOIN operations.transactions t ON t.id = o.id
WHERE o.transfer_id IS NULL
ON CONFLICT (id) DO NOTHING;

INSERT INTO operations.postings
    (id, transaction_id, role, wallet_id, account_id, currency_id, amount, position, covered_amount, rate, is_manual_rate,
     operation_date, transaction_kind)
SELECT sp.id, o.id, 'Spill', o.wallet_id, sp.account_id, sp.currency_id, sp.amount, sp.position + 1, sp.covered_amount,
       sp.rate, sp.is_manual_rate, t.operation_date, t.kind
FROM operations.operation_spill_parts sp
JOIN operations.operations o ON o.id = sp.operation_id
JOIN operations.transactions t ON t.id = o.id
WHERE o.transfer_id IS NULL
ON CONFLICT (id) DO NOTHING;

INSERT INTO operations.transactions
    (id, kind, operation_type_id, amount, currency_id, stated_balance_amount, operation_date, created_at, updated_at, deleted_at)
SELECT tr.id, 'Transfer', NULL, tr.amount, tr.currency_id, NULL, tr.transfer_date, tr.created_at,
       GREATEST(tr.created_at, so.updated_at, tg.updated_at), tr.deleted_at
FROM operations.transfers tr
JOIN operations.operations so ON so.id = tr.source_operation_id
JOIN operations.operations tg ON tg.id = tr.target_operation_id
ON CONFLICT (id) DO NOTHING;

INSERT INTO operations.postings
    (id, transaction_id, role, wallet_id, account_id, currency_id, amount, position, covered_amount, rate, is_manual_rate,
     operation_date, transaction_kind)
SELECT so.id, tr.id, 'TransferSource', so.wallet_id, so.account_id, so.currency_id, so.applied_delta_amount, 0, NULL, NULL,
       false, tr.transfer_date, 'Transfer'
FROM operations.transfers tr
JOIN operations.operations so ON so.id = tr.source_operation_id
JOIN operations.transactions t ON t.id = tr.id AND t.kind = 'Transfer'
ON CONFLICT (id) DO NOTHING;

INSERT INTO operations.postings
    (id, transaction_id, role, wallet_id, account_id, currency_id, amount, position, covered_amount, rate, is_manual_rate,
     operation_date, transaction_kind)
SELECT tg.id, tr.id, 'TransferTarget', tg.wallet_id, tg.account_id, tg.currency_id, tg.applied_delta_amount, 1, NULL,
       tr.target_amount / tr.amount, false, tr.transfer_date, 'Transfer'
FROM operations.transfers tr
JOIN operations.operations tg ON tg.id = tr.target_operation_id
JOIN operations.transactions t ON t.id = tr.id AND t.kind = 'Transfer'
ON CONFLICT (id) DO NOTHING;

DROP TABLE IF EXISTS pg_temp.issue46_type_behavior;
-- END backfill

-- ---- 3. Удаление/восстановление переводов ----
UPDATE operations.transactions t
SET deleted_at = tr.deleted_at,
    updated_at = GREATEST(t.updated_at, so.updated_at, tg.updated_at)
FROM operations.transfers tr
JOIN operations.operations so ON so.id = tr.source_operation_id
JOIN operations.operations tg ON tg.id = tr.target_operation_id
WHERE t.id = tr.id AND t.kind = 'Transfer' AND t.deleted_at IS DISTINCT FROM tr.deleted_at;

-- ---- 5. Funds: валюта ручного курса расходов фонда, записанных старой версией ----
-- Старая версия пишет currency_id и manual_rate, но не manual_rate_currency_id; миграция NaturalKeysAndFactsOnly
-- заполнила его однократно. Без повтора новая версия не увидит ручной курс такого расхода (FundSpending.ManualRateFor).
UPDATE funds.fund_spendings
SET manual_rate_currency_id = currency_id
WHERE manual_rate IS NOT NULL AND manual_rate_currency_id IS NULL AND currency_id IS NOT NULL;

COMMIT;
