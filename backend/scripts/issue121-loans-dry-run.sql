-- Issue #121 (ADR-0026 §7, docs/PROGRESS.md «Issue #121»): dry-run — как существующие кредиты попадут в новую модель
-- «итог = Σ графика». Схемной миграции и изменения данных нет: модель выводит legacy-признак из уже хранимых данных.
--
-- Когда: на копии production (ADR-0016, POST /api/v1/maintenance/prod-copy) до выкладки #121 — результат показывается
-- владельцу. Скрипт только читает данные (создаются лишь временные таблицы сессии) и работает до и после выкладки.
--
-- Запуск:
--   psql "$DATABASE_URL" -v ON_ERROR_STOP=1 -f backend/scripts/issue121-loans-dry-run.sql
--
-- Учтённый платёж — то же правило, что PaymentFacts.IsCounted: связанная операция существует, не удалена, вид Expense и
-- валюта = валюта кредита. Статус — то же правило, что Loan.Status: Cancelled (cancelled_at), иначе Repaid при
-- итог − учтённое − Σ исполненных строк ≤ 0, иначе Active. До выкладки исполненных строк нет (колонки is_executed нет —
-- Σ = 0, это прежнее правило); после выкладки они вычитаются так же, как в API (ADR-0026 §10, ревью #121 N2).
--
-- Классы (loan_class):
--   Consistent             — Σ графика = amount_to_repay, график непуст: сразу новая модель, ни одно число не меняется;
--   LegacyScheduleBelow    — Σ < amount_to_repay: остаётся с прежним итогом/остатком до явного согласования;
--   LegacyScheduleAbove    — Σ > amount_to_repay: то же (строки сверх итога — OverLimit по ADR-0017 §6, только legacy);
--   LegacyEmptySchedule    — график пуст: «Заполнить график» новым способом (FIFO учтённых платежей в preview).
-- Дополнительно — статус (Active/Repaid/Cancelled), учтённые и неучтённые (удалённые/в другой валюте/не расход) платежи.
-- Погашенные и отменённые legacy остаются только для чтения (запись графика — 409).
--
-- Результаты (по порядку):
--   (а) кредиты: итог, Σ графика, число строк, учтённые платежи, Σ исполненных строк, остаток, неучтённые связи, статус, класс;
--   (б) итоговые счётчики по (класс, статус);
--   (в) миграция LoanScheduleItemExecuted (ADR-0026 §10, решение владельца 2026-12-16): есть ли колонка
--       debts.loan_schedule_items.is_executed и сколько строк исполнено. До выкладки колонки нет (has_column = false); сразу
--       после миграции у всех существующих строк false (executed_items = 0) — данные и показатели не меняются. Исполненные
--       строки появляются только у кредитов, созданных после выкладки с датами платежей раньше бизнес-даты создания.

SET client_min_messages = warning;

DROP TABLE IF EXISTS pg_temp.issue121_loans;
CREATE TEMP TABLE issue121_loans AS
SELECT l.id,
       l.name,
       l.currency_id,
       l.amount_to_repay,
       l.cancelled_at,
       coalesce(s.scheduled, 0) AS scheduled_amount,
       coalesce(s.items, 0) AS schedule_items,
       coalesce(p.counted, 0) AS counted_paid,
       coalesce(p.counted_links, 0) AS counted_payments,
       coalesce(p.uncounted_links, 0) AS uncounted_payments,
       coalesce(p.deleted_links, 0) AS deleted_payments
FROM debts.loans l
LEFT JOIN (
    SELECT loan_id, sum(amount) AS scheduled, count(*) AS items
    FROM debts.loan_schedule_items
    GROUP BY loan_id
) s ON s.loan_id = l.id
LEFT JOIN (
    SELECT lp.loan_id,
           sum(t.amount) FILTER (WHERE t.deleted_at IS NULL AND t.kind = 'Expense' AND t.currency_id = ln.currency_id) AS counted,
           count(*) FILTER (WHERE t.deleted_at IS NULL AND t.kind = 'Expense' AND t.currency_id = ln.currency_id) AS counted_links,
           count(*) FILTER (WHERE t.id IS NULL OR t.deleted_at IS NOT NULL OR t.kind <> 'Expense' OR t.currency_id <> ln.currency_id)
               AS uncounted_links,
           count(*) FILTER (WHERE t.deleted_at IS NOT NULL) AS deleted_links
    FROM debts.loan_payments lp
    JOIN debts.loans ln ON ln.id = lp.loan_id
    LEFT JOIN operations.transactions t ON t.id = lp.operation_id
    GROUP BY lp.loan_id
) p ON p.loan_id = l.id;

ALTER TABLE pg_temp.issue121_loans ADD COLUMN executed_amount numeric NOT NULL DEFAULT 0,
    ADD COLUMN status text, ADD COLUMN loan_class text, ADD COLUMN old_remaining numeric;

-- Σ исполненных строк — только если колонка уже есть (скрипт работает до и после выкладки).
DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM information_schema.columns
               WHERE table_schema = 'debts' AND table_name = 'loan_schedule_items' AND column_name = 'is_executed') THEN
        EXECUTE 'UPDATE pg_temp.issue121_loans l SET executed_amount = coalesce((
                     SELECT sum(i.amount) FROM debts.loan_schedule_items i WHERE i.loan_id = l.id AND i.is_executed), 0)';
    END IF;
END $$;

UPDATE pg_temp.issue121_loans SET
    status = CASE WHEN cancelled_at IS NOT NULL THEN 'Cancelled'
                  WHEN amount_to_repay - counted_paid - executed_amount <= 0 THEN 'Repaid'
                  ELSE 'Active' END,
    loan_class = CASE WHEN schedule_items = 0 THEN 'LegacyEmptySchedule'
                      WHEN scheduled_amount = amount_to_repay THEN 'Consistent'
                      WHEN scheduled_amount < amount_to_repay THEN 'LegacyScheduleBelow'
                      ELSE 'LegacyScheduleAbove' END,
    old_remaining = greatest(0, amount_to_repay - counted_paid - executed_amount);

-- ---- (а) Кредиты ----

SELECT 'а' AS check_id, id AS loan_id, name, loan_class, status, amount_to_repay, scheduled_amount, schedule_items,
       counted_paid, executed_amount, old_remaining, counted_payments, uncounted_payments, deleted_payments
FROM pg_temp.issue121_loans
ORDER BY loan_class, status, name, id;

-- ---- (б) Итог ----

SELECT 'б' AS check_id, loan_class, status, count(*) AS loans
FROM pg_temp.issue121_loans
GROUP BY loan_class, status
ORDER BY loan_class, status;

-- ---- (в) Флаг исполненных строк (ADR-0026 §10) ----

SELECT 'в' AS check_id,
       c.has_column,
       CASE WHEN c.has_column
            THEN (xpath('/row/c/text()', query_to_xml(
                     'SELECT count(*) AS c FROM debts.loan_schedule_items WHERE is_executed', false, true, '')))[1]::text::bigint
       END AS executed_items,
       (SELECT count(*) FROM debts.loan_schedule_items) AS schedule_items
FROM (SELECT EXISTS (SELECT 1 FROM information_schema.columns
                     WHERE table_schema = 'debts' AND table_name = 'loan_schedule_items' AND column_name = 'is_executed') AS has_column) c;
