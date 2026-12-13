using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LupexWallet.Planning.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// R4 (ADR-0020 §5): saved financial plans and their immutable revisions — two new tables, nothing changed or dropped
    /// (add-only; existing data unaffected, no plan means the behaviour before R4).
    /// </summary>
    public partial class FinancialPlans : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "financial_plans",
                schema: "planning",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    period_from = table.Column<DateOnly>(type: "date", nullable: false),
                    period_to = table.Column<DateOnly>(type: "date", nullable: false),
                    currency_id = table.Column<Guid>(type: "uuid", nullable: false),
                    scope = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    latest_revision = table.Column<int>(type: "integer", nullable: false),
                    activated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    archived_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    template = table.Column<string>(type: "jsonb", nullable: false),
                    overrides = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_financial_plans", x => x.id);
                    table.CheckConstraint("ck_financial_plans_period", "period_from <= period_to AND extract(day from period_from) = 1 AND period_to - period_from < 366");
                    table.CheckConstraint("ck_financial_plans_scope", "scope IN ('SpendableIncluded', 'IncludedInTotal')");
                    table.CheckConstraint("ck_financial_plans_status", "status IN ('Draft', 'Active', 'Archived')");
                    table.CheckConstraint("ck_financial_plans_version", "version >= 1 AND latest_revision >= 0");
                });

            migrationBuilder.CreateTable(
                name: "financial_plan_revisions",
                schema: "planning",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    financial_plan_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<int>(type: "integer", nullable: false),
                    as_of = table.Column<DateOnly>(type: "date", nullable: false),
                    approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    parameters = table.Column<string>(type: "jsonb", nullable: false),
                    expansion = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_financial_plan_revisions", x => x.id);
                    table.CheckConstraint("ck_financial_plan_revisions_number", "number >= 1");
                    table.ForeignKey(
                        name: "fk_financial_plan_revisions_financial_plans_financial_plan_id",
                        column: x => x.financial_plan_id,
                        principalSchema: "planning",
                        principalTable: "financial_plans",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ux_financial_plan_revisions_number",
                schema: "planning",
                table: "financial_plan_revisions",
                columns: new[] { "financial_plan_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_financial_plans_single_active",
                schema: "planning",
                table: "financial_plans",
                column: "status",
                unique: true,
                filter: "status = 'Active' AND deleted_at IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "financial_plan_revisions",
                schema: "planning");

            migrationBuilder.DropTable(
                name: "financial_plans",
                schema: "planning");
        }
    }
}
