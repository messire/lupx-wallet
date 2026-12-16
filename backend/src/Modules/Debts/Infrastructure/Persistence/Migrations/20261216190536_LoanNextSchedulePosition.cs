using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LupexWallet.Debts.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class LoanNextSchedulePosition : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "next_schedule_position",
                schema: "debts",
                table: "loans",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            // ADR-0026 §4 (review #121 N4): existing loans continue after their current maximum position. Additive, no data lost.
            migrationBuilder.Sql(
                """
                UPDATE debts.loans l
                SET next_schedule_position = coalesce(
                    (SELECT max(i.position) + 1 FROM debts.loan_schedule_items i WHERE i.loan_id = l.id), 0);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "next_schedule_position",
                schema: "debts",
                table: "loans");
        }
    }
}
