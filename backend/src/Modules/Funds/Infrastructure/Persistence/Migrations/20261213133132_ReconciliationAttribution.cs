using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LupexWallet.Funds.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ReconciliationAttribution : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "reconciled_amount",
                schema: "funds",
                table: "fund_contribution_executions",
                type: "numeric",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "initial_amount",
                schema: "funds",
                table: "fund_allocations",
                type: "numeric",
                nullable: false,
                defaultValue: 0m);

            // Release blocker #97 (ADR-0023 §2–§3), only additions. The reconciled part of an existing reconciliation record is
            // its executed amount (before this migration a reconciliation was the only way to fill such a record's amount
            // without a new reserve). The initial reserve of an account of a fund with legacy plans is its allocation now
            // minus what executions reserved on it since the cutoff (executed − reconciled); reserves, releases and
            // spendings outside executions after the R3 migration cannot be told apart and stay in it (staging only: in
            // production both migrations run together). Allocations of other funds keep 0. Nothing is deleted or renamed;
            // execution ids and the audit are untouched.
            migrationBuilder.Sql("""
                UPDATE funds.fund_contribution_executions
                SET reconciled_amount = executed_amount
                WHERE is_reconciliation;

                UPDATE funds.fund_allocations a
                SET initial_amount = GREATEST(0, a.amount - COALESCE((
                    SELECT SUM(e.executed_amount - e.reconciled_amount)
                    FROM funds.fund_contribution_executions e
                    WHERE e.fund_id = a.fund_id AND e.account_id = a.account_id), 0))
                WHERE EXISTS (
                    SELECT 1 FROM funds.fund_reserve_plans p
                    WHERE p.fund_id = a.fund_id AND p.reconcile_on_tracking_start);
                """);

            migrationBuilder.AddCheckConstraint(
                name: "ck_fund_contribution_executions_reconciled",
                schema: "funds",
                table: "fund_contribution_executions",
                sql: "reconciled_amount >= 0 AND reconciled_amount <= executed_amount AND (is_reconciliation OR reconciled_amount = 0)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_fund_allocations_initial_amount_non_negative",
                schema: "funds",
                table: "fund_allocations",
                sql: "initial_amount >= 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_fund_contribution_executions_reconciled",
                schema: "funds",
                table: "fund_contribution_executions");

            migrationBuilder.DropCheckConstraint(
                name: "ck_fund_allocations_initial_amount_non_negative",
                schema: "funds",
                table: "fund_allocations");

            migrationBuilder.DropColumn(
                name: "reconciled_amount",
                schema: "funds",
                table: "fund_contribution_executions");

            migrationBuilder.DropColumn(
                name: "initial_amount",
                schema: "funds",
                table: "fund_allocations");
        }
    }
}
