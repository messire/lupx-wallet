using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LupexWallet.BalanceHistory.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Stage 2 (ADR-0012 М13, ADR-0013 §8): snapshots per account. Adds account_id (nullable), fills it with
    /// <see cref="SnapshotsPerAccountTransfer.Sql"/> (account_id = wallet_id), makes it NOT NULL and moves the
    /// primary key from (wallet_id, snapshot_date) to (account_id, snapshot_date). wallet_id and every row stay.
    /// The order matters on a populated table: the generated version (NOT NULL with the default empty uuid,
    /// then the new key) would fail on two wallets with the same date.
    /// </summary>
    public partial class SnapshotsPerAccount : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "account_id",
                schema: "balance_history",
                table: "balance_snapshots",
                type: "uuid",
                nullable: true);

            migrationBuilder.Sql(SnapshotsPerAccountTransfer.Sql);

            migrationBuilder.AlterColumn<Guid>(
                name: "account_id",
                schema: "balance_history",
                table: "balance_snapshots",
                type: "uuid",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.DropPrimaryKey(
                name: "pk_balance_snapshots",
                schema: "balance_history",
                table: "balance_snapshots");

            migrationBuilder.AddPrimaryKey(
                name: "pk_balance_snapshots",
                schema: "balance_history",
                table: "balance_snapshots",
                columns: new[] { "account_id", "snapshot_date" });
        }

        /// <summary>
        /// Back to the per-wallet key. Fails (by design, nothing is merged or lost silently) if a wallet already
        /// has snapshots of several accounts on one date.
        /// </summary>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropPrimaryKey(
                name: "pk_balance_snapshots",
                schema: "balance_history",
                table: "balance_snapshots");

            migrationBuilder.AddPrimaryKey(
                name: "pk_balance_snapshots",
                schema: "balance_history",
                table: "balance_snapshots",
                columns: new[] { "wallet_id", "snapshot_date" });

            migrationBuilder.DropColumn(
                name: "account_id",
                schema: "balance_history",
                table: "balance_snapshots");
        }
    }
}
