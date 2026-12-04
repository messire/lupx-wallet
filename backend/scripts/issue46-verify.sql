-- Issue #46 (ADR-0014, docs/PROGRESS.md П46.4): сверка переноса операций в единую транзакцию с проводками.
--
-- Когда: сразу после миграции UnifiedTransactions и backend/scripts/issue46-catchup.sql (старый контейнер остановлен,
-- новой версией ещё не пользовались), а также перед contract-миграцией, удаляющей старые таблицы. После того как новая
-- версия начала писать, проверки V1/V2 (покрытие и количество) показывают её новые строки — это ожидаемо.
--
-- Запуск (только чтение данных; создаётся лишь временная таблица сессии):
--   psql "$DATABASE_URL" -v ON_ERROR_STOP=1 -f backend/scripts/issue46-verify.sql
--
-- Первый результат — нарушения V1–V7, V9, V10: ожидается 0 строк. Каждая строка: код проверки, id записи, описание.
-- Дальше — информационные результаты (не ошибки): разбивка по видам (V2), отличия в поведении ссылок (V8), записи аудита
-- по id ног и переводов. Проверки таблиц других модулей выполняются, только если таблица/колонка существует.

DROP TABLE IF EXISTS pg_temp.issue46_verify;
CREATE TEMP TABLE issue46_verify (check_id text NOT NULL, subject_id uuid, details text NOT NULL);

-- ---- V1. Покрытие id ----

INSERT INTO issue46_verify
SELECT 'V1', o.id, 'операция без транзакции с тем же id'
FROM operations.operations o
WHERE o.transfer_id IS NULL AND NOT EXISTS (SELECT 1 FROM operations.transactions t WHERE t.id = o.id);

INSERT INTO issue46_verify
SELECT 'V1', o.id, 'операция (или нога перевода) без проводки с тем же id'
FROM operations.operations o
WHERE NOT EXISTS (SELECT 1 FROM operations.postings p WHERE p.id = o.id);

INSERT INTO issue46_verify
SELECT 'V1', sp.id, 'часть списания без проводки Spill с тем же id'
FROM operations.operation_spill_parts sp
WHERE NOT EXISTS (SELECT 1 FROM operations.postings p WHERE p.id = sp.id AND p.role = 'Spill');

INSERT INTO issue46_verify
SELECT 'V1', tr.id, 'перевод без транзакции Transfer с тем же id'
FROM operations.transfers tr
WHERE NOT EXISTS (SELECT 1 FROM operations.transactions t WHERE t.id = tr.id AND t.kind = 'Transfer');

INSERT INTO issue46_verify
SELECT 'V1', t.id, 'лишняя транзакция: нет ни операции, ни перевода с этим id'
FROM operations.transactions t
WHERE NOT EXISTS (SELECT 1 FROM operations.operations o WHERE o.id = t.id AND o.transfer_id IS NULL)
  AND NOT EXISTS (SELECT 1 FROM operations.transfers tr WHERE tr.id = t.id);

INSERT INTO issue46_verify
SELECT 'V1', p.id, 'лишняя проводка: нет ни операции, ни части списания с этим id'
FROM operations.postings p
WHERE NOT EXISTS (SELECT 1 FROM operations.operations o WHERE o.id = p.id)
  AND NOT EXISTS (SELECT 1 FROM operations.operation_spill_parts sp WHERE sp.id = p.id);

INSERT INTO issue46_verify
SELECT 'V1', tr.id, 'id перевода совпадает с id операции'
FROM operations.transfers tr
WHERE EXISTS (SELECT 1 FROM operations.operations o WHERE o.id = tr.id);

-- ---- V2. Количество ----

INSERT INTO issue46_verify
SELECT 'V2', NULL, format('проводок %s, а операций + частей списания %s', p.n, o.n + sp.n)
FROM (SELECT count(*) AS n FROM operations.postings) p,
     (SELECT count(*) AS n FROM operations.operations) o,
     (SELECT count(*) AS n FROM operations.operation_spill_parts) sp
WHERE p.n <> o.n + sp.n;

INSERT INTO issue46_verify
SELECT 'V2', NULL, format('транзакций %s, а обычных операций + переводов %s', t.n, o.n + tr.n)
FROM (SELECT count(*) AS n FROM operations.transactions) t,
     (SELECT count(*) AS n FROM operations.operations WHERE transfer_id IS NULL) o,
     (SELECT count(*) AS n FROM operations.transfers) tr
WHERE t.n <> o.n + tr.n;

-- ---- V3. Суммы по счетам: старый журнал = проводки = текущий − начальный баланс ----

INSERT INTO issue46_verify
SELECT 'V3', j.account_id,
       format('счёт: текущий − начальный = %s, старый журнал = %s, проводки = %s', j.stored, j.old_journal, j.postings)
FROM (
    SELECT a.id AS account_id,
           a.current_balance_amount - a.initial_balance_amount AS stored,
           COALESCE((SELECT sum(o.applied_delta_amount) FROM operations.operations o
                     WHERE o.account_id = a.id AND o.deleted_at IS NULL), 0)
           + COALESCE((SELECT sum(sp.amount) FROM operations.operation_spill_parts sp
                       JOIN operations.operations o ON o.id = sp.operation_id
                       WHERE sp.account_id = a.id AND o.deleted_at IS NULL), 0) AS old_journal,
           COALESCE((SELECT sum(p.amount) FROM operations.postings p
                     JOIN operations.transactions t ON t.id = p.transaction_id
                     WHERE p.account_id = a.id AND t.deleted_at IS NULL), 0) AS postings
    FROM wallets.accounts a
) j
WHERE j.stored <> j.postings OR j.old_journal <> j.postings;

-- ---- V4. Состояние удаления ----

INSERT INTO issue46_verify
SELECT 'V4', o.id, 'deleted_at транзакции не совпадает с операцией'
FROM operations.operations o
JOIN operations.transactions t ON t.id = o.id
WHERE o.transfer_id IS NULL AND t.deleted_at IS DISTINCT FROM o.deleted_at;

INSERT INTO issue46_verify
SELECT 'V4', tr.id, 'deleted_at транзакции перевода не совпадает с переводом или его ногами'
FROM operations.transfers tr
JOIN operations.transactions t ON t.id = tr.id
JOIN operations.operations so ON so.id = tr.source_operation_id
JOIN operations.operations tg ON tg.id = tr.target_operation_id
WHERE t.deleted_at IS DISTINCT FROM tr.deleted_at
   OR so.deleted_at IS DISTINCT FROM tr.deleted_at
   OR tg.deleted_at IS DISTINCT FROM tr.deleted_at;

INSERT INTO issue46_verify
SELECT 'V4', t.id, 'корректирующая сумма удалена'
FROM operations.transactions t
WHERE t.kind = 'StatedBalanceCorrection' AND t.deleted_at IS NOT NULL;

-- ---- V5. Переводы ----

INSERT INTO issue46_verify
SELECT 'V5', tr.id, 'нога-источник: сумма не равна −amount или счёт не source_account_id'
FROM operations.transfers tr
JOIN operations.operations so ON so.id = tr.source_operation_id
WHERE so.applied_delta_amount <> -tr.amount OR so.account_id IS DISTINCT FROM tr.source_account_id;

INSERT INTO issue46_verify
SELECT 'V5', tr.id, 'нога-получатель: сумма не равна target_amount или счёт не target_account_id'
FROM operations.transfers tr
JOIN operations.operations tg ON tg.id = tr.target_operation_id
WHERE tg.applied_delta_amount <> tr.target_amount OR tg.account_id IS DISTINCT FROM tr.target_account_id;

INSERT INTO issue46_verify
SELECT 'V5', t.id, 'у перевода не ровно две проводки TransferSource и TransferTarget'
FROM operations.transactions t
WHERE t.kind = 'Transfer'
  AND ((SELECT count(*) FROM operations.postings p WHERE p.transaction_id = t.id) <> 2
       OR (SELECT count(*) FROM operations.postings p WHERE p.transaction_id = t.id AND p.role = 'TransferSource') <> 1
       OR (SELECT count(*) FROM operations.postings p WHERE p.transaction_id = t.id AND p.role = 'TransferTarget') <> 1);

-- ---- V6. Виды и инварианты ----

INSERT INTO issue46_verify
SELECT 'V6', o.id, format('adjustment_mode %s, а вид транзакции %s', COALESCE(o.adjustment_mode, 'NULL'), t.kind)
FROM operations.operations o
JOIN operations.transactions t ON t.id = o.id
WHERE o.transfer_id IS NULL AND ((o.adjustment_mode IS NOT NULL) <> (t.kind = 'DeltaAdjustment'));

INSERT INTO issue46_verify
SELECT 'V6', t.id, 'у расхода −Main + Σ covered ≠ amount'
FROM operations.transactions t
WHERE t.kind = 'Expense'
  AND -(SELECT COALESCE(sum(p.amount), 0) FROM operations.postings p WHERE p.transaction_id = t.id AND p.role = 'Main')
      + (SELECT COALESCE(sum(p.covered_amount), 0) FROM operations.postings p WHERE p.transaction_id = t.id AND p.role = 'Spill')
      <> t.amount;

INSERT INTO issue46_verify
SELECT 'V6', t.id, format('у вида %s должна быть одна проводка Main = amount', t.kind)
FROM operations.transactions t
WHERE t.kind IN ('Income', 'DeltaAdjustment', 'StatedBalanceCorrection')
  AND ((SELECT count(*) FROM operations.postings p WHERE p.transaction_id = t.id) <> 1
       OR NOT EXISTS (SELECT 1 FROM operations.postings p
                      WHERE p.transaction_id = t.id AND p.role = 'Main' AND p.amount = t.amount));

INSERT INTO issue46_verify
SELECT 'V6', min(p.account_id::text)::uuid, format('несколько заявленных балансов счёта на %s', p.operation_date)
FROM operations.postings p
WHERE p.transaction_kind = 'StatedBalanceCorrection' AND p.role = 'Main'
GROUP BY p.account_id, p.operation_date
HAVING count(*) > 1;

DO $$
BEGIN
    -- Вид против поведения типа: через новую колонку behavior_kind (ReferenceData, issue #46) или старый справочник.
    IF EXISTS (SELECT 1 FROM information_schema.columns
               WHERE table_schema = 'reference_data' AND table_name = 'operation_types' AND column_name = 'behavior_kind') THEN
        EXECUTE $q$
            INSERT INTO issue46_verify
            SELECT 'V6', t.id, format('вид %s не совпадает с поведением типа %s', t.kind, ot.behavior_kind)
            FROM operations.transactions t
            JOIN operations.operations o ON o.id = t.id
            JOIN reference_data.operation_types ot ON ot.id = t.operation_type_id
            WHERE t.kind IN ('Income', 'Expense', 'DeltaAdjustment') AND o.adjustment_mode IS NULL
              AND ot.behavior_kind <> t.kind$q$;
    ELSIF to_regclass('reference_data.operation_behavior_kinds') IS NOT NULL THEN
        EXECUTE $q$
            INSERT INTO issue46_verify
            SELECT 'V6', t.id, format('вид %s не совпадает с поведением типа %s', t.kind, bk.code)
            FROM operations.transactions t
            JOIN operations.operations o ON o.id = t.id
            JOIN reference_data.operation_types ot ON ot.id = t.operation_type_id
            JOIN reference_data.operation_behavior_kinds bk ON bk.id = ot.behavior_kind_id
            WHERE t.kind IN ('Income', 'Expense', 'DeltaAdjustment') AND o.adjustment_mode IS NULL
              AND CASE bk.code WHEN 'Adjustment' THEN 'DeltaAdjustment' ELSE bk.code END <> t.kind$q$;
    END IF;

    -- ---- V7. Межмодульные ссылки на транзакции ----
    IF to_regclass('funds.fund_spendings') IS NOT NULL THEN
        EXECUTE $q$INSERT INTO issue46_verify
            SELECT 'V7', x.operation_id, 'funds.fund_spendings ссылается на несуществующую транзакцию'
            FROM funds.fund_spendings x
            WHERE NOT EXISTS (SELECT 1 FROM operations.transactions t WHERE t.id = x.operation_id)$q$;
    END IF;
    IF to_regclass('funds.fund_linked_releases') IS NOT NULL THEN
        EXECUTE $q$INSERT INTO issue46_verify
            SELECT 'V7', x.operation_id, 'funds.fund_linked_releases ссылается на несуществующую транзакцию'
            FROM funds.fund_linked_releases x
            WHERE NOT EXISTS (SELECT 1 FROM operations.transactions t WHERE t.id = x.operation_id)$q$;
    END IF;
    IF to_regclass('debts.loan_payments') IS NOT NULL THEN
        EXECUTE $q$INSERT INTO issue46_verify
            SELECT 'V7', x.operation_id, 'debts.loan_payments ссылается на несуществующую транзакцию'
            FROM debts.loan_payments x
            WHERE NOT EXISTS (SELECT 1 FROM operations.transactions t WHERE t.id = x.operation_id)$q$;
    END IF;
    IF to_regclass('debts.debt_repayments') IS NOT NULL THEN
        EXECUTE $q$INSERT INTO issue46_verify
            SELECT 'V7', x.operation_id, 'debts.debt_repayments ссылается на несуществующую транзакцию'
            FROM debts.debt_repayments x
            WHERE NOT EXISTS (SELECT 1 FROM operations.transactions t WHERE t.id = x.operation_id)$q$;
    END IF;
    IF to_regclass('planning.occurrence_executions') IS NOT NULL THEN
        EXECUTE $q$INSERT INTO issue46_verify
            SELECT 'V7', x.operation_id, 'planning.occurrence_executions ссылается на несуществующую транзакцию'
            FROM planning.occurrence_executions x
            WHERE NOT EXISTS (SELECT 1 FROM operations.transactions t WHERE t.id = x.operation_id)$q$;
    END IF;

    -- ---- V9. Справочники и ключи ----
    IF EXISTS (SELECT 1 FROM information_schema.columns
               WHERE table_schema = 'reference_data' AND table_name = 'operation_types' AND column_name = 'behavior_kind') THEN
        EXECUTE $q$INSERT INTO issue46_verify
            SELECT 'V9', ot.id, 'тип операции без behavior_kind'
            FROM reference_data.operation_types ot WHERE ot.behavior_kind IS NULL$q$;
    END IF;
    IF to_regclass('debts.loan_schedule_items') IS NOT NULL THEN
        EXECUTE $q$INSERT INTO issue46_verify
            SELECT 'V9', x.loan_id, format('дубль позиции графика %s', x.position)
            FROM debts.loan_schedule_items x GROUP BY x.loan_id, x.position HAVING count(*) > 1$q$;
    END IF;
    IF to_regclass('funds.fund_allocations') IS NOT NULL THEN
        EXECUTE $q$INSERT INTO issue46_verify
            SELECT 'V9', x.fund_id, format('дубль резерва фонда на счёте %s', x.account_id)
            FROM funds.fund_allocations x GROUP BY x.fund_id, x.account_id HAVING count(*) > 1$q$;
    END IF;
    IF to_regclass('funds.fund_linked_releases') IS NOT NULL THEN
        EXECUTE $q$INSERT INTO issue46_verify
            SELECT 'V9', x.fund_id, format('дубль снятия резерва: операция %s, счёт %s', x.operation_id, x.account_id)
            FROM funds.fund_linked_releases x GROUP BY x.fund_id, x.operation_id, x.account_id HAVING count(*) > 1$q$;
    END IF;

    -- ---- V10. Слепки балансов счетов ----
    IF EXISTS (SELECT 1 FROM information_schema.columns
               WHERE table_schema = 'balance_history' AND table_name = 'balance_snapshots' AND column_name = 'account_id') THEN
        EXECUTE $q$INSERT INTO issue46_verify
            SELECT 'V10', s.account_id,
                   format('слепок на %s: %s, а начальный баланс + проводки = %s', s.snapshot_date, s.balance_amount, s.expected)
            FROM (
                SELECT bs.account_id, bs.snapshot_date, bs.balance_amount,
                       a.initial_balance_amount
                       + COALESCE((SELECT sum(p.amount) FROM operations.postings p
                                   JOIN operations.transactions t ON t.id = p.transaction_id
                                   WHERE p.account_id = bs.account_id AND t.deleted_at IS NULL
                                     AND p.operation_date <= bs.snapshot_date), 0) AS expected
                FROM balance_history.balance_snapshots bs
                JOIN wallets.accounts a ON a.id = bs.account_id
            ) s
            WHERE s.balance_amount <> s.expected$q$;
    END IF;
END $$;

-- Результат 1: нарушения (ожидается 0 строк).
SELECT check_id, subject_id, details FROM issue46_verify ORDER BY check_id, subject_id;

-- Результат 2 (информационно, V2): разбивка транзакций и проводок по видам.
SELECT t.kind, count(DISTINCT t.id) AS transactions, count(p.id) AS postings,
       count(DISTINCT t.id) FILTER (WHERE t.deleted_at IS NOT NULL) AS deleted
FROM operations.transactions t
LEFT JOIN operations.postings p ON p.transaction_id = t.id
GROUP BY t.kind
ORDER BY t.kind;

-- Результат 3 (информационно, V8): ссылки, которые раньше считались по знаку, а теперь — по виду транзакции.
DROP TABLE IF EXISTS pg_temp.issue46_behavior_changes;
CREATE TEMP TABLE issue46_behavior_changes (source text NOT NULL, operation_id uuid NOT NULL, kind text, expected text NOT NULL);
DO $$
BEGIN
    IF to_regclass('funds.fund_spendings') IS NOT NULL THEN
        EXECUTE $q$INSERT INTO issue46_behavior_changes
            SELECT 'funds.fund_spendings', x.operation_id, t.kind, 'Expense'
            FROM funds.fund_spendings x JOIN operations.transactions t ON t.id = x.operation_id
            WHERE t.kind <> 'Expense'$q$;
    END IF;
    IF to_regclass('debts.loan_payments') IS NOT NULL THEN
        EXECUTE $q$INSERT INTO issue46_behavior_changes
            SELECT 'debts.loan_payments', x.operation_id, t.kind, 'Expense'
            FROM debts.loan_payments x JOIN operations.transactions t ON t.id = x.operation_id
            WHERE t.kind <> 'Expense'$q$;
    END IF;
    IF to_regclass('planning.occurrence_executions') IS NOT NULL AND to_regclass('planning.planned_transactions') IS NOT NULL THEN
        EXECUTE $q$INSERT INTO issue46_behavior_changes
            SELECT 'planning.occurrence_executions', x.operation_id, t.kind, pt.direction
            FROM planning.occurrence_executions x
            JOIN planning.planned_transactions pt ON pt.id = x.planned_transaction_id
            JOIN operations.transactions t ON t.id = x.operation_id
            WHERE t.kind <> pt.direction$q$;
    END IF;
END $$;
SELECT source, operation_id, kind, expected FROM issue46_behavior_changes ORDER BY source, operation_id;

-- Результат 4 (информационно): записи аудита по id бывших ног (Operation) и по id переводов (Transfer) — не меняются.
SELECT 'Operation (нога перевода)' AS entity, count(*) AS audit_entries
FROM audit.audit_entries e
WHERE e.entity_type = 'Operation'
  AND e.entity_id IN (SELECT source_operation_id FROM operations.transfers UNION SELECT target_operation_id FROM operations.transfers)
UNION ALL
SELECT 'Transfer', count(*)
FROM audit.audit_entries e
WHERE e.entity_type = 'Transfer' AND e.entity_id IN (SELECT id FROM operations.transfers);
