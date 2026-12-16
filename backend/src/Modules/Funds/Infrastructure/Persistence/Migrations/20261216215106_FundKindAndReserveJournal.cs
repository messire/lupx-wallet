using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LupexWallet.Funds.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// #125/#126 (additive): <c>funds.kind</c> — every existing fund becomes <c>Unclassified</c> (never guessed from the name, the creditor
    /// or a loan link; the user chooses Goal or Debt explicitly), CHECKs of the type and «a loan-linked fund is never a debt»;
    /// <c>funds.reserve_journal_from</c> — the date the dated reserve journal is complete from (the date of this migration for the
    /// existing funds: their earlier manual reserves have no date; null for a fund created later — complete from its start); <c>funds.fund_reserve_entries</c> — the append-only journal. No
    /// existing row or value is changed. Down refuses (RAISE EXCEPTION, nothing changed) once a fund has a chosen type: rolling back
    /// would lose a user decision. The journal is dropped by Down: it is a dated copy of the reserve movements (the allocations stay),
    /// and a repeated Up starts it again from that date — the actual contributions of earlier months are then Partial, never 0.
    /// </summary>
    public partial class FundKindAndReserveJournal : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "kind",
                schema: "funds",
                table: "funds",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "Unclassified");

            migrationBuilder.AddColumn<DateOnly>(
                name: "reserve_journal_from",
                schema: "funds",
                table: "funds",
                type: "date",
                nullable: true);

            // The existing funds: their earlier manual reserves have no date — the journal is complete from today on.
            migrationBuilder.Sql("UPDATE funds.funds SET reserve_journal_from = CURRENT_DATE;");

            migrationBuilder.CreateTable(
                name: "fund_reserve_entries",
                schema: "funds",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    fund_id = table.Column<Guid>(type: "uuid", nullable: false),
                    wallet_id = table.Column<Guid>(type: "uuid", nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    currency_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric", nullable: false),
                    business_date = table.Column<DateOnly>(type: "date", nullable: false),
                    reason = table.Column<string>(type: "character varying(48)", maxLength: 48, nullable: false),
                    operation_id = table.Column<Guid>(type: "uuid", nullable: true),
                    recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_fund_reserve_entries", x => x.id);
                    table.CheckConstraint("ck_fund_reserve_entries_amount", "amount <> 0");
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_funds_kind",
                schema: "funds",
                table: "funds",
                sql: "kind IN ('Unclassified', 'Goal', 'Debt')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_funds_kind_debt_no_loan",
                schema: "funds",
                table: "funds",
                sql: "kind <> 'Debt' OR linked_loan_id IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_fund_reserve_entries_date",
                schema: "funds",
                table: "fund_reserve_entries",
                column: "business_date");

            migrationBuilder.CreateIndex(
                name: "ix_fund_reserve_entries_fund",
                schema: "funds",
                table: "fund_reserve_entries",
                column: "fund_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM funds.funds WHERE kind <> 'Unclassified') THEN
                        RAISE EXCEPTION 'FundKindAndReserveJournal cannot be reverted: the chosen fund types would be lost';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropTable(
                name: "fund_reserve_entries",
                schema: "funds");

            migrationBuilder.DropCheckConstraint(
                name: "ck_funds_kind",
                schema: "funds",
                table: "funds");

            migrationBuilder.DropCheckConstraint(
                name: "ck_funds_kind_debt_no_loan",
                schema: "funds",
                table: "funds");

            migrationBuilder.DropColumn(
                name: "kind",
                schema: "funds",
                table: "funds");

            migrationBuilder.DropColumn(
                name: "reserve_journal_from",
                schema: "funds",
                table: "funds");
        }
    }
}
