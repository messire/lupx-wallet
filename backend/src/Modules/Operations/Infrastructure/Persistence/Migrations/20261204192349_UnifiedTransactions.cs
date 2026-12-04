using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LupexWallet.Operations.Infrastructure.Migrations
{
    /// <summary>
    /// Issue #46, ADR-0014 (expand + backfill): the financial transaction with postings — operations.transactions and
    /// operations.postings — filled from operations.operations, operation_spill_parts and transfers by
    /// <see cref="OperationsUnifiedTransactionsBackfill.Sql"/> with the same ids (an operation and a correction keep their
    /// id as transaction and Main posting; a spill part — as a Spill posting; a transfer — as the transaction, its legs —
    /// as its two postings). The old tables stay untouched and are no longer mapped: dropping them is a separate
    /// contract migration after the owner's consent (question 1, П46.7). Down drops the new tables only and fails (data-loss guard)
    /// when the new version has written a record absent from or newer than the old tables. Deploy window: backend/scripts/issue46-catchup.sql,
    /// then backend/scripts/issue46-verify.sql.
    /// </summary>
    public partial class UnifiedTransactions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "transactions",
                schema: "operations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    operation_type_id = table.Column<Guid>(type: "uuid", nullable: true),
                    amount = table.Column<decimal>(type: "numeric", nullable: false),
                    currency_id = table.Column<Guid>(type: "uuid", nullable: false),
                    stated_balance_amount = table.Column<decimal>(type: "numeric", nullable: true),
                    operation_date = table.Column<DateOnly>(type: "date", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_transactions", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_transactions_operation_type",
                schema: "operations",
                table: "transactions",
                column: "operation_type_id");

            migrationBuilder.CreateTable(
                name: "postings",
                schema: "operations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    role = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    wallet_id = table.Column<Guid>(type: "uuid", nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    currency_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    covered_amount = table.Column<decimal>(type: "numeric", nullable: true),
                    rate = table.Column<decimal>(type: "numeric", nullable: true),
                    is_manual_rate = table.Column<bool>(type: "boolean", nullable: false),
                    operation_date = table.Column<DateOnly>(type: "date", nullable: false),
                    transaction_kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    transaction_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_postings", x => x.id);
                    table.CheckConstraint("ck_postings_rate", "(role IN ('Spill', 'TransferTarget')) = (rate IS NOT NULL)");
                    table.CheckConstraint("ck_postings_role", "role IN ('Main', 'Spill', 'TransferSource', 'TransferTarget')");
                    table.CheckConstraint("ck_postings_spill", "(role = 'Spill') = (covered_amount IS NOT NULL) AND (role <> 'Spill' OR (amount < 0 AND covered_amount > 0 AND rate > 0))");
                    table.CheckConstraint("ck_postings_transaction_kind", "transaction_kind IN ('Income', 'Expense', 'Transfer', 'DeltaAdjustment', 'StatedBalanceCorrection')");
                    table.CheckConstraint("ck_postings_transfer_source_negative", "role <> 'TransferSource' OR amount < 0");
                    table.CheckConstraint("ck_postings_transfer_target_positive", "role <> 'TransferTarget' OR (amount > 0 AND rate > 0)");
                    table.ForeignKey(
                        name: "fk_postings_transactions_transaction_id",
                        column: x => x.transaction_id,
                        principalSchema: "operations",
                        principalTable: "transactions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_transactions_date",
                schema: "operations",
                table: "transactions",
                column: "operation_date");

            migrationBuilder.AddCheckConstraint(
                name: "ck_transactions_amount_positive",
                schema: "operations",
                table: "transactions",
                sql: "kind NOT IN ('Income', 'Expense', 'Transfer') OR amount > 0");

            migrationBuilder.AddCheckConstraint(
                name: "ck_transactions_correction_not_deleted",
                schema: "operations",
                table: "transactions",
                sql: "kind <> 'StatedBalanceCorrection' OR deleted_at IS NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_transactions_kind",
                schema: "operations",
                table: "transactions",
                sql: "kind IN ('Income', 'Expense', 'Transfer', 'DeltaAdjustment', 'StatedBalanceCorrection')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_transactions_operation_type",
                schema: "operations",
                table: "transactions",
                sql: "(kind IN ('Transfer', 'StatedBalanceCorrection')) = (operation_type_id IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_transactions_stated_balance",
                schema: "operations",
                table: "transactions",
                sql: "(kind = 'StatedBalanceCorrection') = (stated_balance_amount IS NOT NULL)");

            migrationBuilder.CreateIndex(
                name: "ix_postings_account_date",
                schema: "operations",
                table: "postings",
                columns: new[] { "account_id", "operation_date" });

            migrationBuilder.CreateIndex(
                name: "ix_postings_wallet_date",
                schema: "operations",
                table: "postings",
                columns: new[] { "wallet_id", "operation_date" });

            migrationBuilder.CreateIndex(
                name: "ux_postings_correction_account_date",
                schema: "operations",
                table: "postings",
                columns: new[] { "account_id", "operation_date", "transaction_kind" },
                unique: true,
                filter: "role = 'Main' AND transaction_kind = 'StatedBalanceCorrection'");

            migrationBuilder.CreateIndex(
                name: "ux_postings_transaction_account",
                schema: "operations",
                table: "postings",
                columns: new[] { "transaction_id", "account_id" },
                unique: true);

            // Backfill from the pre-#46 tables (kept as they are), ids preserved (ADR-0014 §5).
            migrationBuilder.Sql(OperationsUnifiedTransactionsBackfill.Sql);
        }

        private const string DownGuardSql = @"
DO $$
DECLARE
    diverged bigint;
BEGIN
    SELECT count(*) INTO diverged
    FROM operations.transactions t
    WHERE CASE WHEN t.kind = 'Transfer' THEN
              NOT EXISTS (SELECT 1 FROM operations.transfers tr
                          WHERE tr.id = t.id AND tr.deleted_at IS NOT DISTINCT FROM t.deleted_at)
          ELSE
              NOT EXISTS (SELECT 1 FROM operations.operations o
                          WHERE o.id = t.id AND o.transfer_id IS NULL
                            AND o.updated_at = t.updated_at
                            AND o.deleted_at IS NOT DISTINCT FROM t.deleted_at)
          END;

    IF diverged > 0 THEN
        RAISE EXCEPTION 'Cannot revert UnifiedTransactions: % record(s) of operations.transactions were written by the new version (operations, transfers, stated balances) and are absent from the pre-#46 tables; reverting would lose them.', diverged;
    END IF;

    -- The other way round: a stated-balance correction physically removed by the new version (with its account or wallet)
    -- would come back from the old table for an account that no longer exists (review S7, NOTE 2).
    SELECT count(*) INTO diverged
    FROM operations.operations o
    WHERE o.is_correction
      AND NOT EXISTS (SELECT 1 FROM operations.transactions t WHERE t.id = o.id);

    IF diverged > 0 THEN
        RAISE EXCEPTION 'Cannot revert UnifiedTransactions: % stated-balance correction(s) were removed by the new version together with their account or wallet and would come back from operations.operations.', diverged;
    END IF;
END $$;";

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The pre-#46 tables were not touched by Up. Going back is safe only while the new version has written nothing:
            // a record absent from the old tables or changed after the backfill would be lost, so the guard fails instead.
            migrationBuilder.Sql(DownGuardSql);

            migrationBuilder.DropTable(
                name: "postings",
                schema: "operations");

            migrationBuilder.DropTable(
                name: "transactions",
                schema: "operations");
        }
    }
}
