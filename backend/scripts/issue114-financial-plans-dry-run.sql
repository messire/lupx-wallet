-- Issue #114 (ADR-0024 §6, docs/PROGRESS.md «Issues #114–#116», S1): dry-run миграции OpenFinancialPlans — что изменится
-- для сохранённых финансовых планов, до выкладки в production.
--
-- Когда: на копии production (ADR-0016, POST /api/v1/maintenance/prod-copy) до выкладки #114 — результат показывается
-- владельцу; повторно — после миграции на той же копии (скрипт работает и до, и после неё: прежний статус берётся из
-- legacy_status, если колонка уже есть).
--
-- Запуск (только чтение данных; создаются лишь временные таблицы сессии):
--   psql "$DATABASE_URL" -v ON_ERROR_STOP=1 -v as_of=2026-12-16 -f backend/scripts/issue114-financial-plans-dry-run.sql
-- as_of обязателен: бизнес-дата «сегодня» в часовом поясе пользователя (ADR-0016, #84), а не дата клиента psql и не
-- current_date сервера БД (UTC) — около полуночи они дают другой месяц. Без -v as_of скрипт ничего не выполняет.
--
-- Состав месяца (для (б) и (г)) — тем же разрешением, что FinancialPlan.Resolve: для каждой (kind, sourceId) — версия
-- шаблона с наибольшим effectiveFrom ≤ месяца (удаление записи — версия excluded = true, изменение суммы — новая версия),
-- затем переопределение этого месяца (заменяет, добавляет или исключает запись); исключённые не считаются.
--
-- Результаты (по порядку):
--   (а) пересечения неархивных неудалённых планов одной области — требуют решения владельца (архивировать план или
--       исправить период пустого плана). Ожидается 0 строк; до устранения месяцы пересечения — Conflict (без точного B).
--   (б) прежние черновики помесячно, от месяца as_of до конца плана: применимость месяца (Applied или Conflict с
--       названиями других планов), повседневные назначения месяца с действующими суммами, ссылки на категории и прочие
--       ссылки. Applied-месяцы начнут ограничивать прогноз (и дневной лимит — месяц as_of). surplus_horizon_change —
--       черновик, применимый в месяце as_of и кончающийся позже: окно Surplus-взноса на главной продлится до конца плана.
--   (в) прежний активный план — остаётся применимым, если не пересекается (колонка overlaps); surplus_horizon_change —
--       как изменится окно Surplus-взноса на главной (#95, ADR-0024 §3).
--   (г) закрытые месяцы неудалённых планов (в т. ч. архивных) со ссылками на источники без зафиксированного намерения —
--       после S3 будут IntentUnknown «намерение не зафиксировано». У фондов выполненные взносы месяца остаются фактом.
--   Итог — счётчики по каждому пункту.

\if :{?as_of}
\else
\echo 'Задайте бизнес-дату в часовом поясе пользователя: psql ... -v as_of=YYYY-MM-DD -f backend/scripts/issue114-financial-plans-dry-run.sql'
\quit
\endif

SET client_min_messages = warning;

DROP TABLE IF EXISTS pg_temp.issue114_plans;
CREATE TEMP TABLE issue114_plans AS
SELECT p.id, p.name, p.status AS status_now, p.status AS status_before, p.scope, p.period_from, p.period_to, p.currency_id,
       p.template, p.overrides, p.deleted_at, p.archived_at
FROM planning.financial_plans p;

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM information_schema.columns
               WHERE table_schema = 'planning' AND table_name = 'financial_plans' AND column_name = 'legacy_status') THEN
        EXECUTE 'UPDATE pg_temp.issue114_plans t SET status_before = coalesce(p.legacy_status, p.status)
                 FROM planning.financial_plans p WHERE p.id = t.id';
    END IF;
END $$;

-- ---- (а) Пересечения, требующие решения ----

SELECT 'а' AS check_id,
       a.id AS plan_a_id, a.name AS plan_a, a.status_before AS plan_a_status,
       b.id AS plan_b_id, b.name AS plan_b, b.status_before AS plan_b_status,
       a.scope,
       greatest(a.period_from, b.period_from) AS overlap_from,
       least(a.period_to, b.period_to) AS overlap_to
FROM issue114_plans a
JOIN issue114_plans b
  ON a.id < b.id AND a.scope = b.scope
 AND a.deleted_at IS NULL AND b.deleted_at IS NULL
 AND a.status_now <> 'Archived' AND b.status_now <> 'Archived'
 AND a.period_from <= b.period_to AND b.period_from <= a.period_to
ORDER BY a.scope, overlap_from, a.name, b.name;

-- ---- Состав месяцев всех неудалённых планов ----

DROP TABLE IF EXISTS pg_temp.issue114_composition;
CREATE TEMP TABLE issue114_composition AS
WITH months AS (
    SELECT p.id AS plan_id, m::date AS month
    FROM issue114_plans p
    CROSS JOIN LATERAL generate_series(date_trunc('month', p.period_from), date_trunc('month', p.period_to), interval '1 month') m
    WHERE p.deleted_at IS NULL
),
template_versions AS (
    SELECT mo.plan_id, mo.month, e,
           coalesce((e->>'effectiveFrom')::date, p.period_from) AS effective_from
    FROM months mo
    JOIN issue114_plans p ON p.id = mo.plan_id
    CROSS JOIN LATERAL jsonb_array_elements(p.template) e
    WHERE coalesce((e->>'effectiveFrom')::date, p.period_from) <= mo.month
),
template_in_month AS (
    SELECT DISTINCT ON (plan_id, month, e->>'kind', e->>'sourceId') plan_id, month, e
    FROM template_versions
    ORDER BY plan_id, month, e->>'kind', e->>'sourceId', effective_from DESC
),
overrides_in_month AS (
    SELECT mo.plan_id, mo.month, e
    FROM months mo
    JOIN issue114_plans p ON p.id = mo.plan_id
    CROSS JOIN LATERAL jsonb_array_elements(p.overrides) e
    WHERE date_trunc('month', coalesce((e->>'month')::date, p.period_from)) = mo.month
),
resolved AS (
    SELECT coalesce(o.plan_id, t.plan_id) AS plan_id, coalesce(o.month, t.month) AS month, coalesce(o.e, t.e) AS e
    FROM template_in_month t
    FULL JOIN overrides_in_month o
      ON o.plan_id = t.plan_id AND o.month = t.month AND o.e->>'kind' = t.e->>'kind' AND o.e->>'sourceId' = t.e->>'sourceId'
)
SELECT plan_id, month, e->>'kind' AS kind, e->>'sourceId' AS source_id, e->>'name' AS name, (e->>'amount')::numeric AS amount
FROM resolved
WHERE NOT coalesce((e->>'excluded')::boolean, false);

-- ---- (б) Прежние черновики помесячно ----

DROP TABLE IF EXISTS pg_temp.issue114_draft_months;
CREATE TEMP TABLE issue114_draft_months AS
SELECT p.id AS plan_id, m::date AS month,
       (SELECT string_agg('«' || o.name || '»', ', ' ORDER BY o.name)
        FROM issue114_plans o
        WHERE o.id <> p.id AND o.scope = p.scope AND o.deleted_at IS NULL AND o.status_now <> 'Archived'
          AND o.period_from <= (m + interval '1 month - 1 day')::date AND m::date <= o.period_to) AS conflicting_plans
FROM issue114_plans p
CROSS JOIN LATERAL generate_series(
    greatest(date_trunc('month', p.period_from), date_trunc('month', :'as_of'::date)),
    date_trunc('month', p.period_to), interval '1 month') m
WHERE p.status_before = 'Draft' AND p.deleted_at IS NULL AND p.status_now <> 'Archived';

SELECT 'б' AS check_id, p.id, p.name, p.scope, p.period_from, p.period_to, p.currency_id, to_char(d.month, 'YYYY-MM') AS month,
       CASE WHEN d.conflicting_plans IS NULL THEN 'Applied' ELSE 'Conflict с ' || d.conflicting_plans END AS applicability,
       (SELECT count(*) FROM issue114_composition c WHERE c.plan_id = p.id AND c.month = d.month AND c.kind = 'Everyday')
           AS everyday_assignments,
       (SELECT string_agg(c.name || ' ' || c.amount, ', ' ORDER BY c.name)
        FROM issue114_composition c WHERE c.plan_id = p.id AND c.month = d.month AND c.kind = 'Everyday') AS everyday_details,
       (SELECT count(*) FROM issue114_composition c WHERE c.plan_id = p.id AND c.month = d.month AND c.kind = 'BudgetCategory')
           AS budget_category_links,
       (SELECT count(*) FROM issue114_composition c WHERE c.plan_id = p.id AND c.month = d.month
            AND c.kind IN ('PlannedTransaction', 'Loan', 'Fund')) AS other_links,
       CASE WHEN d.month = date_trunc('month', :'as_of'::date)::date AND d.conflicting_plans IS NULL
                 AND p.period_to > (d.month + interval '1 month - 1 day')::date
            THEN 'окно Surplus-взноса на главной продлевается до конца плана (' || p.period_to || ')' END AS surplus_horizon_change
FROM issue114_draft_months d
JOIN issue114_plans p ON p.id = d.plan_id
ORDER BY p.period_from, p.name, d.month;

-- ---- (в) Прежний активный план ----

SELECT 'в' AS check_id, p.id, p.name, p.scope, p.period_from, p.period_to,
       (SELECT string_agg(o.name, ', ' ORDER BY o.name)
        FROM issue114_plans o
        WHERE o.id <> p.id AND o.scope = p.scope AND o.deleted_at IS NULL AND o.status_now <> 'Archived'
          AND o.period_from <= p.period_to AND p.period_from <= o.period_to) AS overlaps,
       CASE WHEN EXISTS (
                SELECT 1 FROM issue114_plans o
                WHERE o.id <> p.id AND o.scope = p.scope AND o.deleted_at IS NULL AND o.status_now <> 'Archived'
                  AND o.period_from <= p.period_to AND p.period_from <= o.period_to)
            THEN 'Conflict в месяцах пересечения' ELSE 'остаётся применимым' END AS outcome,
       CASE
           WHEN p.status_now = 'Archived' THEN NULL
           WHEN p.period_from > date_trunc('month', :'as_of'::date)::date
               THEN 'окно Surplus-взноса на главной больше не продлевается до конца плана, пока не начнётся его первый месяц ('
                    || to_char(p.period_from, 'YYYY-MM') || ')'
           WHEN p.period_to >= date_trunc('month', :'as_of'::date)::date AND EXISTS (
                SELECT 1 FROM issue114_plans o
                WHERE o.id <> p.id AND o.scope = p.scope AND o.deleted_at IS NULL AND o.status_now <> 'Archived'
                  AND o.period_from <= (date_trunc('month', :'as_of'::date) + interval '1 month - 1 day')::date
                  AND date_trunc('month', :'as_of'::date)::date <= o.period_to)
               THEN 'месяц as_of — Conflict: окно Surplus-взноса на главной кончается в конце месяца, пока пересечение не устранено'
       END AS surplus_horizon_change
FROM issue114_plans p
WHERE p.status_before = 'Active' AND p.deleted_at IS NULL;

-- ---- (г) Закрытые месяцы со ссылками без зафиксированного намерения ----

DROP TABLE IF EXISTS pg_temp.issue114_closed;
CREATE TEMP TABLE issue114_closed AS
SELECT c.plan_id, c.month, c.kind, count(*) AS links
FROM issue114_composition c
WHERE c.month < date_trunc('month', :'as_of'::date)::date
  AND c.kind IN ('PlannedTransaction', 'Loan', 'BudgetCategory', 'Fund')
GROUP BY c.plan_id, c.month, c.kind;

DO $$
BEGIN
    -- После S3 (таблица фиксации намерения) уже зафиксированные месяцы не считаются.
    IF to_regclass('planning.financial_plan_intents') IS NOT NULL THEN
        EXECUTE 'DELETE FROM pg_temp.issue114_closed c
                 WHERE EXISTS (SELECT 1 FROM planning.financial_plan_intents i
                               WHERE i.financial_plan_id = c.plan_id AND i.month = c.month)';
    END IF;
END $$;

SELECT 'г' AS check_id, p.id, p.name, p.status_now AS status, to_char(c.month, 'YYYY-MM') AS month,
       string_agg(c.kind || ' ×' || c.links, ', ' ORDER BY c.kind) AS links_without_intent
FROM issue114_closed c
JOIN issue114_plans p ON p.id = c.plan_id
GROUP BY p.id, p.name, p.status_now, c.month
ORDER BY p.name, c.month;

-- ---- Итог ----

SELECT
    (SELECT count(*) FROM issue114_plans a JOIN issue114_plans b
       ON a.id < b.id AND a.scope = b.scope AND a.deleted_at IS NULL AND b.deleted_at IS NULL
      AND a.status_now <> 'Archived' AND b.status_now <> 'Archived'
      AND a.period_from <= b.period_to AND b.period_from <= a.period_to) AS overlaps_to_resolve,
    (SELECT count(DISTINCT plan_id) FROM issue114_draft_months WHERE conflicting_plans IS NULL) AS drafts_becoming_applicable,
    (SELECT count(*) FROM issue114_draft_months WHERE conflicting_plans IS NULL) AS draft_months_applied,
    (SELECT count(*) FROM issue114_draft_months WHERE conflicting_plans IS NOT NULL) AS draft_months_in_conflict,
    (SELECT count(*) FROM issue114_draft_months d
       WHERE d.conflicting_plans IS NULL
         AND EXISTS (SELECT 1 FROM issue114_composition c WHERE c.plan_id = d.plan_id AND c.month = d.month AND c.kind = 'Everyday'))
        AS draft_months_with_everyday,
    (SELECT count(*) FROM issue114_plans p WHERE p.status_before = 'Active' AND p.deleted_at IS NULL) AS previous_active,
    (SELECT count(*) FROM issue114_plans p WHERE p.status_before = 'Active' AND p.deleted_at IS NULL AND p.status_now <> 'Archived'
       AND p.period_from > date_trunc('month', :'as_of'::date)::date) AS future_active_surplus_window_shrinks,
    (SELECT count(DISTINCT (plan_id, month)) FROM issue114_closed) AS closed_months_without_intent,
    :'as_of'::date AS as_of;
