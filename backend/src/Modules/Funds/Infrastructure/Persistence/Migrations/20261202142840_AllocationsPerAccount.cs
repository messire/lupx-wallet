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
    /// three tables. Down reverts the schema only (and fails if a fund meanwhile got allocations on two accounts of one
    /// wallet — the per-wallet unique index cannot hold them).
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
