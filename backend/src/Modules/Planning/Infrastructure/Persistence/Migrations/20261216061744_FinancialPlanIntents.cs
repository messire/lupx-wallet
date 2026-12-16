using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LupexWallet.Planning.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class FinancialPlanIntents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ADR-0024 §5–6 (#114 for #115): the captured planned intents. IF NOT EXISTS — a rehearsal Down keeps a table that
            // already holds captured intents (no data is deleted on rollback), and the repeated Up reuses it.
            migrationBuilder.Sql("""
                CREATE TABLE IF NOT EXISTS planning.financial_plan_intents (
                    financial_plan_id uuid NOT NULL,
                    month date NOT NULL,
                    kind character varying(32) NOT NULL,
                    source_id uuid NOT NULL,
                    occurrence_key character varying(100) NOT NULL,
                    occurrence_date date NULL,
                    amount numeric NULL,
                    currency_id uuid NULL,
                    state character varying(16) NOT NULL,
                    captured_at timestamp with time zone NOT NULL,
                    captured_as_of date NOT NULL,
                    CONSTRAINT pk_financial_plan_intents PRIMARY KEY (financial_plan_id, month, kind, source_id, occurrence_key),
                    CONSTRAINT ck_financial_plan_intents_amount CHECK ((state = 'Known' AND amount IS NOT NULL AND currency_id IS NOT NULL) OR (state <> 'Known' AND amount IS NULL)),
                    CONSTRAINT ck_financial_plan_intents_state CHECK (state IN ('Known', 'Removed', 'NotApplicable', 'Captured', 'Unknown')),
                    CONSTRAINT fk_financial_plan_intents_financial_plans_financial_plan_id FOREIGN KEY (financial_plan_id)
                        REFERENCES planning.financial_plans (id) ON DELETE RESTRICT
                );
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // ADR-0024 §6: a rollback deletes no data — a table with captured intents stays (the old code does not map it); an
            // empty one is dropped, so the schema of the previous version is exact.
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF NOT EXISTS (SELECT 1 FROM planning.financial_plan_intents) THEN
                        DROP TABLE planning.financial_plan_intents;
                    END IF;
                END $$;
                """);
        }
    }
}
