-- Issue #114 (ADR-0024 §6, docs/PROGRESS.md «Issues #114–#116», S1): dry-run миграции OpenFinancialPlans — что изменится
-- для сохранённых финансовых планов, до выкладки в production.
--
-- Когда: на копии production (ADR-0016, POST /api/v1/maintenance/prod-copy) до выкладки #114 — результат показывается
-- владельцу; повторно — после миграции на той же копии (скрипт работает и до, и после неё: прежний статус берётся из
-- legacy_status, если колонка уже есть).
--
-- Запуск (только чтение данных; создаётся лишь временная таблица сессии):
--   psql "$DATABASE_URL" -v ON_ERROR_STOP=1 -f backend/scripts/issue114-financial-plans-dry-run.sql
-- Бизнес-дата по умолчанию — current_date сервера БД; другую можно задать: -v as_of=2026-12-16
--
-- Результаты (по порядку):
--   (а) пересечения неархивных неудалённых планов одной области — требуют решения владельца (архивировать план или
--       исправить период пустого плана). Ожидается 0 строк; до устранения месяцы пересечения — Conflict (без точного B).
--   (б) прежние черновики, которые станут применимыми (период не закончился до текущего месяца): их повседневные
--       назначения и ссылки на категории начнут ограничивать прогноз и дневной лимит своих месяцев.
--   (в) прежний активный план — остаётся применимым, если не пересекается (колонка overlaps).
--   (г) закрытые месяцы неудалённых планов (в т. ч. архивных) со ссылками на источники без зафиксированного намерения —
--       после S3 будут IntentUnknown «намерение не зафиксировано». У фондов выполненные взносы месяца остаются фактом.
--   Итог — счётчики по каждому пункту.

\if :{?as_of}
\else
\set as_of `date +%F`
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

-- ---- (б) Прежние черновики, которые станут применимыми ----

SELECT 'б' AS check_id, p.id, p.name, p.scope, p.period_from, p.period_to, p.currency_id,
       (SELECT count(*) FROM jsonb_array_elements(p.template) e WHERE e->>'kind' = 'Everyday' AND NOT coalesce((e->>'excluded')::boolean, false))
           AS everyday_assignments,
       (SELECT count(*) FROM jsonb_array_elements(p.template) e WHERE e->>'kind' = 'BudgetCategory' AND NOT coalesce((e->>'excluded')::boolean, false))
           AS budget_category_links,
       (SELECT count(*) FROM jsonb_array_elements(p.template) e WHERE e->>'kind' IN ('PlannedTransaction', 'Loan', 'Fund')
            AND NOT coalesce((e->>'excluded')::boolean, false)) AS other_links,
       jsonb_array_length(p.overrides) AS month_overrides,
       (SELECT string_agg(e->>'name' || ' ' || (e->>'amount'), ', ' ORDER BY e->>'name')
        FROM jsonb_array_elements(p.template) e WHERE e->>'kind' = 'Everyday' AND NOT coalesce((e->>'excluded')::boolean, false))
           AS everyday_details
FROM issue114_plans p
WHERE p.status_before = 'Draft' AND p.deleted_at IS NULL
  AND p.period_to >= date_trunc('month', :'as_of'::date)::date
ORDER BY p.period_from, p.name;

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
            THEN 'Conflict в месяцах пересечения' ELSE 'остаётся применимым' END AS outcome
FROM issue114_plans p
WHERE p.status_before = 'Active' AND p.deleted_at IS NULL;

-- ---- (г) Закрытые месяцы со ссылками без зафиксированного намерения ----
-- Состав месяца: для каждой (kind, sourceId) — версия шаблона с наибольшим effectiveFrom ≤ месяца, её заменяет
-- переопределение этого месяца; исключённые (excluded) не считаются.

DROP TABLE IF EXISTS pg_temp.issue114_closed;
CREATE TEMP TABLE issue114_closed AS
WITH months AS (
    SELECT p.id AS plan_id, m::date AS month
    FROM issue114_plans p
    CROSS JOIN LATERAL generate_series(
        date_trunc('month', p.period_from),
        least(date_trunc('month', p.period_to), date_trunc('month', :'as_of'::date) - interval '1 month'),
        interval '1 month') m
    WHERE p.deleted_at IS NULL
),
template_versions AS (
    SELECT mo.plan_id, mo.month, e->>'kind' AS kind, e->>'sourceId' AS source_id,
           coalesce((e->>'excluded')::boolean, false) AS excluded,
           coalesce((e->>'effectiveFrom')::date, p.period_from) AS effective_from
    FROM months mo
    JOIN issue114_plans p ON p.id = mo.plan_id
    CROSS JOIN LATERAL jsonb_array_elements(p.template) e
    WHERE coalesce((e->>'effectiveFrom')::date, p.period_from) <= mo.month
),
template_in_month AS (
    SELECT DISTINCT ON (plan_id, month, kind, source_id) plan_id, month, kind, source_id, excluded
    FROM template_versions
    ORDER BY plan_id, month, kind, source_id, effective_from DESC
),
overrides_in_month AS (
    SELECT mo.plan_id, mo.month, e->>'kind' AS kind, e->>'sourceId' AS source_id,
           coalesce((e->>'excluded')::boolean, false) AS excluded
    FROM months mo
    JOIN issue114_plans p ON p.id = mo.plan_id
    CROSS JOIN LATERAL jsonb_array_elements(p.overrides) e
    WHERE date_trunc('month', (e->>'month')::date) = mo.month
),
composition AS (
    SELECT coalesce(o.plan_id, t.plan_id) AS plan_id, coalesce(o.month, t.month) AS month,
           coalesce(o.kind, t.kind) AS kind, coalesce(o.source_id, t.source_id) AS source_id,
           coalesce(o.excluded, t.excluded) AS excluded
    FROM template_in_month t
    FULL JOIN overrides_in_month o
      ON o.plan_id = t.plan_id AND o.month = t.month AND o.kind = t.kind AND o.source_id = t.source_id
)
SELECT c.plan_id, c.month, c.kind, count(*) AS links
FROM composition c
WHERE NOT c.excluded AND c.kind IN ('PlannedTransaction', 'Loan', 'BudgetCategory', 'Fund')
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
    (SELECT count(*) FROM issue114_plans p WHERE p.status_before = 'Draft' AND p.deleted_at IS NULL
       AND p.period_to >= date_trunc('month', :'as_of'::date)::date) AS drafts_becoming_applicable,
    (SELECT count(*) FROM issue114_plans p WHERE p.status_before = 'Active' AND p.deleted_at IS NULL) AS previous_active,
    (SELECT count(DISTINCT (plan_id, month)) FROM issue114_closed) AS closed_months_without_intent,
    :'as_of'::date AS as_of;
