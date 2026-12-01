using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LupexWallet.Planning.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPlannedAmountChanges : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "planned_amount_changes",
                schema: "planning",
                columns: table => new
                {
                    effective_from = table.Column<DateOnly>(type: "date", nullable: false),
                    planned_transaction_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_planned_amount_changes", x => new { x.planned_transaction_id, x.effective_from });
                    table.CheckConstraint("ck_planned_amount_changes_amount_positive", "amount > 0");
                    table.ForeignKey(
                        name: "fk_planned_amount_changes_planned_transactions_planned_transac",
                        column: x => x.planned_transaction_id,
                        principalSchema: "planning",
                        principalTable: "planned_transactions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "planned_amount_changes",
                schema: "planning");
        }
    }
}
