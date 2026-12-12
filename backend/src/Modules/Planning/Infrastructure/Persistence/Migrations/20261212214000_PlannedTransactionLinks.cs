using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LupexWallet.Planning.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PlannedTransactionLinks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "fund_id",
                schema: "planning",
                table: "planned_transactions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "loan_id",
                schema: "planning",
                table: "planned_transactions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "loan_link_state",
                schema: "planning",
                table: "planned_transactions",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_planned_transactions_fund",
                schema: "planning",
                table: "planned_transactions",
                column: "fund_id",
                filter: "fund_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_planned_transactions_loan",
                schema: "planning",
                table: "planned_transactions",
                column: "loan_id",
                filter: "loan_id IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_planned_transactions_loan_link_complete",
                schema: "planning",
                table: "planned_transactions",
                sql: "(loan_id IS NULL) = (loan_link_state IS NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_planned_transactions_fund",
                schema: "planning",
                table: "planned_transactions");

            migrationBuilder.DropIndex(
                name: "ix_planned_transactions_loan",
                schema: "planning",
                table: "planned_transactions");

            migrationBuilder.DropCheckConstraint(
                name: "ck_planned_transactions_loan_link_complete",
                schema: "planning",
                table: "planned_transactions");

            migrationBuilder.DropColumn(
                name: "fund_id",
                schema: "planning",
                table: "planned_transactions");

            migrationBuilder.DropColumn(
                name: "loan_id",
                schema: "planning",
                table: "planned_transactions");

            migrationBuilder.DropColumn(
                name: "loan_link_state",
                schema: "planning",
                table: "planned_transactions");
        }
    }
}
