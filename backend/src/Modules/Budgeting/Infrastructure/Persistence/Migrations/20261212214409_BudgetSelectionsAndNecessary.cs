using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LupexWallet.Budgeting.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BudgetSelectionsAndNecessary : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "is_necessary",
                schema: "budgeting",
                table: "expense_categories",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "budget_month_selections",
                schema: "budgeting",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    month = table.Column<DateOnly>(type: "date", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    budget_ids = table.Column<List<Guid>>(type: "uuid[]", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_budget_month_selections", x => x.id);
                    table.CheckConstraint("ck_budget_month_selections_first_day", "date_part('day', month) = 1");
                });

            migrationBuilder.CreateIndex(
                name: "ux_budget_month_selections_month",
                schema: "budgeting",
                table: "budget_month_selections",
                column: "month",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "budget_month_selections",
                schema: "budgeting");

            migrationBuilder.DropColumn(
                name: "is_necessary",
                schema: "budgeting",
                table: "expense_categories");
        }
    }
}
