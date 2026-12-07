using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LupexWallet.Planning.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Issue #67 (ADR-0019 §1): new table planning.spending_plans — add only, existing data untouched. Down drops the table
    /// (only the new spending plans are lost).
    /// </summary>
    public partial class AddSpendingPlans : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "spending_plans",
                schema: "planning",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    currency_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric", nullable: false),
                    start_date = table.Column<DateOnly>(type: "date", nullable: false),
                    end_date = table.Column<DateOnly>(type: "date", nullable: false),
                    finished_on = table.Column<DateOnly>(type: "date", nullable: true),
                    wallet_ids = table.Column<Guid[]>(type: "uuid[]", nullable: false),
                    operation_type_ids = table.Column<Guid[]>(type: "uuid[]", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_spending_plans", x => x.id);
                    table.CheckConstraint("ck_spending_plans_amount_positive", "amount > 0");
                    table.CheckConstraint("ck_spending_plans_finished_on", "finished_on IS NULL OR (finished_on >= start_date AND finished_on <= end_date)");
                    table.CheckConstraint("ck_spending_plans_period", "start_date <= end_date AND end_date - start_date < 366");
                });

            migrationBuilder.CreateIndex(
                name: "ix_spending_plans_currency",
                schema: "planning",
                table: "spending_plans",
                column: "currency_id");

            migrationBuilder.CreateIndex(
                name: "ix_spending_plans_operation_types",
                schema: "planning",
                table: "spending_plans",
                column: "operation_type_ids")
                .Annotation("Npgsql:IndexMethod", "gin");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "spending_plans",
                schema: "planning");
        }
    }
}
