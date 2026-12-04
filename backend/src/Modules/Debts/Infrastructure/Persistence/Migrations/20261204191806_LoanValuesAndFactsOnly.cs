using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LupexWallet.Debts.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Issue #46 (docs/PROGRESS.md, П46.2 Р5, Р9; П46.4 item 4; ADR-0014 §8 — expand only, nothing is dropped; the
    /// historical debts.debts / debts.debt_repayments stay too):
    /// <list type="bullet">
    /// <item><c>loan_schedule_items</c> become values of the loan keyed by (loan_id, position); id becomes nullable and
    /// unmapped. Duplicate positions inside a loan (none are expected: the schedule is always written 0..n−1) are
    /// renumbered first by (due_date, position, id) — check V9.</item>
    /// <item><c>loan_payments</c>: the copies of the operation (wallet_id, amount, payment_date) and id become nullable and
    /// unmapped — the values are read from the transaction facts; the key moves to operation_id (it was unique already);
    /// the amount CHECK becomes <c>amount IS NULL OR amount &gt; 0</c>.</item>
    /// </list>
    /// Down restores the previous schema; it refills the copies of a payment linked after this migration from its
    /// transaction (<c>operations.transactions</c> and the Main posting) or, failing that, from <c>operations.operations</c>,
    /// and fails (RAISE EXCEPTION, nothing changed) when a
    /// payment still has no copies (ADR-0014 §8: a rollback is correct only until the new version writes data).
    /// </summary>
    public partial class LoanValuesAndFactsOnly : Migration
    {
        private static readonly string[] PaymentCopies = ["id", "wallet_id", "amount", "payment_date"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ---- loan_schedule_items: values keyed by (loan_id, position) ----
            migrationBuilder.Sql("""
                WITH duplicated AS (
                    SELECT loan_id FROM debts.loan_schedule_items GROUP BY loan_id, position HAVING count(*) > 1
                ),
                renumbered AS (
                    SELECT i.id, row_number() OVER (PARTITION BY i.loan_id ORDER BY i.due_date, i.position, i.id) - 1 AS position
                    FROM debts.loan_schedule_items i
                    WHERE i.loan_id IN (SELECT loan_id FROM duplicated)
                )
                UPDATE debts.loan_schedule_items i
                SET position = r.position
                FROM renumbered r
                WHERE r.id = i.id AND i.position <> r.position;
                """);

            migrationBuilder.DropPrimaryKey(
                name: "pk_loan_schedule_items",
                schema: "debts",
                table: "loan_schedule_items");

            migrationBuilder.Sql("ALTER TABLE debts.loan_schedule_items ALTER COLUMN id DROP NOT NULL;");

            migrationBuilder.AddPrimaryKey(
                name: "pk_loan_schedule_items",
                schema: "debts",
                table: "loan_schedule_items",
                columns: new[] { "loan_id", "position" });

            // ---- loan_payments: facts only, key = operation_id ----
            migrationBuilder.DropPrimaryKey(
                name: "pk_loan_payments",
                schema: "debts",
                table: "loan_payments");

            migrationBuilder.DropIndex(
                name: "ux_loan_payments_operation",
                schema: "debts",
                table: "loan_payments");

            migrationBuilder.DropCheckConstraint(
                name: "ck_loan_payments_amount_positive",
                schema: "debts",
                table: "loan_payments");

            foreach (var column in PaymentCopies)
            {
                migrationBuilder.Sql($"ALTER TABLE debts.loan_payments ALTER COLUMN {column} DROP NOT NULL;");
            }

            migrationBuilder.Sql(
                "ALTER TABLE debts.loan_payments ADD CONSTRAINT ck_loan_payments_amount_positive CHECK (amount IS NULL OR amount > 0);");

            migrationBuilder.AddPrimaryKey(
                name: "pk_loan_payments",
                schema: "debts",
                table: "loan_payments",
                column: "operation_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Copies of the payments linked after Up: from the transaction and its Main posting (the actual schema of
            // Operations since UnifiedTransactions, issue #46 S1), then from the old operations table for what is left.
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF to_regclass('operations.transactions') IS NOT NULL THEN
                        UPDATE debts.loan_payments lp
                        SET wallet_id = COALESCE(lp.wallet_id, m.wallet_id),
                            amount = COALESCE(lp.amount, t.amount),
                            payment_date = COALESCE(lp.payment_date, t.operation_date)
                        FROM operations.transactions t
                        JOIN operations.postings m ON m.transaction_id = t.id AND m.role = 'Main'
                        WHERE t.id = lp.operation_id
                          AND (lp.wallet_id IS NULL OR lp.amount IS NULL OR lp.payment_date IS NULL);
                    END IF;

                    IF to_regclass('operations.operations') IS NOT NULL THEN
                        UPDATE debts.loan_payments p
                        SET wallet_id = COALESCE(p.wallet_id, o.wallet_id),
                            amount = COALESCE(p.amount, o.amount),
                            payment_date = COALESCE(p.payment_date, o.operation_date)
                        FROM operations.operations o
                        WHERE o.id = p.operation_id
                          AND (p.wallet_id IS NULL OR p.amount IS NULL OR p.payment_date IS NULL);
                    END IF;

                    IF EXISTS (
                        SELECT 1 FROM debts.loan_payments
                        WHERE wallet_id IS NULL OR amount IS NULL OR payment_date IS NULL) THEN
                        RAISE EXCEPTION 'LoanValuesAndFactsOnly cannot be reverted: a loan payment has no copy of its operation (linked by the new version)';
                    END IF;

                    UPDATE debts.loan_payments SET id = gen_random_uuid() WHERE id IS NULL;
                    UPDATE debts.loan_schedule_items SET id = gen_random_uuid() WHERE id IS NULL;
                END $$;
                """);

            // ---- loan_payments ----
            migrationBuilder.DropPrimaryKey(
                name: "pk_loan_payments",
                schema: "debts",
                table: "loan_payments");

            migrationBuilder.DropCheckConstraint(
                name: "ck_loan_payments_amount_positive",
                schema: "debts",
                table: "loan_payments");

            foreach (var column in PaymentCopies)
            {
                migrationBuilder.Sql($"ALTER TABLE debts.loan_payments ALTER COLUMN {column} SET NOT NULL;");
            }

            migrationBuilder.AddCheckConstraint(
                name: "ck_loan_payments_amount_positive",
                schema: "debts",
                table: "loan_payments",
                sql: "amount > 0");

            migrationBuilder.AddPrimaryKey(
                name: "pk_loan_payments",
                schema: "debts",
                table: "loan_payments",
                column: "id");

            migrationBuilder.CreateIndex(
                name: "ux_loan_payments_operation",
                schema: "debts",
                table: "loan_payments",
                column: "operation_id",
                unique: true);

            // ---- loan_schedule_items ----
            migrationBuilder.DropPrimaryKey(
                name: "pk_loan_schedule_items",
                schema: "debts",
                table: "loan_schedule_items");

            migrationBuilder.Sql("ALTER TABLE debts.loan_schedule_items ALTER COLUMN id SET NOT NULL;");

            migrationBuilder.AddPrimaryKey(
                name: "pk_loan_schedule_items",
                schema: "debts",
                table: "loan_schedule_items",
                column: "id");
        }
    }
}
