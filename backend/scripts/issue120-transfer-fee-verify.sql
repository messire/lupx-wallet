-- Issue #120 (ADR-0012 §3, ADR-0014 §3, docs/PROGRESS.md «Issue #120»): проверка миграции AddTransferFee (Operations) —
-- комиссия перевода добавлена тремя nullable-колонками operations.transactions; существующие переводы не меняются.
-- Конвенция (решение владельца 2026-12-16): amount = списание G = N + F, комиссия F — сверх суммы перевода N.
--
-- Когда: на копии production (ADR-0016, POST /api/v1/maintenance/prod-copy) до выкладки #120 и после миграции на той же
-- копии; затем на production после выкладки. Скрипт работает и до, и после миграции: проверки колонок комиссии
-- выполняются, только если колонки уже есть.
--
-- Запуск (только чтение данных; создаётся лишь временная таблица сессии):
--   psql "$DATABASE_URL" -v ON_ERROR_STOP=1 -f backend/scripts/issue120-transfer-fee-verify.sql
--
-- Первый результат — нарушения C1–C5: ожидается 0 строк. Каждая строка: код проверки, id транзакции, описание.
--   C1 у перевода не ровно две проводки (TransferSource < 0 и TransferTarget > 0) на разных счетах;
--   C2 списание (amount = G) не совпадает с проводкой источника (amount = −TransferSource);
--   C3 перевод в одной валюте: зачисление ≠ сумме перевода N = списание − комиссия (без комиссии — ≠ списанию, Q10);
--   C4 комиссия у транзакции не вида Transfer или неполная тройка fee_mode/fee_value/fee_amount (дублирует CHECK);
--   C5 комиссия не согласована: F ≤ 0, F ≥ G, Fixed с F ≠ value, Percent с F ≠ N × value / 100 (N = G − F) или value ≥ 100.
-- Второй результат — сводка (не ошибки): число переводов, удалённых, с комиссией (сразу после миграции — 0), Σ amount и
-- Σ проводок по ролям. Сравните сводку до и после миграции: числа и суммы должны совпасть (миграция не пишет данные).

DROP TABLE IF EXISTS pg_temp.issue120_verify;
CREATE TEMP TABLE issue120_verify (check_id text NOT NULL, subject_id uuid, details text NOT NULL);

-- ---- C1. Две проводки перевода ----

INSERT INTO issue120_verify
SELECT 'C1', t.id, format('проводок источника %s, получателя %s, счетов %s', s.n_source, s.n_target, s.n_accounts)
FROM operations.transactions t
JOIN LATERAL (
    SELECT count(*) FILTER (WHERE p.role = 'TransferSource' AND p.amount < 0) AS n_source,
           count(*) FILTER (WHERE p.role = 'TransferTarget' AND p.amount > 0) AS n_target,
           count(DISTINCT p.account_id) AS n_accounts,
           count(*) AS n_all
    FROM operations.postings p WHERE p.transaction_id = t.id) s ON true
WHERE t.kind = 'Transfer' AND (s.n_source <> 1 OR s.n_target <> 1 OR s.n_accounts <> 2 OR s.n_all <> 2);

-- ---- C2. amount (G) = списание с источника ----

INSERT INTO issue120_verify
SELECT 'C2', t.id, format('amount %s, проводка источника %s', t.amount, p.amount)
FROM operations.transactions t
JOIN operations.postings p ON p.transaction_id = t.id AND p.role = 'TransferSource'
WHERE t.kind = 'Transfer' AND p.amount <> -t.amount;

-- ---- C3–C5 (колонки комиссии есть только после миграции) ----

DO $$
DECLARE
    has_fee boolean := EXISTS (
        SELECT 1 FROM information_schema.columns
        WHERE table_schema = 'operations' AND table_name = 'transactions' AND column_name = 'fee_amount');
    fee_amount_expr text := CASE WHEN has_fee THEN 'coalesce(t.fee_amount, 0)' ELSE '0' END;
BEGIN
    EXECUTE format($sql$
        INSERT INTO pg_temp.issue120_verify
        SELECT 'C3', t.id, format('одна валюта: списано %%s, комиссия %%s, зачислено %%s', t.amount, %1$s, target.amount)
        FROM operations.transactions t
        JOIN operations.postings source ON source.transaction_id = t.id AND source.role = 'TransferSource'
        JOIN operations.postings target ON target.transaction_id = t.id AND target.role = 'TransferTarget'
        WHERE t.kind = 'Transfer' AND source.currency_id = target.currency_id AND target.amount <> t.amount - %1$s
        $sql$, fee_amount_expr);

    IF has_fee THEN
        INSERT INTO pg_temp.issue120_verify
        SELECT 'C4', t.id, format('вид %s, fee_mode %s, fee_value %s, fee_amount %s', t.kind, t.fee_mode, t.fee_value, t.fee_amount)
        FROM operations.transactions t
        WHERE (t.fee_mode IS NOT NULL OR t.fee_value IS NOT NULL OR t.fee_amount IS NOT NULL)
          AND (t.kind <> 'Transfer' OR t.fee_mode IS NULL OR t.fee_value IS NULL OR t.fee_amount IS NULL);

        INSERT INTO pg_temp.issue120_verify
        SELECT 'C5', t.id, format('%s %s: F %s при G %s', t.fee_mode, t.fee_value, t.fee_amount, t.amount)
        FROM operations.transactions t
        WHERE t.fee_mode IS NOT NULL
          AND (t.fee_amount <= 0 OR t.fee_amount >= t.amount OR t.fee_value <= 0
               OR t.fee_mode NOT IN ('Fixed', 'Percent')
               OR (t.fee_mode = 'Fixed' AND t.fee_amount <> t.fee_value)
               OR (t.fee_mode = 'Percent' AND (t.fee_value >= 100 OR t.fee_amount * 100 <> (t.amount - t.fee_amount) * t.fee_value)));
    END IF;
END $$;

SELECT check_id, subject_id, details FROM pg_temp.issue120_verify ORDER BY check_id, subject_id;

-- ---- Сводка ----

DO $$
BEGIN
    CREATE OR REPLACE TEMP VIEW issue120_fee_count AS SELECT 0::bigint AS n;
    IF EXISTS (SELECT 1 FROM information_schema.columns
               WHERE table_schema = 'operations' AND table_name = 'transactions' AND column_name = 'fee_mode') THEN
        EXECUTE 'CREATE OR REPLACE TEMP VIEW issue120_fee_count AS
                 SELECT count(*)::bigint AS n FROM operations.transactions WHERE fee_mode IS NOT NULL';
    END IF;
END $$;

SELECT (SELECT count(*) FROM operations.transactions WHERE kind = 'Transfer') AS transfers,
       (SELECT count(*) FROM operations.transactions WHERE kind = 'Transfer' AND deleted_at IS NOT NULL) AS deleted_transfers,
       (SELECT n FROM pg_temp.issue120_fee_count) AS transfers_with_fee,
       (SELECT coalesce(sum(amount), 0) FROM operations.transactions WHERE kind = 'Transfer') AS sum_amount,
       (SELECT coalesce(sum(amount), 0) FROM operations.postings WHERE role = 'TransferSource') AS sum_source_postings,
       (SELECT coalesce(sum(amount), 0) FROM operations.postings WHERE role = 'TransferTarget') AS sum_target_postings,
       (SELECT count(*) FROM operations.postings WHERE role = 'TransferTarget' AND is_manual_rate) AS manual_rate_transfers;

DROP VIEW IF EXISTS pg_temp.issue120_fee_count;
