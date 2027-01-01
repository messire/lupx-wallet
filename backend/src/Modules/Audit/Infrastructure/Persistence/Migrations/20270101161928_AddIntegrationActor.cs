using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LupexWallet.Audit.Infrastructure.Migrations
{
    /// <summary>
    /// ADR-0034 §7: the audit actor Integration — add-only nullable columns (integration id/name, correlation id) and
    /// the extended check of actor_kind. Existing rows are not touched (User/System keep null in the new columns); the
    /// append-only rules audit_entries_no_update/no_delete stay as they are. Down fails on the restored check while
    /// Integration rows exist — the history is never silently dropped.
    /// </summary>
    public partial class AddIntegrationActor : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_audit_entries_actor_kind",
                schema: "audit",
                table: "audit_entries");

            migrationBuilder.AddColumn<string>(
                name: "actor_integration_id",
                schema: "audit",
                table: "audit_entries",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "actor_integration_name",
                schema: "audit",
                table: "audit_entries",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "correlation_id",
                schema: "audit",
                table: "audit_entries",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_audit_entries_actor_integration",
                schema: "audit",
                table: "audit_entries",
                sql: "(actor_kind = 'Integration') = (actor_integration_id IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_audit_entries_actor_kind",
                schema: "audit",
                table: "audit_entries",
                sql: "actor_kind IN ('User', 'System', 'Integration')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_audit_entries_actor_integration",
                schema: "audit",
                table: "audit_entries");

            migrationBuilder.DropCheckConstraint(
                name: "ck_audit_entries_actor_kind",
                schema: "audit",
                table: "audit_entries");

            migrationBuilder.DropColumn(
                name: "actor_integration_id",
                schema: "audit",
                table: "audit_entries");

            migrationBuilder.DropColumn(
                name: "actor_integration_name",
                schema: "audit",
                table: "audit_entries");

            migrationBuilder.DropColumn(
                name: "correlation_id",
                schema: "audit",
                table: "audit_entries");

            migrationBuilder.AddCheckConstraint(
                name: "ck_audit_entries_actor_kind",
                schema: "audit",
                table: "audit_entries",
                sql: "actor_kind IN ('User', 'System')");
        }
    }
}
