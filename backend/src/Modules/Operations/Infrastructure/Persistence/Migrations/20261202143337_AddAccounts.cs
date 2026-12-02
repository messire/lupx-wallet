using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LupexWallet.Operations.Infrastructure.Migrations
{
    /// <summary>
    /// Stage 2 — accounts (ADR-0012, ADR-0013 §2, §5, §7): operations.account_id (account C), the table
    /// operation_spill_parts, and on transfers source/target_account_id, target_amount, target_currency_id.
    ///
    /// The new columns are added nullable, filled by <see cref="OperationsAccountsTransfer.Sql"/> (account_id = wallet_id:
    /// the account of a migrated wallet has the wallet's id; target_amount = amount; target_currency_id = currency_id)
    /// and only then made NOT NULL. The unique index of a stated balance moves from (wallet, date) to (account, date),
    /// the CHECK of distinct transfer ends — from wallets to accounts (a transfer between two accounts of one wallet is
    /// allowed now). Nothing is deleted: wallet_id, transfers.amount/currency_id stay (denormalization).
    ///
    /// Down fails while data exists that the old schema cannot hold (spill parts, an operation off its wallet's
    /// migrated account, a transfer within one wallet or between currencies); otherwise it restores the old schema.
    /// </summary>
    public partial class AddAccounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "account_id",
                schema: "operations",
                table: "operations",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "source_account_id",
                schema: "operations",
                table: "transfers",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "target_account_id",
                schema: "operations",
                table: "transfers",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "target_amount",
                schema: "operations",
                table: "transfers",
                type: "numeric",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "target_currency_id",
                schema: "operations",
                table: "transfers",
                type: "uuid",
                nullable: true);

            migrationBuilder.Sql(OperationsAccountsTransfer.Sql);

            // The UPDATEs queue the checks of the deferrable foreign keys between operations and transfers; PostgreSQL
            // refuses to ALTER a table with pending trigger events, so the checks run now, within this transaction.
            migrationBuilder.Sql("SET CONSTRAINTS ALL IMMEDIATE;");

            migrationBuilder.AlterColumn<Guid>(
                name: "account_id",
                schema: "operations",
                table: "operations",
                type: "uuid",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "source_account_id",
                schema: "operations",
                table: "transfers",
                type: "uuid",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "target_account_id",
                schema: "operations",
                table: "transfers",
                type: "uuid",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "target_amount",
                schema: "operations",
                table: "transfers",
                type: "numeric",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric",
                oldNullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "target_currency_id",
                schema: "operations",
                table: "transfers",
                type: "uuid",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.CreateTable(
                name: "operation_spill_parts",
                schema: "operations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    operation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    currency_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric", nullable: false),
                    covered_amount = table.Column<decimal>(type: "numeric", nullable: false),
                    rate = table.Column<decimal>(type: "numeric", nullable: false),
                    is_manual_rate = table.Column<bool>(type: "boolean", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_operation_spill_parts", x => x.id);
                    table.CheckConstraint("ck_operation_spill_parts_amount_negative", "amount < 0");
                    table.CheckConstraint("ck_operation_spill_parts_covered_positive", "covered_amount > 0");
                    table.CheckConstraint("ck_operation_spill_parts_rate_positive", "rate > 0");
                    table.ForeignKey(
                        name: "fk_operation_spill_parts_operations_operation_id",
                        column: x => x.operation_id,
                        principalSchema: "operations",
                        principalTable: "operations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_operation_spill_parts_account",
                schema: "operations",
                table: "operation_spill_parts",
                column: "account_id");

            migrationBuilder.CreateIndex(
                name: "ux_operation_spill_parts_operation_account",
                schema: "operations",
                table: "operation_spill_parts",
                columns: new[] { "operation_id", "account_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_operations_account_date",
                schema: "operations",
                table: "operations",
                columns: new[] { "account_id", "operation_date" });

            // The account of a migrated wallet has the wallet's id, so (account, date) is as unique as (wallet, date) was.
            migrationBuilder.CreateIndex(
                name: "ux_operations_account_correction_date",
                schema: "operations",
                table: "operations",
                columns: new[] { "account_id", "operation_date" },
                unique: true,
                filter: "is_correction");

            migrationBuilder.DropIndex(
                name: "ux_operations_wallet_correction_date",
                schema: "operations",
                table: "operations");

            migrationBuilder.CreateIndex(
                name: "ix_transfers_source_account",
                schema: "operations",
                table: "transfers",
                column: "source_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_transfers_target_account",
                schema: "operations",
                table: "transfers",
                column: "target_account_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_transfers_distinct_accounts",
                schema: "operations",
                table: "transfers",
                sql: "source_account_id <> target_account_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_transfers_target_amount_positive",
                schema: "operations",
                table: "transfers",
                sql: "target_amount > 0");

            migrationBuilder.DropCheckConstraint(
                name: "ck_transfers_distinct_wallets",
                schema: "operations",
                table: "transfers");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM operations.operation_spill_parts)
       OR EXISTS (SELECT 1 FROM operations.operations WHERE account_id <> wallet_id)
       OR EXISTS (SELECT 1 FROM operations.transfers
                  WHERE source_wallet_id = target_wallet_id OR target_amount <> amount OR target_currency_id <> currency_id)
       OR EXISTS (SELECT 1 FROM operations.operations WHERE is_correction
                  GROUP BY wallet_id, operation_date HAVING count(*) > 1)
    THEN
        RAISE EXCEPTION 'AddAccounts cannot be reverted: accounts data (spill parts, several accounts, conversions) would be lost.';
    END IF;
END $$;");

            migrationBuilder.CreateIndex(
                name: "ux_operations_wallet_correction_date",
                schema: "operations",
                table: "operations",
                columns: new[] { "wallet_id", "operation_date" },
                unique: true,
                filter: "is_correction");

            migrationBuilder.AddCheckConstraint(
                name: "ck_transfers_distinct_wallets",
                schema: "operations",
                table: "transfers",
                sql: "source_wallet_id <> target_wallet_id");

            migrationBuilder.DropTable(
                name: "operation_spill_parts",
                schema: "operations");

            migrationBuilder.DropIndex(
                name: "ix_transfers_source_account",
                schema: "operations",
                table: "transfers");

            migrationBuilder.DropIndex(
                name: "ix_transfers_target_account",
                schema: "operations",
                table: "transfers");

            migrationBuilder.DropCheckConstraint(
                name: "ck_transfers_distinct_accounts",
                schema: "operations",
                table: "transfers");

            migrationBuilder.DropCheckConstraint(
                name: "ck_transfers_target_amount_positive",
                schema: "operations",
                table: "transfers");

            migrationBuilder.DropIndex(
                name: "ix_operations_account_date",
                schema: "operations",
                table: "operations");

            migrationBuilder.DropIndex(
                name: "ux_operations_account_correction_date",
                schema: "operations",
                table: "operations");

            migrationBuilder.DropColumn(
                name: "source_account_id",
                schema: "operations",
                table: "transfers");

            migrationBuilder.DropColumn(
                name: "target_account_id",
                schema: "operations",
                table: "transfers");

            migrationBuilder.DropColumn(
                name: "target_amount",
                schema: "operations",
                table: "transfers");

            migrationBuilder.DropColumn(
                name: "target_currency_id",
                schema: "operations",
                table: "transfers");

            migrationBuilder.DropColumn(
                name: "account_id",
                schema: "operations",
                table: "operations");
        }
    }
}
