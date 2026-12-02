-- Этап 2 (счета), чек-лист релиза: сверка балансов счетов с журналом после деплоя (ревью W3, R2).
--
-- Инвариант (ADR-0013 §5): текущий баланс счёта = начальный баланс
--   + Σ applied_delta неудалённых операций счёта (обычные операции, ноги переводов, корректирующие суммы — всё это
--     строки operations.operations с account_id счёта)
--   + Σ amount частей списания (operations.operation_spill_parts, со знаком) неудалённых операций, взятых с этого счёта.
--
-- Зачем: в окне деплоя старый контейнер ещё обслуживает запросы. Правка, удаление и восстановление операции старым
-- кодом меняют только легаси-колонку wallets.wallets.current_balance_amount, а не wallets.accounts; операция,
-- вставленная старым кодом между миграциями Wallets и Operations, получает account_id = wallet_id, но её дельта
-- остаётся в легаси-колонке. Такие расхождения ошибкой не видны — их находит только эта сверка.
--
-- Запуск: после того как новый контейнер прошёл health-check и старый остановлен, только чтение:
--   psql "$DATABASE_URL" -v ON_ERROR_STOP=1 -f backend/scripts/stage2-reconcile-account-balances.sql
-- Ожидаемый результат — 0 строк. Каждая строка — счёт, баланс которого расходится с журналом.

WITH journal AS (
    SELECT a.id AS account_id,
           a.wallet_id,
           a.currency_id,
           a.current_balance_amount AS stored_balance,
           a.initial_balance_amount
             + COALESCE((SELECT sum(o.applied_delta_amount)
                         FROM operations.operations o
                         WHERE o.account_id = a.id AND o.deleted_at IS NULL), 0)
             + COALESCE((SELECT sum(p.amount)
                         FROM operations.operation_spill_parts p
                         JOIN operations.operations o ON o.id = p.operation_id
                         WHERE p.account_id = a.id AND o.deleted_at IS NULL), 0) AS journal_balance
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

-- Если строки нашлись: журнал — источник истины (слепки BalanceHistory пересчитываются из него). Разобрать каждый
-- случай (журнал аудита, время запроса относительно деплоя); только после этого, по согласованию с владельцем,
-- выровнять баланс счёта по журналу в одной транзакции, например:
--
-- BEGIN;
-- UPDATE wallets.accounts a
-- SET current_balance_amount = j.journal_balance
-- FROM (/* тот же CTE journal, что выше */) j
-- WHERE j.account_id = a.id AND a.current_balance_amount <> j.journal_balance;
-- COMMIT;
--
-- Счёт с заявленным балансом (корректирующей суммой) после выравнивания перепроверяется при следующем старте
-- приложения (StatedBalanceReconciliationHostedService).
