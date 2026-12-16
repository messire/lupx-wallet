using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LupexWallet.Planning.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// #114 (ADR-0024 §6): the financial plan without activation and approval — add-only data changes, nothing is lost.
    /// <list type="bullet">
    /// <item>financial_plans: legacy_status (copy of the status before the migration, for the dry-run and the rollback);
    /// Draft/Active → Open (Archived and soft-deleted stay as they are); CHECK ('Open','Archived'); the partial unique index
    /// ux_financial_plans_single_active is dropped (it would block correct non-overlapping plans); the index of open periods and
    /// the trigger trg_financial_plans_open_period (one non-archived plan per calendar month and scope; 23P01
    /// ex_financial_plans_open_period). Existing (legacy) overlaps do not break the migration: the trigger checks only a row that
    /// starts to occupy a period or changes its period/scope.</item>
    /// <item>financial_plan_revisions: kind (existing → Approved), action, plan_version, recorded_at (existing ← approved_at),
    /// changes; approved_at and expansion become nullable; CHECK per kind. Approved revisions stay history, never a baseline.</item>
    /// </list>
    /// Repeatable data statements (WHERE status IN ('Draft','Active'), WHERE kind IS NULL). Down removes nothing: the status is
    /// restored from legacy_status, the automatic Change records are moved into planning.financial_plan_history_backup
    /// (created only when such records exist) and latest_revision goes back to the last approved number; a repeated Up continues
    /// the numbering after the backup.
    /// The table of the intent capture (ADR-0024 §5) is added by its own migration (stage S3).
    /// </summary>
    public partial class OpenFinancialPlans : Migration
    {
        /// <summary>Same value as FinancialPlanRepository.PeriodLockKey ("LWFPPERD").</summary>
        private const long PeriodLockKey = 0x4C57_4650_5045_5244;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ---- financial_plans ----
            migrationBuilder.AddColumn<string>(
                name: "legacy_status",
                schema: "planning",
                table: "financial_plans",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.DropIndex(
                name: "ux_financial_plans_single_active",
                schema: "planning",
                table: "financial_plans");

            migrationBuilder.DropCheckConstraint(
                name: "ck_financial_plans_status",
                schema: "planning",
                table: "financial_plans");

            migrationBuilder.Sql(
                "UPDATE planning.financial_plans SET legacy_status = status WHERE legacy_status IS NULL AND status IN ('Draft', 'Active', 'Archived');");
            migrationBuilder.Sql("UPDATE planning.financial_plans SET status = 'Open' WHERE status IN ('Draft', 'Active');");

            migrationBuilder.AddCheckConstraint(
                name: "ck_financial_plans_status",
                schema: "planning",
                table: "financial_plans",
                sql: "status IN ('Open', 'Archived')");

            migrationBuilder.CreateIndex(
                name: "ix_financial_plans_open_period",
                schema: "planning",
                table: "financial_plans",
                columns: new[] { "scope", "period_from", "period_to" },
                filter: "status = 'Open' AND deleted_at IS NULL");

            // The guard of one open plan per month and scope (ADR-0024 §2). Only a row that becomes occupying or changes its period
            // or scope is checked, under the same advisory lock as the commands; the SELECT is a separate statement of a volatile
            // function — a fresh READ COMMITTED snapshot that sees the plans committed before the lock was granted.
            migrationBuilder.Sql($@"
CREATE OR REPLACE FUNCTION planning.financial_plans_open_period_guard() RETURNS trigger
LANGUAGE plpgsql AS $$
DECLARE
    conflict_id uuid;
BEGIN
    IF NEW.status <> 'Open' OR NEW.deleted_at IS NOT NULL THEN
        RETURN NEW;
    END IF;
    IF TG_OP = 'UPDATE' AND OLD.status = 'Open' AND OLD.deleted_at IS NULL
       AND OLD.period_from = NEW.period_from AND OLD.period_to = NEW.period_to AND OLD.scope = NEW.scope THEN
        RETURN NEW;
    END IF;
    PERFORM pg_advisory_xact_lock({PeriodLockKey});
    SELECT p.id INTO conflict_id
    FROM planning.financial_plans p
    WHERE p.id <> NEW.id AND p.scope = NEW.scope AND p.status = 'Open' AND p.deleted_at IS NULL
      AND p.period_from <= NEW.period_to AND NEW.period_from <= p.period_to
    LIMIT 1;
    IF conflict_id IS NOT NULL THEN
        RAISE EXCEPTION 'Financial plan % overlaps open plan % in scope %', NEW.id, conflict_id, NEW.scope
            USING ERRCODE = 'exclusion_violation', CONSTRAINT = 'ex_financial_plans_open_period';
    END IF;
    RETURN NEW;
END;
$$;");
            migrationBuilder.Sql(@"
DROP TRIGGER IF EXISTS trg_financial_plans_open_period ON planning.financial_plans;
CREATE TRIGGER trg_financial_plans_open_period
    BEFORE INSERT OR UPDATE ON planning.financial_plans
    FOR EACH ROW EXECUTE FUNCTION planning.financial_plans_open_period_guard();");

            // ---- financial_plan_revisions: the automatic history in the same table ----
            migrationBuilder.AddColumn<string>(
                name: "kind",
                schema: "planning",
                table: "financial_plan_revisions",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "action",
                schema: "planning",
                table: "financial_plan_revisions",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "plan_version",
                schema: "planning",
                table: "financial_plan_revisions",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "recorded_at",
                schema: "planning",
                table: "financial_plan_revisions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "changes",
                schema: "planning",
                table: "financial_plan_revisions",
                type: "jsonb",
                nullable: true);

            migrationBuilder.Sql(
                "UPDATE planning.financial_plan_revisions SET kind = 'Approved', recorded_at = approved_at WHERE kind IS NULL;");

            migrationBuilder.AlterColumn<string>(
                name: "kind",
                schema: "planning",
                table: "financial_plan_revisions",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(16)",
                oldMaxLength: 16,
                oldNullable: true);

            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "recorded_at",
                schema: "planning",
                table: "financial_plan_revisions",
                type: "timestamp with time zone",
                nullable: false,
                oldClrType: typeof(DateTimeOffset),
                oldType: "timestamp with time zone",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "expansion",
                schema: "planning",
                table: "financial_plan_revisions",
                type: "jsonb",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "jsonb");

            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "approved_at",
                schema: "planning",
                table: "financial_plan_revisions",
                type: "timestamp with time zone",
                nullable: true,
                oldClrType: typeof(DateTimeOffset),
                oldType: "timestamp with time zone");

            migrationBuilder.AddCheckConstraint(
                name: "ck_financial_plan_revisions_kind",
                schema: "planning",
                table: "financial_plan_revisions",
                sql: "(kind = 'Approved' AND approved_at IS NOT NULL AND expansion IS NOT NULL) OR (kind = 'Change' AND action IS NOT NULL)");

            // A repeated Up after a rehearsal Down: the history numbers continue after the records kept in the backup table, so
            // a new record never repeats a number already given to a record set aside by Down (the backup is not merged back).
            migrationBuilder.Sql(@"
DO $$
BEGIN
    IF to_regclass('planning.financial_plan_history_backup') IS NOT NULL THEN
        UPDATE planning.financial_plans p
        SET latest_revision = greatest(p.latest_revision, b.max_number)
        FROM (SELECT financial_plan_id, max(number) AS max_number
              FROM planning.financial_plan_history_backup
              GROUP BY financial_plan_id) b
        WHERE b.financial_plan_id = p.id;
    END IF;
END $$;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // ---- financial_plan_revisions: the automatic records are kept in a backup table, never deleted ----
            migrationBuilder.DropCheckConstraint(
                name: "ck_financial_plan_revisions_kind",
                schema: "planning",
                table: "financial_plan_revisions");

            // The backup table appears only when there is something to keep: a rollback of a database without Change records
            // leaves no table outside the model (the prod-copy schema check compares tables with the stand's migrations).
            migrationBuilder.Sql(@"
DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM planning.financial_plan_revisions WHERE kind = 'Change') THEN
        CREATE TABLE IF NOT EXISTS planning.financial_plan_history_backup (
            id uuid NOT NULL,
            financial_plan_id uuid NOT NULL,
            number integer NOT NULL,
            kind character varying(16) NOT NULL,
            action character varying(32),
            plan_version integer,
            recorded_at timestamp with time zone NOT NULL,
            as_of date NOT NULL,
            approved_at timestamp with time zone,
            parameters jsonb NOT NULL,
            expansion jsonb,
            changes jsonb,
            backed_up_at timestamp with time zone NOT NULL DEFAULT now()
        );
        INSERT INTO planning.financial_plan_history_backup
            (id, financial_plan_id, number, kind, action, plan_version, recorded_at, as_of, approved_at, parameters, expansion, changes)
        SELECT r.id, r.financial_plan_id, r.number, r.kind, r.action, r.plan_version, r.recorded_at, r.as_of, r.approved_at,
               r.parameters, r.expansion, r.changes
        FROM planning.financial_plan_revisions r
        WHERE r.kind = 'Change'
          AND NOT EXISTS (SELECT 1 FROM planning.financial_plan_history_backup b WHERE b.id = r.id);
        DELETE FROM planning.financial_plan_revisions r
        WHERE r.kind = 'Change' AND EXISTS (SELECT 1 FROM planning.financial_plan_history_backup b WHERE b.id = r.id);
    END IF;
END $$;");

            // The old code reads LatestRevision as the number of the last approved revision (GetRevisionAsync without a number):
            // the counter goes back to the maximum number among the remaining Approved records (0 when there are none).
            migrationBuilder.Sql(@"
UPDATE planning.financial_plans p
SET latest_revision = COALESCE((SELECT max(r.number) FROM planning.financial_plan_revisions r WHERE r.financial_plan_id = p.id), 0);");

            // What remains is Approved only: kind and recorded_at are derivable (recorded_at = approved_at), nothing is lost.
            migrationBuilder.DropColumn(name: "action", schema: "planning", table: "financial_plan_revisions");
            migrationBuilder.DropColumn(name: "changes", schema: "planning", table: "financial_plan_revisions");
            migrationBuilder.DropColumn(name: "kind", schema: "planning", table: "financial_plan_revisions");
            migrationBuilder.DropColumn(name: "plan_version", schema: "planning", table: "financial_plan_revisions");
            migrationBuilder.DropColumn(name: "recorded_at", schema: "planning", table: "financial_plan_revisions");

            migrationBuilder.AlterColumn<string>(
                name: "expansion",
                schema: "planning",
                table: "financial_plan_revisions",
                type: "jsonb",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "jsonb",
                oldNullable: true);

            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "approved_at",
                schema: "planning",
                table: "financial_plan_revisions",
                type: "timestamp with time zone",
                nullable: false,
                oldClrType: typeof(DateTimeOffset),
                oldType: "timestamp with time zone",
                oldNullable: true);

            // ---- financial_plans ----
            migrationBuilder.Sql(@"
DROP TRIGGER IF EXISTS trg_financial_plans_open_period ON planning.financial_plans;
DROP FUNCTION IF EXISTS planning.financial_plans_open_period_guard();");

            migrationBuilder.DropIndex(
                name: "ix_financial_plans_open_period",
                schema: "planning",
                table: "financial_plans");

            migrationBuilder.DropCheckConstraint(
                name: "ck_financial_plans_status",
                schema: "planning",
                table: "financial_plans");

            // An open plan gets its status before #114 back; a plan created after the migration becomes a draft. An archived plan
            // stays archived (also a former Active/Draft archived after the migration).
            migrationBuilder.Sql(
                "UPDATE planning.financial_plans SET status = COALESCE(legacy_status, 'Draft') WHERE status = 'Open' AND legacy_status IS DISTINCT FROM 'Archived';");
            migrationBuilder.Sql("UPDATE planning.financial_plans SET status = 'Archived' WHERE status = 'Open';");

            migrationBuilder.AddCheckConstraint(
                name: "ck_financial_plans_status",
                schema: "planning",
                table: "financial_plans",
                sql: "status IN ('Draft', 'Active', 'Archived')");

            // At most one non-deleted Active (before #114 the unique index held it; Active is restored only from legacy_status).
            migrationBuilder.CreateIndex(
                name: "ux_financial_plans_single_active",
                schema: "planning",
                table: "financial_plans",
                column: "status",
                unique: true,
                filter: "status = 'Active' AND deleted_at IS NULL");

            // The status before #114 is back in status; the column is redundant now.
            migrationBuilder.DropColumn(name: "legacy_status", schema: "planning", table: "financial_plans");
        }
    }
}
