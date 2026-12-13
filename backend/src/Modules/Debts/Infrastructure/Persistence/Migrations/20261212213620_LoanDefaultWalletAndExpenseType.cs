using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LupexWallet.Debts.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class LoanDefaultWalletAndExpenseType : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "default_wallet_id",
                schema: "debts",
                table: "loans",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "expense_operation_type_id",
                schema: "debts",
                table: "loans",
                type: "uuid",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "default_wallet_id",
                schema: "debts",
                table: "loans");

            migrationBuilder.DropColumn(
                name: "expense_operation_type_id",
                schema: "debts",
                table: "loans");
        }
    }
}
