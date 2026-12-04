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
        /// Rollback is valid only before the new version records an execution (ADR-0014 §8): rows written since have
        /// amount NULL, and SET NOT NULL fails on them instead of inventing a value.
        /// </remarks>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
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
