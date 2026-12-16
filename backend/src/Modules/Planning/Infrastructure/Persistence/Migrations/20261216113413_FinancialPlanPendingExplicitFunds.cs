using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LupexWallet.Planning.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class FinancialPlanPendingExplicitFunds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ADR-0024 §5 (Codex review of PR #119): explicit fund changes awaiting the capture — add-only, a new empty table.
            migrationBuilder.CreateTable(
                name: "financial_plan_pending_explicit_funds",
                schema: "planning",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    fund_id = table.Column<Guid>(type: "uuid", nullable: false),
                    financial_plan_id = table.Column<Guid>(type: "uuid", nullable: true),
                    requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_financial_plan_pending_explicit_funds", x => x.id);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Rows are transient signals (applied by the next pass); the previous version re-captures by its own rules.
            migrationBuilder.DropTable(
                name: "financial_plan_pending_explicit_funds",
                schema: "planning");
        }
    }
}
