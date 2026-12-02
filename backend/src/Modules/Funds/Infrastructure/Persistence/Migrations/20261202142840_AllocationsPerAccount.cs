using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LupexWallet.Funds.Infrastructure.Migrations
{
    /// <summary>
    /// Stage 2 (ADR-0012 М3, М8; ADR-0013 §2; docs/PROGRESS.md, stage 2, section 3): allocations, linked releases and
    /// spendings of funds move to accounts. The new columns are added nullable, filled by
    /// <see cref="AllocationsPerAccountTransfer"/> (account_id = wallet_id, the currency of allocations and spendings =
    /// the fund currency) and only then made NOT NULL; the unique indexes switch from the wallet to the account.
    /// Nothing is dropped except the two unique indexes replaced by their per-account versions: wallet_id stays in all
    /// three tables. Down reverts the schema only and fails (RAISE EXCEPTION) while per-account data exists: an allocation
    /// or spending on an account other than the migrated one (account_id &lt;&gt; wallet_id), in a currency other than the
    /// fund's, or a spending at a manual rate (review W3 R1).
    /// </summary>
    public partial class AllocationsPerAccount : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "account_id",
                schema: "funds",
                table: "fund_allocations",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "currency_id",
                schema: "funds",
                table: "fund_allocations",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "account_id",
                schema: "funds",
                table: "fund_linked_releases",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "account_id",
                schema: "funds",
                table: "fund_spendings",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "currency_id",
                schema: "funds",
                table: "fund_spendings",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "manual_rate",
                schema: "funds",
                table: "fund_spendings",
                type: "numeric",
                nullable: true);

            migrationBuilder.Sql(AllocationsPerAccountTransfer.Sql);

            AlterToNotNull(migrationBuilder, "fund_allocations", "account_id");
            AlterToNotNull(migrationBuilder, "fund_allocations", "currency_id");
            AlterToNotNull(migrationBuilder, "fund_linked_releases", "account_id");
            AlterToNotNull(migrationBuilder, "fund_spendings", "account_id");
            AlterToNotNull(migrationBuilder, "fund_spendings", "currency_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_fund_spendings_manual_rate_positive",
                schema: "funds",
                table: "fund_spendings",
                sql: "manual_rate IS NULL OR manual_rate > 0");

            migrationBuilder.DropIndex(
                name: "ux_fund_linked_releases_fund_operation_wallet",
                schema: "funds",
                table: "fund_linked_releases");

            migrationBuilder.DropIndex(
                name: "ux_fund_allocations_fund_wallet",
                schema: "funds",
                table: "fund_allocations");

            migrationBuilder.CreateIndex(
                name: "ux_fund_linked_releases_fund_operation_account",
                schema: "funds",
                table: "fund_linked_releases",
                columns: new[] { "fund_id", "operation_id", "account_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_fund_allocations_account",
                schema: "funds",
                table: "fund_allocations",
                column: "account_id");

            migrationBuilder.CreateIndex(
                name: "ux_fund_allocations_fund_account",
                schema: "funds",
                table: "fund_allocations",
                columns: new[] { "fund_id", "account_id" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Review W3 R1: reverting must not reinterpret stage 2 data silently (a spending in another currency or at a
            // manual rate, a reserve on an account of another currency would read as amounts in the fund currency).
            migrationBuilder.Sql(@"
DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM funds.fund_allocations fa JOIN funds.funds f ON f.id = fa.fund_id
               WHERE fa.account_id <> fa.wallet_id OR fa.currency_id <> f.currency_id)
       OR EXISTS (SELECT 1 FROM funds.fund_spendings fs JOIN funds.funds f ON f.id = fs.fund_id
                  WHERE fs.account_id <> fs.wallet_id OR fs.currency_id <> f.currency_id OR fs.manual_rate IS NOT NULL)
       OR EXISTS (SELECT 1 FROM funds.fund_linked_releases WHERE account_id <> wallet_id)
    THEN
        RAISE EXCEPTION 'AllocationsPerAccount cannot be reverted: per-account data (other accounts, currencies, manual rates) would be lost.';
    END IF;
END $$;");

            migrationBuilder.DropCheckConstraint(
                name: "ck_fund_spendings_manual_rate_positive",
                schema: "funds",
                table: "fund_spendings");

            migrationBuilder.DropIndex(
                name: "ux_fund_linked_releases_fund_operation_account",
                schema: "funds",
                table: "fund_linked_releases");

            migrationBuilder.DropIndex(
                name: "ix_fund_allocations_account",
                schema: "funds",
                table: "fund_allocations");

            migrationBuilder.DropIndex(
                name: "ux_fund_allocations_fund_account",
                schema: "funds",
                table: "fund_allocations");

            migrationBuilder.DropColumn(
                name: "account_id",
                schema: "funds",
                table: "fund_spendings");

            migrationBuilder.DropColumn(
                name: "currency_id",
                schema: "funds",
                table: "fund_spendings");

            migrationBuilder.DropColumn(
                name: "manual_rate",
                schema: "funds",
                table: "fund_spendings");

            migrationBuilder.DropColumn(
                name: "account_id",
                schema: "funds",
                table: "fund_linked_releases");

            migrationBuilder.DropColumn(
                name: "account_id",
                schema: "funds",
                table: "fund_allocations");

            migrationBuilder.DropColumn(
                name: "currency_id",
                schema: "funds",
                table: "fund_allocations");

            migrationBuilder.CreateIndex(
                name: "ux_fund_linked_releases_fund_operation_wallet",
                schema: "funds",
                table: "fund_linked_releases",
                columns: new[] { "fund_id", "operation_id", "wallet_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_fund_allocations_fund_wallet",
                schema: "funds",
                table: "fund_allocations",
                columns: new[] { "fund_id", "wallet_id" },
                unique: true);
        }

        private static void AlterToNotNull(MigrationBuilder migrationBuilder, string table, string column) =>
            migrationBuilder.AlterColumn<Guid>(
                name: column,
                schema: "funds",
                table: table,
                type: "uuid",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);
    }
}
