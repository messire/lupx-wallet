using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LupexWallet.ReferenceData.Infrastructure.Migrations
{
    /// <summary>
    /// Issue #46, ADR-0014 §2, docs/PROGRESS.md П46.4 п.1 — expand + backfill, nothing is dropped:
    /// <list type="bullet">
    /// <item><c>operation_types.behavior_kind text</c> is added and filled from <c>operation_behavior_kinds.code</c>
    /// (<c>Adjustment</c> → <c>DeltaAdjustment</c>), then made NOT NULL with CHECK <c>ck_operation_types_behavior_kind</c>.</item>
    /// <item>Types with the Transfer behavior (the system "Перевод" type of #45 and any created through the API) are
    /// deactivated: a transfer has no operation type any more. The rows stay — old transfer legs reference them.</item>
    /// <item><c>behavior_kind_id</c> becomes nullable and is no longer mapped; it keeps its FK and index, and the table
    /// <c>operation_behavior_kinds</c> stays untouched (removed by the contract migration, question 1 in П46.7).
    /// The Operations migration <c>UnifiedTransactions</c> reads the kind through the old FK as well.</item>
    /// </list>
    /// Idempotent on the data level; <see cref="Down"/> restores the old column from the codes.
    /// </summary>
    public partial class OperationBehaviorAsCode : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "behavior_kind",
                schema: "reference_data",
                table: "operation_types",
                type: "text",
                nullable: true);

            migrationBuilder.Sql(@"
UPDATE reference_data.operation_types t
SET behavior_kind = CASE k.code WHEN 'Adjustment' THEN 'DeltaAdjustment' ELSE k.code END
FROM reference_data.operation_behavior_kinds k
WHERE k.id = t.behavior_kind_id AND t.behavior_kind IS NULL;");

            // Every row has behavior_kind_id NOT NULL with an FK to the 4 seeded kinds, so nothing stays NULL;
            // if the data were corrupted, SET NOT NULL below fails the migration instead of guessing a behavior.
            migrationBuilder.AlterColumn<string>(
                name: "behavior_kind",
                schema: "reference_data",
                table: "operation_types",
                type: "text",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_operation_types_behavior_kind",
                schema: "reference_data",
                table: "operation_types",
                sql: "behavior_kind IN ('Income', 'Expense', 'DeltaAdjustment', 'Transfer')");

            migrationBuilder.Sql(@"
UPDATE reference_data.operation_types
SET is_active = false, updated_at = now()
WHERE behavior_kind = 'Transfer' AND is_active;");

            migrationBuilder.AlterColumn<System.Guid>(
                name: "behavior_kind_id",
                schema: "reference_data",
                table: "operation_types",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(System.Guid),
                oldType: "uuid");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Types created after Up have no behavior_kind_id: restore it from the code.
            migrationBuilder.Sql(@"
UPDATE reference_data.operation_types t
SET behavior_kind_id = k.id
FROM reference_data.operation_behavior_kinds k
WHERE t.behavior_kind_id IS NULL
  AND k.code = CASE t.behavior_kind WHEN 'DeltaAdjustment' THEN 'Adjustment' ELSE t.behavior_kind END;");

            migrationBuilder.AlterColumn<System.Guid>(
                name: "behavior_kind_id",
                schema: "reference_data",
                table: "operation_types",
                type: "uuid",
                nullable: false,
                oldClrType: typeof(System.Guid),
                oldType: "uuid",
                oldNullable: true);

            // The pre-#46 code needs an active system transfer type (#45); reactivate it if its name is free.
            migrationBuilder.Sql(@"
UPDATE reference_data.operation_types t
SET is_active = true, updated_at = now()
WHERE t.id = '5f3b0c1e-8a2d-4c6b-9e71-2d4a6f8b9c10' AND NOT t.is_active
  AND NOT EXISTS (
      SELECT 1 FROM reference_data.operation_types o
      WHERE o.is_active AND lower(o.name) = lower(t.name));");

            migrationBuilder.DropCheckConstraint(
                name: "ck_operation_types_behavior_kind",
                schema: "reference_data",
                table: "operation_types");

            migrationBuilder.DropColumn(
                name: "behavior_kind",
                schema: "reference_data",
                table: "operation_types");
        }
    }
}
