using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LupexWallet.Planning.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Issue #143, ADR-0030: the amount of a category limit («BudgetCategory» entry) is the plan's own — a month override, then the
    /// template — and no longer the limit of the category in a monthly budget. Data only, no schema change.
    /// <para>The amounts a plan showed before are kept as the plan's values: every captured monthly intent of a category link
    /// (<c>planning.financial_plan_intents</c>, state <c>Known</c> — the limit of the chosen budget of that month in the budget
    /// currency, closed months included) becomes a month override with that amount in the plan currency (Latest rate, rounded to
    /// 2 digits; the same currency — as is). Without a rate the amount is kept in the currency of its budget
    /// (<c>currencyId</c> of the entry) and converted on reading — the history is not lost. A month whose intent is absent or unknown
    /// (no budget, two budgets) gets nothing: no amount is never a 0, and no known limit is multiplied into other months or into the
    /// template — the template is set by the user once. A link removed from a month or excluded in it is not brought back; a month
    /// that already has an amount is left alone (the migration can run twice).</para>
    /// <para>Reads <c>exchange_rates.latest_exchange_rates</c> (ExchangeRates migrates before Planning, <c>ModuleDatabases</c>).</para>
    /// </summary>
    public partial class PlanCategoryLimitAmounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF to_regclass('planning.financial_plan_intents') IS NULL THEN
                        RETURN;
                    END IF;

                    CREATE TEMP TABLE _plan_category_limits ON COMMIT DROP AS
                    SELECT DISTINCT ON (i.financial_plan_id, i.month, i.source_id)
                           i.financial_plan_id AS plan_id,
                           to_char(i.month, 'YYYY-MM-DD') AS month,
                           i.source_id,
                           i.amount,
                           i.currency_id,
                           p.currency_id AS plan_currency_id,
                           CASE WHEN i.currency_id = p.currency_id THEN i.amount END AS converted
                    FROM planning.financial_plan_intents i
                    JOIN planning.financial_plans p ON p.id = i.financial_plan_id
                    WHERE i.kind = 'BudgetCategory' AND i.state = 'Known' AND i.occurrence_key <> '*'
                      AND i.amount IS NOT NULL AND i.currency_id IS NOT NULL
                    ORDER BY i.financial_plan_id, i.month, i.source_id, i.captured_at DESC;

                    -- Only a link in force in the month: an override of the month that adds it, or the template version of the month.
                    DELETE FROM _plan_category_limits t
                    USING planning.financial_plans p
                    WHERE p.id = t.plan_id
                      AND NOT EXISTS (
                          SELECT 1 FROM jsonb_array_elements(p.overrides) o(e)
                          WHERE o.e->>'kind' = 'BudgetCategory' AND o.e->>'sourceId' = t.source_id::text AND o.e->>'month' = t.month
                            AND NOT COALESCE((o.e->>'excluded')::boolean, false))
                      AND NOT COALESCE((
                          SELECT NOT COALESCE((v.e->>'excluded')::boolean, false)
                          FROM jsonb_array_elements(p.template) v(e)
                          WHERE v.e->>'kind' = 'BudgetCategory' AND v.e->>'sourceId' = t.source_id::text
                            AND COALESCE(v.e->>'effectiveFrom', to_char(p.period_from, 'YYYY-MM-DD')) <= t.month
                          ORDER BY COALESCE(v.e->>'effectiveFrom', to_char(p.period_from, 'YYYY-MM-DD')) DESC
                          LIMIT 1), false);

                    -- Excluded in the month, or the month already has its own amount: nothing to carry over.
                    DELETE FROM _plan_category_limits t
                    USING planning.financial_plans p
                    WHERE p.id = t.plan_id
                      AND EXISTS (
                          SELECT 1 FROM jsonb_array_elements(p.overrides) o(e)
                          WHERE o.e->>'kind' = 'BudgetCategory' AND o.e->>'sourceId' = t.source_id::text AND o.e->>'month' = t.month
                            AND (COALESCE((o.e->>'excluded')::boolean, false) OR jsonb_typeof(o.e->'amount') = 'number'));

                    IF to_regclass('exchange_rates.latest_exchange_rates') IS NOT NULL THEN
                        UPDATE _plan_category_limits t
                        SET converted = round(COALESCE(
                            (SELECT t.amount * r.rate FROM exchange_rates.latest_exchange_rates r
                             WHERE r.from_currency_id = t.currency_id AND r.to_currency_id = t.plan_currency_id),
                            (SELECT t.amount / r.rate FROM exchange_rates.latest_exchange_rates r
                             WHERE r.from_currency_id = t.plan_currency_id AND r.to_currency_id = t.currency_id),
                            (SELECT t.amount * a.rate / b.rate
                             FROM exchange_rates.latest_exchange_rates a
                             JOIN exchange_rates.latest_exchange_rates b ON b.to_currency_id = a.to_currency_id
                             WHERE a.from_currency_id = t.currency_id AND b.from_currency_id = t.plan_currency_id
                             ORDER BY a.to_currency_id
                             LIMIT 1)), 2)
                        WHERE t.converted IS NULL;
                    END IF;

                    UPDATE planning.financial_plans p
                    SET overrides = (
                        SELECT COALESCE(jsonb_agg(s.e ORDER BY s.e->>'month', s.ord), '[]'::jsonb)
                        FROM (
                            -- The stored overrides; a link added to the month without an amount is replaced by the one with it.
                            SELECT o.e, o.ord
                            FROM jsonb_array_elements(p.overrides) WITH ORDINALITY o(e, ord)
                            WHERE NOT (o.e->>'kind' = 'BudgetCategory' AND EXISTS (
                                SELECT 1 FROM _plan_category_limits t
                                WHERE t.plan_id = p.id AND t.source_id::text = o.e->>'sourceId' AND t.month = o.e->>'month'))
                            UNION ALL
                            SELECT jsonb_strip_nulls(jsonb_build_object(
                                       'kind', 'BudgetCategory',
                                       'sourceId', t.source_id,
                                       'amount', COALESCE(t.converted, t.amount),
                                       'excluded', false,
                                       'month', t.month,
                                       'currencyId', CASE WHEN t.converted IS NULL THEN t.currency_id END)),
                                   1000000 + row_number() OVER (ORDER BY t.source_id)
                            FROM _plan_category_limits t
                            WHERE t.plan_id = p.id) s)
                    WHERE EXISTS (SELECT 1 FROM _plan_category_limits t WHERE t.plan_id = p.id);

                    DROP TABLE _plan_category_limits;
                END $$;
                """);
        }

        /// <summary>
        /// Nothing is removed: the amounts written into the plans are the plans' data now (and may have been edited since). The
        /// previous version reads a category link without looking at its amount, so the stored amounts do not disturb it.
        /// </summary>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
        }
    }
}
