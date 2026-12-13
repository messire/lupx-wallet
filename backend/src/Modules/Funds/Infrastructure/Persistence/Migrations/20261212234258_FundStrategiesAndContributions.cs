using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LupexWallet.Funds.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class FundStrategiesAndContributions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "contribution_amount",
                schema: "funds",
                table: "funds",
                type: "numeric",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "contribution_currency_id",
                schema: "funds",
                table: "funds",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "contribution_day",
                schema: "funds",
                table: "funds",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "contribution_start_date",
                schema: "funds",
                table: "funds",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "contribution_wallet_id",
                schema: "funds",
                table: "funds",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "priority",
                schema: "funds",
                table: "funds",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateOnly>(
                name: "schedule_effective_from",
                schema: "funds",
                table: "funds",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "schedule_revision",
                schema: "funds",
                table: "funds",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<string>(
                name: "strategy",
                schema: "funds",
                table: "funds",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "Manual");

            migrationBuilder.AddColumn<DateOnly>(
                name: "target_date",
                schema: "funds",
                table: "funds",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "effective_from",
                schema: "funds",
                table: "fund_reserve_plans",
                type: "date",
                nullable: false,
                defaultValue: new DateOnly(1, 1, 1));

            migrationBuilder.AddColumn<bool>(
                name: "reconcile_on_tracking_start",
                schema: "funds",
                table: "fund_reserve_plans",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "revision",
                schema: "funds",
                table: "fund_reserve_plans",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<DateOnly>(
                name: "tracking_start",
                schema: "funds",
                table: "fund_reserve_plans",
                type: "date",
                nullable: false,
                defaultValue: new DateOnly(1, 1, 1));

            // R3 (ADR-0020 §2): the existing reserve plans are tracked from the business date of the migration (the user's
            // time zone from reference_data.user_settings, UTC without it); their occurrence on that date needs a
            // reconciliation. Earlier reserves stay the initial fact. Nothing is deleted or renamed; every fund stays Manual.
            migrationBuilder.Sql("""
                DO $$
                DECLARE
                    business_date date := (now() AT TIME ZONE 'UTC')::date;
                    zone text;
                BEGIN
                    IF to_regclass('reference_data.user_settings') IS NOT NULL THEN
                        EXECUTE 'SELECT time_zone_id FROM reference_data.user_settings LIMIT 1' INTO zone;
                        IF zone IS NOT NULL THEN
                            BEGIN
                                business_date := (now() AT TIME ZONE zone)::date;
                            EXCEPTION WHEN others THEN
                                business_date := (now() AT TIME ZONE 'UTC')::date;
                            END;
                        END IF;
                    END IF;

                    UPDATE funds.fund_reserve_plans
                    SET tracking_start = business_date,
                        effective_from = business_date,
                        reconcile_on_tracking_start = true;
                END $$;
                """);

            migrationBuilder.CreateTable(
                name: "fund_contribution_executions",
                schema: "funds",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    fund_id = table.Column<Guid>(type: "uuid", nullable: false),
                    schedule_id = table.Column<Guid>(type: "uuid", nullable: false),
                    schedule_kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    original_date = table.Column<DateOnly>(type: "date", nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    currency_id = table.Column<Guid>(type: "uuid", nullable: false),
                    planned_amount = table.Column<decimal>(type: "numeric", nullable: true),
                    executed_amount = table.Column<decimal>(type: "numeric", nullable: false),
                    is_reconciliation = table.Column<bool>(type: "boolean", nullable: false),
                    remainder_cancelled = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_fund_contribution_executions", x => x.id);
                    table.CheckConstraint("ck_fund_contribution_executions_executed", "executed_amount >= 0");
                    table.CheckConstraint("ck_fund_contribution_executions_kind", "schedule_kind IN ('ReservePlan', 'Strategy')");
                    table.CheckConstraint("ck_fund_contribution_executions_planned", "planned_amount IS NULL OR (planned_amount > 0 AND executed_amount <= planned_amount)");
                    table.CheckConstraint("ck_fund_contribution_executions_revision", "revision >= 1");
                    table.ForeignKey(
                        name: "fk_fund_contribution_executions_funds_fund_id",
                        column: x => x.fund_id,
                        principalSchema: "funds",
                        principalTable: "funds",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_funds_contribution_amount",
                schema: "funds",
                table: "funds",
                sql: "(strategy = 'Fixed' AND contribution_amount > 0) OR (strategy <> 'Fixed' AND contribution_amount IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_funds_contribution_schedule",
                schema: "funds",
                table: "funds",
                sql: "(strategy = 'Manual' AND contribution_wallet_id IS NULL AND contribution_currency_id IS NULL AND contribution_day IS NULL AND schedule_effective_from IS NULL) OR (strategy <> 'Manual' AND contribution_wallet_id IS NOT NULL AND contribution_currency_id IS NOT NULL AND contribution_day BETWEEN 1 AND 31 AND schedule_effective_from IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_funds_deadline_target_date",
                schema: "funds",
                table: "funds",
                sql: "strategy <> 'Deadline' OR target_date IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_funds_priority",
                schema: "funds",
                table: "funds",
                sql: "priority BETWEEN 0 AND 100");

            migrationBuilder.AddCheckConstraint(
                name: "ck_funds_strategy",
                schema: "funds",
                table: "funds",
                sql: "strategy IN ('Manual', 'Fixed', 'Deadline', 'Surplus')");

            migrationBuilder.CreateIndex(
                name: "ux_fund_contribution_executions_key",
                schema: "funds",
                table: "fund_contribution_executions",
                columns: new[] { "fund_id", "schedule_id", "revision", "original_date" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "fund_contribution_executions",
                schema: "funds");

            migrationBuilder.DropCheckConstraint(
                name: "ck_funds_contribution_amount",
                schema: "funds",
                table: "funds");

            migrationBuilder.DropCheckConstraint(
                name: "ck_funds_contribution_schedule",
                schema: "funds",
                table: "funds");

            migrationBuilder.DropCheckConstraint(
                name: "ck_funds_deadline_target_date",
                schema: "funds",
                table: "funds");

            migrationBuilder.DropCheckConstraint(
                name: "ck_funds_priority",
                schema: "funds",
                table: "funds");

            migrationBuilder.DropCheckConstraint(
                name: "ck_funds_strategy",
                schema: "funds",
                table: "funds");

            migrationBuilder.DropColumn(
                name: "contribution_amount",
                schema: "funds",
                table: "funds");

            migrationBuilder.DropColumn(
                name: "contribution_currency_id",
                schema: "funds",
                table: "funds");

            migrationBuilder.DropColumn(
                name: "contribution_day",
                schema: "funds",
                table: "funds");

            migrationBuilder.DropColumn(
                name: "contribution_start_date",
                schema: "funds",
                table: "funds");

            migrationBuilder.DropColumn(
                name: "contribution_wallet_id",
                schema: "funds",
                table: "funds");

            migrationBuilder.DropColumn(
                name: "priority",
                schema: "funds",
                table: "funds");

            migrationBuilder.DropColumn(
                name: "schedule_effective_from",
                schema: "funds",
                table: "funds");

            migrationBuilder.DropColumn(
                name: "schedule_revision",
                schema: "funds",
                table: "funds");

            migrationBuilder.DropColumn(
                name: "strategy",
                schema: "funds",
                table: "funds");

            migrationBuilder.DropColumn(
                name: "target_date",
                schema: "funds",
                table: "funds");

            migrationBuilder.DropColumn(
                name: "effective_from",
                schema: "funds",
                table: "fund_reserve_plans");

            migrationBuilder.DropColumn(
                name: "reconcile_on_tracking_start",
                schema: "funds",
                table: "fund_reserve_plans");

            migrationBuilder.DropColumn(
                name: "revision",
                schema: "funds",
                table: "fund_reserve_plans");

            migrationBuilder.DropColumn(
                name: "tracking_start",
                schema: "funds",
                table: "fund_reserve_plans");
        }
    }
}
