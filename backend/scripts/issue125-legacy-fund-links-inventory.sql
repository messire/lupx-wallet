-- Issue #125 (ADR-0027 §1, docs/PROGRESS.md «Issue #125», критик раунд 1 N5): инвентаризация legacy-связей фондов —
-- фонды, привязанные к кредиту (funds.funds.linked_loan_id), и фонды, перенесённые из долгов (funds.funds.linked_debt_id,
-- миграция MergeDebtsIntoFunds, ADR-0010 B13/B16). Отчёт для владельца: сколько таких фондов, к каким кредитам/долгам они
-- относятся и какой тип (kind) у них сейчас — чтобы решение «какой фонд — долг» принималось по данным, а не угадывалось.
--
-- Скрипт ТОЛЬКО ЧИТАЕТ данные (никаких временных таблиц, INSERT/UPDATE/DELETE) и работает до и после миграции
-- FundKindAndReserveJournal: kind читается через to_jsonb(f) ->> 'kind' — до миграции колонки нет и выводится
-- «(до миграции)». Тип фонда скрипт НЕ меняет: linked_debt_id — только подсказка («был долгом»), а решение принимает
-- владелец в UI (ADR-0027 §1: legacy-фонды остаются Unclassified до явного выбора типа).
-- Кредитор (issue #140, ADR-0026 §11): справочника debts.creditors больше нет, название читается из creditor_name кредита
-- и legacy-долга через to_jsonb(...) ->> 'creditor_name' — до миграции Debts LoanCreditorName колонки нет и выводится NULL.
--
-- Когда: на копии production (ADR-0016, POST /api/v1/maintenance/prod-copy) до и после выкладки #125.
-- Запуск:
--   psql "$DATABASE_URL" -v ON_ERROR_STOP=1 -f backend/scripts/issue125-legacy-fund-links-inventory.sql
--
-- Результаты (по порядку):
--   (а) фонды со связью с кредитом (linked_loan_id): фонд, статус, тип, кредит, кредитор, отменён ли кредит, есть ли
--       кредит вообще (висячая ссылка — loan_exists = false). Такой фонд не может стать Debt (ck_funds_kind_debt_no_loan):
--       кредит сам ведёт свой график, фонд-копилка под него — Goal или остаётся Unclassified;
--   (б) фонды с меткой linked_debt_id (перенесены из debts.debts): фонд, статус, тип, исходный долг, кредитор, отменён ли
--       долг. suggestion — подсказка владельцу: «кандидат в Debt», если тип ещё Unclassified и долг не отменён;
--   (в) итоговые счётчики: по виду связи × типу × статусу фонда.

SET client_min_messages = warning;

\echo '(а) Фонды, связанные с кредитом (linked_loan_id)'
SELECT f.id                                          AS fund_id,
       f.name                                        AS fund_name,
       f.status                                      AS fund_status,
       COALESCE(to_jsonb(f) ->> 'kind', '(до миграции)') AS fund_kind,
       f.linked_loan_id,
       (l.id IS NOT NULL)                            AS loan_exists,
       l.name                                        AS loan_name,
       to_jsonb(l) ->> 'creditor_name'               AS creditor_name,
       (l.cancelled_at IS NOT NULL)                  AS loan_cancelled,
       f.linked_debt_id IS NOT NULL                  AS also_linked_debt
FROM funds.funds f
LEFT JOIN debts.loans l ON l.id = f.linked_loan_id
WHERE f.linked_loan_id IS NOT NULL
ORDER BY f.status, f.name, f.id;

\echo '(б) Фонды, перенесённые из долгов (linked_debt_id)'
SELECT f.id                                          AS fund_id,
       f.name                                        AS fund_name,
       f.status                                      AS fund_status,
       COALESCE(to_jsonb(f) ->> 'kind', '(до миграции)') AS fund_kind,
       f.linked_debt_id,
       (d.id IS NOT NULL)                            AS debt_exists,
       d.name                                        AS debt_name,
       to_jsonb(d) ->> 'creditor_name'               AS creditor_name,
       f.creditor_name                               AS fund_creditor_name,
       (d.cancelled_at IS NOT NULL)                  AS debt_cancelled,
       CASE
         WHEN f.linked_loan_id IS NOT NULL THEN 'связан с кредитом — Debt невозможен'
         WHEN COALESCE(to_jsonb(f) ->> 'kind', 'Unclassified') = 'Debt' THEN 'уже Debt'
         WHEN COALESCE(to_jsonb(f) ->> 'kind', 'Unclassified') = 'Goal' THEN 'выбран Goal — проверить с владельцем'
         WHEN d.cancelled_at IS NOT NULL THEN 'долг отменён — решение владельца'
         ELSE 'кандидат в Debt (решение владельца)'
       END                                           AS suggestion
FROM funds.funds f
LEFT JOIN debts.debts d ON d.id = f.linked_debt_id
WHERE f.linked_debt_id IS NOT NULL
ORDER BY f.status, f.name, f.id;

\echo '(в) Итог: вид связи × тип × статус'
SELECT CASE
         WHEN f.linked_loan_id IS NOT NULL AND f.linked_debt_id IS NOT NULL THEN 'loan+debt'
         WHEN f.linked_loan_id IS NOT NULL THEN 'loan'
         WHEN f.linked_debt_id IS NOT NULL THEN 'debt'
         ELSE 'none'
       END                                           AS link,
       COALESCE(to_jsonb(f) ->> 'kind', '(до миграции)') AS fund_kind,
       f.status                                      AS fund_status,
       count(*)                                      AS funds
FROM funds.funds f
GROUP BY 1, 2, 3
ORDER BY 1, 2, 3;
