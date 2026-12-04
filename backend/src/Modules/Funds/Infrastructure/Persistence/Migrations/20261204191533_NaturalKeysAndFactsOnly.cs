using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LupexWallet.Funds.Infrastructure.Migrations
{
    /// <summary>
    /// Issue #46 (docs/PROGRESS.md, П46.2 Р5, Р7, Р8; П46.4 item 3; ADR-0014 §8 — expand only, nothing is dropped):
    /// <list type="bullet">
    /// <item><c>fund_spendings</c>: the copies of the operation (id, wallet_id, account_id, amount, currency_id,
    /// spending_date) become nullable and are no longer mapped — the values are read from the transaction facts; the new
    /// column manual_rate_currency_id keeps the currency a manual rate is given for (filled from currency_id for the
    /// existing spendings at a manual rate); the key moves to operation_id (it was unique already).</item>
    /// <item><c>fund_allocations</c>: the key moves to (fund_id, account_id) — the former unique index; id becomes
    /// nullable and unmapped.</item>
    /// <item><c>fund_linked_releases</c>: the key moves to (fund_id, operation_id, account_id) — the former unique index;
    /// id becomes nullable and unmapped. The released amount and the partial restore are unchanged.</item>
    /// </list>
    /// Duplicates cannot exist: each new key was a unique index before (check V9). Down restores the previous schema; it
    /// refills the copies of a spending linked after this migration from its transaction (<c>operations.transactions</c> and
    /// the Main posting) or, failing that, from <c>operations.operations</c>, and fails (RAISE EXCEPTION, nothing changed) when a spending still has no copies — a rollback is
    /// correct only until the new version writes data the old one cannot read (ADR-0014 §8).
    /// </summary>
    public partial class NaturalKeysAndFactsOnly : Migration
    {
        private static readonly string[] SpendingCopies = ["id", "wallet_id", "account_id", "amount", "currency_id", "spending_date"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ---- fund_spendings: facts only, the manual rate with its currency, key = operation_id ----
            migrationBuilder.AddColumn<Guid>(
                name: "manual_rate_currency_id",
                schema: "funds",
                table: "fund_spendings",
                type: "uuid",
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE funds.fund_spendings
                SET manual_rate_currency_id = currency_id
                WHERE manual_rate IS NOT NULL AND manual_rate_currency_id IS NULL;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "ck_fund_spendings_amount_positive",
                schema: "funds",
                table: "fund_spendings");

            migrationBuilder.DropPrimaryKey(
                name: "pk_fund_spendings",
                schema: "funds",
                table: "fund_spendings");

            migrationBuilder.DropIndex(
                name: "ux_fund_spendings_operation",
                schema: "funds",
                table: "fund_spendings");

            foreach (var column in SpendingCopies)
            {
                migrationBuilder.Sql($"ALTER TABLE funds.fund_spendings ALTER COLUMN {column} DROP NOT NULL;");
            }

            migrationBuilder.AddPrimaryKey(
                name: "pk_fund_spendings",
                schema: "funds",
                table: "fund_spendings",
                column: "operation_id");

            // ---- fund_allocations: key = (fund_id, account_id) ----
            migrationBuilder.DropPrimaryKey(
                name: "pk_fund_allocations",
                schema: "funds",
                table: "fund_allocations");

            migrationBuilder.DropIndex(
                name: "ux_fund_allocations_fund_account",
                schema: "funds",
                table: "fund_allocations");

            migrationBuilder.Sql("ALTER TABLE funds.fund_allocations ALTER COLUMN id DROP NOT NULL;");

            migrationBuilder.AddPrimaryKey(
                name: "pk_fund_allocations",
                schema: "funds",
                table: "fund_allocations",
                columns: new[] { "fund_id", "account_id" });

            // ---- fund_linked_releases: key = (fund_id, operation_id, account_id) ----
            migrationBuilder.DropPrimaryKey(
                name: "pk_fund_linked_releases",
                schema: "funds",
                table: "fund_linked_releases");

            migrationBuilder.DropIndex(
                name: "ux_fund_linked_releases_fund_operation_account",
                schema: "funds",
                table: "fund_linked_releases");

            migrationBuilder.Sql("ALTER TABLE funds.fund_linked_releases ALTER COLUMN id DROP NOT NULL;");

            migrationBuilder.AddPrimaryKey(
                name: "pk_fund_linked_releases",
                schema: "funds",
                table: "fund_linked_releases",
                columns: new[] { "fund_id", "operation_id", "account_id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Copies of the spendings linked after Up: from the transaction and its Main posting (the actual schema of
            // Operations since UnifiedTransactions, issue #46 S1), then from the old operations table for what is left.
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF to_regclass('operations.transactions') IS NOT NULL THEN
                        UPDATE funds.fund_spendings s
                        SET wallet_id = COALESCE(s.wallet_id, p.wallet_id),
                            account_id = COALESCE(s.account_id, p.account_id),
                            amount = COALESCE(s.amount, t.amount),
                            currency_id = COALESCE(s.currency_id, s.manual_rate_currency_id, t.currency_id),
                            spending_date = COALESCE(s.spending_date, t.operation_date)
                        FROM operations.transactions t
                        JOIN operations.postings p ON p.transaction_id = t.id AND p.role = 'Main'
                        WHERE t.id = s.operation_id
                          AND (s.wallet_id IS NULL OR s.account_id IS NULL OR s.amount IS NULL
                               OR s.currency_id IS NULL OR s.spending_date IS NULL);
                    END IF;

                    IF to_regclass('operations.operations') IS NOT NULL THEN
                        UPDATE funds.fund_spendings s
                        SET wallet_id = COALESCE(s.wallet_id, o.wallet_id),
                            account_id = COALESCE(s.account_id, o.account_id),
                            amount = COALESCE(s.amount, o.amount),
                            currency_id = COALESCE(s.currency_id, s.manual_rate_currency_id, o.currency_id),
                            spending_date = COALESCE(s.spending_date, o.operation_date)
                        FROM operations.operations o
                        WHERE o.id = s.operation_id
                          AND (s.wallet_id IS NULL OR s.account_id IS NULL OR s.amount IS NULL
                               OR s.currency_id IS NULL OR s.spending_date IS NULL);
                    END IF;

                    IF EXISTS (
                        SELECT 1 FROM funds.fund_spendings
                        WHERE wallet_id IS NULL OR account_id IS NULL OR amount IS NULL
                           OR currency_id IS NULL OR spending_date IS NULL) THEN
                        RAISE EXCEPTION 'NaturalKeysAndFactsOnly cannot be reverted: a fund spending has no copy of its operation (linked by the new version)';
                    END IF;

                    UPDATE funds.fund_spendings SET id = gen_random_uuid() WHERE id IS NULL;
                    UPDATE funds.fund_allocations SET id = gen_random_uuid() WHERE id IS NULL;
                    UPDATE funds.fund_linked_releases SET id = gen_random_uuid() WHERE id IS NULL;
                END $$;
                """);

            // ---- fund_linked_releases ----
            migrationBuilder.DropPrimaryKey(
                name: "pk_fund_linked_releases",
                schema: "funds",
                table: "fund_linked_releases");

            migrationBuilder.Sql("ALTER TABLE funds.fund_linked_releases ALTER COLUMN id SET NOT NULL;");

            migrationBuilder.AddPrimaryKey(
                name: "pk_fund_linked_releases",
                schema: "funds",
                table: "fund_linked_releases",
                column: "id");

            migrationBuilder.CreateIndex(
                name: "ux_fund_linked_releases_fund_operation_account",
                schema: "funds",
                table: "fund_linked_releases",
                columns: new[] { "fund_id", "operation_id", "account_id" },
                unique: true);

            // ---- fund_allocations ----
            migrationBuilder.DropPrimaryKey(
                name: "pk_fund_allocations",
                schema: "funds",
                table: "fund_allocations");

            migrationBuilder.Sql("ALTER TABLE funds.fund_allocations ALTER COLUMN id SET NOT NULL;");

            migrationBuilder.AddPrimaryKey(
                name: "pk_fund_allocations",
                schema: "funds",
                table: "fund_allocations",
                column: "id");

            migrationBuilder.CreateIndex(
                name: "ux_fund_allocations_fund_account",
                schema: "funds",
                table: "fund_allocations",
                columns: new[] { "fund_id", "account_id" },
                unique: true);

            // ---- fund_spendings ----
            migrationBuilder.DropPrimaryKey(
                name: "pk_fund_spendings",
                schema: "funds",
                table: "fund_spendings");

            foreach (var column in SpendingCopies)
            {
                migrationBuilder.Sql($"ALTER TABLE funds.fund_spendings ALTER COLUMN {column} SET NOT NULL;");
            }

            migrationBuilder.AddPrimaryKey(
                name: "pk_fund_spendings",
                schema: "funds",
                table: "fund_spendings",
                column: "id");

            migrationBuilder.CreateIndex(
                name: "ux_fund_spendings_operation",
                schema: "funds",
                table: "fund_spendings",
                column: "operation_id",
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_fund_spendings_amount_positive",
                schema: "funds",
                table: "fund_spendings",
                sql: "amount > 0");

            migrationBuilder.DropColumn(
                name: "manual_rate_currency_id",
                schema: "funds",
                table: "fund_spendings");
        }
    }
}
