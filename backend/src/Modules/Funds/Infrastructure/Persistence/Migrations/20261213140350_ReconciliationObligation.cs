using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LupexWallet.Funds.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ReconciliationObligation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Release blocker #97 (ADR-0023 §6, the owner's decision of 2026-12-13), only additions: a record may keep the
            // unreconciled cutoff of a legacy plan under its original key. Existing rows are not such obligations (false).
            migrationBuilder.AddColumn<bool>(
                name: "awaits_reconciliation",
                schema: "funds",
                table: "fund_contribution_executions",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddCheckConstraint(
                name: "ck_fund_contribution_executions_awaits_reconciliation",
                schema: "funds",
                table: "fund_contribution_executions",
                sql: "NOT awaits_reconciliation OR (is_reconciliation AND executed_amount = 0 AND reconciled_amount = 0)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_fund_contribution_executions_awaits_reconciliation",
                schema: "funds",
                table: "fund_contribution_executions");

            migrationBuilder.DropColumn(
                name: "awaits_reconciliation",
                schema: "funds",
                table: "fund_contribution_executions");
        }
    }
}
