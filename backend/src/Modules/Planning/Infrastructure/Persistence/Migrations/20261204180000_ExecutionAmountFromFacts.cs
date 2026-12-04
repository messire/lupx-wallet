using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LupexWallet.Planning.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Issue #46, Р5 (ADR-0014, docs/PROGRESS.md П46.4 п.5): an execution no longer stores a copy of the operation amount —
    /// the executed amount is read from the operation. The legacy column <c>occurrence_executions.amount</c> is kept
    /// (expand only, nothing is lost): it becomes nullable and is no longer mapped or written; its CHECK is dropped.
    /// Removing the column is a separate contract migration after the owner's decision (П46.7, ВОПРОС 1).
    /// </summary>
    public partial class ExecutionAmountFromFacts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_occurrence_executions_amount_positive",
                schema: "planning",
                table: "occurrence_executions");

            migrationBuilder.AlterColumn<decimal>(
                name: "amount",
                schema: "planning",
                table: "occurrence_executions",
                type: "numeric",
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "numeric");
        }

        /// <inheritdoc />
        /// <remarks>
        /// Executions recorded by the new version have amount NULL: Down refills it with the current amount of the
        /// operation from <c>operations.transactions</c> (the actual schema since UnifiedTransactions, issue #46 S1) or,
        /// failing that, from <c>operations.operations</c>; if an amount is still missing it fails with a clear message
        /// instead of inventing a value (ADR-0014 §8). The copy is unsigned, as the old column was (amount &gt; 0): an
        /// operation turned into a delta adjustment may have a negative amount (review S7, NOTE 4).
        /// </remarks>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF to_regclass('operations.transactions') IS NOT NULL THEN
                        UPDATE planning.occurrence_executions e
                        SET amount = abs(t.amount)
                        FROM operations.transactions t
                        WHERE t.id = e.operation_id AND e.amount IS NULL;
                    END IF;

                    IF to_regclass('operations.operations') IS NOT NULL THEN
                        UPDATE planning.occurrence_executions e
                        SET amount = abs(o.amount)
                        FROM operations.operations o
                        WHERE o.id = e.operation_id AND e.amount IS NULL;
                    END IF;

                    IF EXISTS (SELECT 1 FROM planning.occurrence_executions WHERE amount IS NULL) THEN
                        RAISE EXCEPTION 'ExecutionAmountFromFacts cannot be reverted: an execution has no amount and its operation is not found';
                    END IF;

                    IF EXISTS (SELECT 1 FROM planning.occurrence_executions WHERE amount <= 0) THEN
                        RAISE EXCEPTION 'ExecutionAmountFromFacts cannot be reverted: the operation of an execution has a zero amount (the old column requires amount > 0)';
                    END IF;
                END $$;
                """);

            migrationBuilder.AlterColumn<decimal>(
                name: "amount",
                schema: "planning",
                table: "occurrence_executions",
                type: "numeric",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric",
                oldNullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_occurrence_executions_amount_positive",
                schema: "planning",
                table: "occurrence_executions",
                sql: "amount > 0");
        }
    }
}
