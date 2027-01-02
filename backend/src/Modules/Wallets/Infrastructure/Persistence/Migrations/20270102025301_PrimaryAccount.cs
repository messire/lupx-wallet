using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LupexWallet.Wallets.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// ADR-0032 §1, §5 (issue #156): the primary account of a wallet. Add-only: a new column wallets.primary_account_id,
    /// a unique index accounts (wallet_id, id, currency_id) and the deferrable FK fk_wallets_primary_account
    /// (id, primary_account_id, display_currency_id) → accounts (wallet_id, id, currency_id), which keeps the primary account
    /// inside its wallet and the wallet currency (display_currency_id, kept as a denormalized copy) equal to its currency.
    /// <para>
    /// Data (§5): the primary account is the active account in the former display currency, otherwise the first created active
    /// account — the original account with the wallet id first, then by created_at and id. A wallet without an active account
    /// stops the migration before anything is written (no fictitious accounts); the exception lists the wallet ids. The wallets
    /// whose currency changes are reported by RAISE NOTICE (the same rows as <see cref="CurrencyChangeReportSql"/>, which can be
    /// run before the migration; docs/architecture/adr/0032-wallet-reserves.md, «Реализация»).
    /// </para>
    /// <para>
    /// Down drops the column, the index and the FK; display_currency_id keeps the currency of the primary account, which is a
    /// valid display currency of the old schema, so the rollback loses nothing but the primary account choice itself (Up
    /// derives it again from the currency).
    /// </para>
    /// </summary>
    public partial class PrimaryAccount : Migration
    {
        /// <summary>The primary account chosen for each wallet with an active account (ADR-0032 §5).</summary>
        public const string ChosenPrimaryAccountsSql = """
            SELECT DISTINCT ON (w.id) w.id AS wallet_id, a.id AS account_id, a.currency_id
            FROM wallets.wallets w
            JOIN wallets.accounts a ON a.wallet_id = w.id AND NOT a.is_archived
            ORDER BY w.id, (a.currency_id = w.display_currency_id) DESC, (a.id = w.id) DESC, a.created_at, a.id
            """;

        /// <summary>
        /// The report of the wallets whose currency changes (ADR-0032 §5): run against the data before the migration, it lists
        /// the wallet, its former display currency and the currency and id of the account that becomes primary.
        /// </summary>
        public const string CurrencyChangeReportSql = $"""
            SELECT w.id AS wallet_id, w.name AS wallet_name, w.display_currency_id AS old_currency_id,
                   c.currency_id AS new_currency_id, c.account_id AS primary_account_id
            FROM wallets.wallets w
            JOIN ({ChosenPrimaryAccountsSql}) c ON c.wallet_id = w.id
            WHERE c.currency_id <> w.display_currency_id
            ORDER BY w.id
            """;

        /// <summary>The wallets without an active account — the migration stops on them (ADR-0032 §5).</summary>
        public const string WalletsWithoutActiveAccountSql = """
            SELECT w.id
            FROM wallets.wallets w
            WHERE NOT EXISTS (SELECT 1 FROM wallets.accounts a WHERE a.wallet_id = w.id AND NOT a.is_archived)
            ORDER BY w.id
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Checked first, before any write: no fictitious accounts are created (ADR-0032 §5).
            migrationBuilder.Sql($"""
                DO $$
                DECLARE
                    problem_ids text;
                    report record;
                BEGIN
                    SELECT string_agg(id::text, ', ') INTO problem_ids FROM ({WalletsWithoutActiveAccountSql}) p;
                    IF problem_ids IS NOT NULL THEN
                        RAISE EXCEPTION 'PrimaryAccount (ADR-0032 §5): wallets without an active account: %', problem_ids
                            USING HINT = 'Unarchive or add an account of these wallets, then run the migration again.';
                    END IF;

                    FOR report IN {CurrencyChangeReportSql} LOOP
                        RAISE NOTICE 'PrimaryAccount (ADR-0032 §5): wallet % (%) currency % -> % (primary account %)',
                            report.wallet_id, report.wallet_name, report.old_currency_id, report.new_currency_id, report.primary_account_id;
                    END LOOP;
                END $$;
                """);

            migrationBuilder.AddColumn<Guid>(
                name: "primary_account_id",
                schema: "wallets",
                table: "wallets",
                type: "uuid",
                nullable: true);

            migrationBuilder.Sql($"""
                UPDATE wallets.wallets w
                SET primary_account_id = c.account_id,
                    display_currency_id = c.currency_id
                FROM ({ChosenPrimaryAccountsSql}) c
                WHERE c.wallet_id = w.id;
                """);

            migrationBuilder.AlterColumn<Guid>(
                name: "primary_account_id",
                schema: "wallets",
                table: "wallets",
                type: "uuid",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "ux_accounts_wallet_id_currency",
                schema: "wallets",
                table: "accounts",
                columns: new[] { "wallet_id", "id", "currency_id" },
                unique: true);

            // Deferred: EF inserts a new wallet before its first account and switches the primary account before it deletes the
            // old one; the check runs at commit.
            migrationBuilder.Sql("""
                ALTER TABLE wallets.wallets
                    ADD CONSTRAINT fk_wallets_primary_account
                    FOREIGN KEY (id, primary_account_id, display_currency_id)
                    REFERENCES wallets.accounts (wallet_id, id, currency_id)
                    DEFERRABLE INITIALLY DEFERRED;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("ALTER TABLE wallets.wallets DROP CONSTRAINT IF EXISTS fk_wallets_primary_account;");

            migrationBuilder.DropIndex(
                name: "ux_accounts_wallet_id_currency",
                schema: "wallets",
                table: "accounts");

            migrationBuilder.DropColumn(
                name: "primary_account_id",
                schema: "wallets",
                table: "wallets");
        }
    }
}
