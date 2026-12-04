-- Issue #46 (единые операции), чек-лист релиза: сверка балансов счетов с журналом проводок после деплоя.
-- Заменяет backend/scripts/stage2-reconcile-account-balances.sql, который читает старые таблицы
-- operations.operations / operation_spill_parts (после #46 они не обновляются приложением).
--
-- Инвариант (ADR-0013 §5, ADR-0014): текущий баланс счёта = начальный баланс
--   + Σ amount проводок (operations.postings) этого счёта, чья операция (operations.transactions) не удалена.
--   Проводки — это основная сумма обычной операции, части списания, обе стороны перевода и корректирующие суммы.
--
-- Запуск (только чтение), после issue46-catchup.sql и issue46-verify.sql:
--   psql "$DATABASE_URL" -v ON_ERROR_STOP=1 -f backend/scripts/issue46-reconcile-account-balances.sql
-- Ожидаемый результат — 0 строк. Каждая строка — счёт, баланс которого расходится с журналом.

WITH journal AS (
    SELECT a.id AS account_id,
           a.wallet_id,
           a.currency_id,
           a.current_balance_amount AS stored_balance,
           a.initial_balance_amount
             + COALESCE((SELECT sum(p.amount)
                         FROM operations.postings p
                         JOIN operations.transactions t ON t.id = p.transaction_id
                         WHERE p.account_id = a.id AND t.deleted_at IS NULL), 0) AS journal_balance
    FROM wallets.accounts a
)
SELECT account_id,
       wallet_id,
       currency_id,
       stored_balance,
       journal_balance,
       stored_balance - journal_balance AS difference
FROM journal
WHERE stored_balance <> journal_balance
ORDER BY wallet_id, account_id;

-- Если строки нашлись: журнал — источник истины. Разобрать каждый случай (журнал аудита, время запроса относительно
-- деплоя, не перенесённые catchup-скриптом правки старой версии); только после этого, по согласованию с владельцем,
-- выровнять баланс счёта по журналу в одной транзакции (тот же CTE journal, UPDATE wallets.accounts ...).
