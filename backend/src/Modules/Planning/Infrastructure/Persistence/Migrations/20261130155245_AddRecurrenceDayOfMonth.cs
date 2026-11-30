using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LupexWallet.Planning.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddRecurrenceDayOfMonth : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "recurrence_day_of_month",
                schema: "planning",
                table: "planned_transactions",
                type: "integer",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_planned_transactions_recurrence_day_of_month",
                schema: "planning",
                table: "planned_transactions",
                sql: "recurrence_day_of_month IS NULL OR (recurrence_frequency = 'Monthly' AND recurrence_day_of_month BETWEEN 1 AND 31)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_planned_transactions_recurrence_day_of_month",
                schema: "planning",
                table: "planned_transactions");

            migrationBuilder.DropColumn(
                name: "recurrence_day_of_month",
                schema: "planning",
                table: "planned_transactions");
        }
    }
}
