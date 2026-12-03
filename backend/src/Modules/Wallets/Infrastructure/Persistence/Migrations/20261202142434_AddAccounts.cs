using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LupexWallet.Wallets.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Stage 2 (ADR-0012 §1, М5; ADR-0013 §1, §2): accounts of a wallet (wallets.accounts) and the display currency
    /// (wallets.display_currency_id), then the data transfer <see cref="WalletsToAccountsTransfer"/> (one account with
    /// the wallet id per wallet, display currency = wallet currency), then display_currency_id NOT NULL.
    /// Nothing is dropped: currency_id, initial_balance_amount and current_balance_amount are no longer mapped and
    /// only lose NOT NULL (new wallets leave them empty); they stay as a snapshot until the owner approves dropping
    /// them. Only the index ix_wallets_currency is dropped (no data). Down fails (RAISE EXCEPTION) while data of several
    /// accounts exists (a second or archived account, an account with its own id, a wallet without an account, a display
    /// currency other than the account's); otherwise it copies the single account back into the legacy columns, so no
    /// balance changed after the migration is lost (review W3 R1), and reverts the schema.
    /// </summary>
    public partial class AddAccounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_wallets_currency",
                schema: "wallets",
                table: "wallets");

            migrationBuilder.AlterColumn<Guid>(
                name: "currency_id",
                schema: "wallets",
                table: "wallets",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AlterColumn<decimal>(
                name: "initial_balance_amount",
                schema: "wallets",
                table: "wallets",
                type: "numeric",
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "numeric");

            migrationBuilder.AlterColumn<decimal>(
                name: "current_balance_amount",
                schema: "wallets",
                table: "wallets",
                type: "numeric",
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "numeric");

            migrationBuilder.AddColumn<Guid>(
                name: "display_currency_id",
                schema: "wallets",
                table: "wallets",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "accounts",
                schema: "wallets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    wallet_id = table.Column<Guid>(type: "uuid", nullable: false),
                    currency_id = table.Column<Guid>(type: "uuid", nullable: false),
                    accounting_start_date = table.Column<DateOnly>(type: "date", nullable: false),
                    is_archived = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    current_balance_amount = table.Column<decimal>(type: "numeric", nullable: false),
                    initial_balance_amount = table.Column<decimal>(type: "numeric", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_accounts", x => x.id);
                    table.ForeignKey(
                        name: "fk_accounts_wallets_wallet_id",
                        column: x => x.wallet_id,
                        principalSchema: "wallets",
                        principalTable: "wallets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_accounts_currency",
                schema: "wallets",
                table: "accounts",
                column: "currency_id");

            migrationBuilder.CreateIndex(
                name: "ux_accounts_wallet_currency",
                schema: "wallets",
                table: "accounts",
                columns: new[] { "wallet_id", "currency_id" },
                unique: true);

            migrationBuilder.Sql(WalletsToAccountsTransfer.Sql);

            migrationBuilder.AlterColumn<Guid>(
                name: "display_currency_id",
                schema: "wallets",
                table: "wallets",
                type: "uuid",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Review W3 R1: reverting must not lose stage 2 data silently. Data a single-currency wallet cannot hold (a
            // second account, an account with its own id, an archived account, a display currency other than the
            // account's) stops the rollback; otherwise the account is copied back into the legacy wallet columns, so the
            // balance changed after the migration is not rolled back to the snapshot of the migration day.
            migrationBuilder.Sql(@"
DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM wallets.accounts WHERE id <> wallet_id OR is_archived)
       OR EXISTS (SELECT 1 FROM wallets.accounts GROUP BY wallet_id HAVING count(*) > 1)
       OR EXISTS (SELECT 1 FROM wallets.wallets w
                  WHERE NOT EXISTS (SELECT 1 FROM wallets.accounts a WHERE a.wallet_id = w.id))
       OR EXISTS (SELECT 1 FROM wallets.wallets w JOIN wallets.accounts a ON a.id = w.id
                  WHERE w.display_currency_id <> a.currency_id)
    THEN
        RAISE EXCEPTION 'AddAccounts (wallets) cannot be reverted: accounts data (several accounts, archived accounts, display currencies) would be lost.';
    END IF;
END $$;

UPDATE wallets.wallets w
SET currency_id = a.currency_id,
    initial_balance_amount = a.initial_balance_amount,
    current_balance_amount = a.current_balance_amount,
    accounting_start_date = a.accounting_start_date
FROM wallets.accounts a
WHERE a.id = w.id;");

            migrationBuilder.DropTable(
                name: "accounts",
                schema: "wallets");

            migrationBuilder.DropColumn(
                name: "display_currency_id",
                schema: "wallets",
                table: "wallets");

            migrationBuilder.AlterColumn<Guid>(
                name: "currency_id",
                schema: "wallets",
                table: "wallets",
                type: "uuid",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "initial_balance_amount",
                schema: "wallets",
                table: "wallets",
                type: "numeric",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric",
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "current_balance_amount",
                schema: "wallets",
                table: "wallets",
                type: "numeric",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_wallets_currency",
                schema: "wallets",
                table: "wallets",
                column: "currency_id");
        }
    }
}
