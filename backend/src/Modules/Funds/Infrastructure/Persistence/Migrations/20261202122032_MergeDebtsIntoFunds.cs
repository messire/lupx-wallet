using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LupexWallet.Funds.Infrastructure.Migrations
{
    /// <summary>
    /// Debts merged into funds (ADR-0010 B13–B16, docs/PROGRESS.md stage 1): creditor name and start date of a fund,
    /// spendings towards the target (funds.fund_spendings, the former debts.debt_repayments), then the data transfer
    /// <see cref="DebtsToFundsTransfer"/>. The column linked_debt_id is no longer mapped but is intentionally not
    /// dropped: the transfer reads it, and it goes together with the debts tables once the owner approves dropping
    /// them. Its index and the single-link check are dropped. Down reverts the schema only: funds created from debts
    /// stay (the debts tables still hold the originals).
    /// </summary>
    public partial class MergeDebtsIntoFunds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_funds_linked_debt",
                schema: "funds",
                table: "funds");

            migrationBuilder.DropCheckConstraint(
                name: "ck_funds_single_link",
                schema: "funds",
                table: "funds");

            migrationBuilder.AddColumn<string>(
                name: "creditor_name",
                schema: "funds",
                table: "funds",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "start_date",
                schema: "funds",
                table: "funds",
                type: "date",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "fund_spendings",
                schema: "funds",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    fund_id = table.Column<Guid>(type: "uuid", nullable: false),
                    operation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    wallet_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric", nullable: false),
                    spending_date = table.Column<DateOnly>(type: "date", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_fund_spendings", x => x.id);
                    table.CheckConstraint("ck_fund_spendings_amount_positive", "amount > 0");
                    table.ForeignKey(
                        name: "fk_fund_spendings_funds_fund_id",
                        column: x => x.fund_id,
                        principalSchema: "funds",
                        principalTable: "funds",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_fund_spendings_fund",
                schema: "funds",
                table: "fund_spendings",
                column: "fund_id");

            migrationBuilder.CreateIndex(
                name: "ux_fund_spendings_operation",
                schema: "funds",
                table: "fund_spendings",
                column: "operation_id",
                unique: true);

            migrationBuilder.Sql(DebtsToFundsTransfer.Sql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "fund_spendings",
                schema: "funds");

            migrationBuilder.DropColumn(
                name: "creditor_name",
                schema: "funds",
                table: "funds");

            migrationBuilder.DropColumn(
                name: "start_date",
                schema: "funds",
                table: "funds");

            migrationBuilder.CreateIndex(
                name: "ix_funds_linked_debt",
                schema: "funds",
                table: "funds",
                column: "linked_debt_id",
                filter: "linked_debt_id IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_funds_single_link",
                schema: "funds",
                table: "funds",
                sql: "linked_debt_id IS NULL OR linked_loan_id IS NULL");
        }
    }
}
