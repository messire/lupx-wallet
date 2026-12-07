using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LupexWallet.ReferenceData.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// ADR-0018 (issue #65): hierarchy of operation types. Existing rows keep their id, behavior and activity and become
    /// roots (parent_id NULL); sort_order is deterministic — the position in (behavior_kind) by name, created_at, id.
    /// The global unique index of active names is replaced by the expression index of active siblings
    /// (behavior_kind, parent, lower(name)). No data is lost. Down fails on the restored global index if two active
    /// types share a name in different branches (then the duplicates have to be renamed first).
    /// </summary>
    public partial class OperationTypeHierarchy : Migration
    {
        /// <summary>Deterministic manual order of the former flat list: per behavior, by name, created_at, id (0-based).</summary>
        public const string SortOrderBackfillSql = """
            UPDATE reference_data.operation_types AS t
            SET sort_order = o.rn - 1
            FROM (
                SELECT id, row_number() OVER (PARTITION BY behavior_kind ORDER BY name, created_at, id) AS rn
                FROM reference_data.operation_types
            ) AS o
            WHERE t.id = o.id;
            """;

        /// <summary>Names unique (case ignored) among the active siblings of one parent and behavior (ADR-0018 §5 п. 4).</summary>
        public const string CreateSiblingNameIndexSql = """
            CREATE UNIQUE INDEX ux_operation_types_active_sibling_name
                ON reference_data.operation_types (behavior_kind, coalesce(parent_id, '00000000-0000-0000-0000-000000000000'::uuid), lower(name))
                WHERE is_active;
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_operation_types_active_name",
                schema: "reference_data",
                table: "operation_types");

            migrationBuilder.AddColumn<string>(
                name: "color",
                schema: "reference_data",
                table: "operation_types",
                type: "character varying(7)",
                maxLength: 7,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "icon",
                schema: "reference_data",
                table: "operation_types",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "parent_id",
                schema: "reference_data",
                table: "operation_types",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "sort_order",
                schema: "reference_data",
                table: "operation_types",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.Sql(SortOrderBackfillSql);
            migrationBuilder.Sql(CreateSiblingNameIndexSql);

            migrationBuilder.CreateIndex(
                name: "ix_operation_types_parent_id",
                schema: "reference_data",
                table: "operation_types",
                column: "parent_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_operation_types_color",
                schema: "reference_data",
                table: "operation_types",
                sql: "color IS NULL OR color ~ '^#[0-9A-Fa-f]{6}$'");

            migrationBuilder.AddCheckConstraint(
                name: "ck_operation_types_icon",
                schema: "reference_data",
                table: "operation_types",
                sql: "icon IS NULL OR icon ~ '^[a-z0-9-]{1,40}$'");

            migrationBuilder.AddCheckConstraint(
                name: "ck_operation_types_not_own_parent",
                schema: "reference_data",
                table: "operation_types",
                sql: "parent_id IS NULL OR parent_id <> id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_operation_types_sort_order",
                schema: "reference_data",
                table: "operation_types",
                sql: "sort_order >= 0");

            migrationBuilder.AddForeignKey(
                name: "fk_operation_types_parent",
                schema: "reference_data",
                table: "operation_types",
                column: "parent_id",
                principalSchema: "reference_data",
                principalTable: "operation_types",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP INDEX IF EXISTS reference_data.ux_operation_types_active_sibling_name;");

            migrationBuilder.DropForeignKey(
                name: "fk_operation_types_parent",
                schema: "reference_data",
                table: "operation_types");

            migrationBuilder.DropIndex(
                name: "ix_operation_types_parent_id",
                schema: "reference_data",
                table: "operation_types");

            migrationBuilder.DropCheckConstraint(
                name: "ck_operation_types_color",
                schema: "reference_data",
                table: "operation_types");

            migrationBuilder.DropCheckConstraint(
                name: "ck_operation_types_icon",
                schema: "reference_data",
                table: "operation_types");

            migrationBuilder.DropCheckConstraint(
                name: "ck_operation_types_not_own_parent",
                schema: "reference_data",
                table: "operation_types");

            migrationBuilder.DropCheckConstraint(
                name: "ck_operation_types_sort_order",
                schema: "reference_data",
                table: "operation_types");

            migrationBuilder.DropColumn(
                name: "color",
                schema: "reference_data",
                table: "operation_types");

            migrationBuilder.DropColumn(
                name: "icon",
                schema: "reference_data",
                table: "operation_types");

            migrationBuilder.DropColumn(
                name: "parent_id",
                schema: "reference_data",
                table: "operation_types");

            migrationBuilder.DropColumn(
                name: "sort_order",
                schema: "reference_data",
                table: "operation_types");

            migrationBuilder.CreateIndex(
                name: "ux_operation_types_active_name",
                schema: "reference_data",
                table: "operation_types",
                column: "name",
                unique: true,
                filter: "is_active");
        }
    }
}
