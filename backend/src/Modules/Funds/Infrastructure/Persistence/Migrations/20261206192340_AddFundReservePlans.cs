using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LupexWallet.Funds.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddFundReservePlans : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "fund_reserve_plans",
                schema: "funds",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    fund_id = table.Column<Guid>(type: "uuid", nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    currency_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric", nullable: false),
                    frequency = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    start_date = table.Column<DateOnly>(type: "date", nullable: false),
                    end_date = table.Column<DateOnly>(type: "date", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_fund_reserve_plans", x => x.id);
                    table.CheckConstraint("ck_fund_reserve_plans_amount_positive", "amount > 0");
                    table.CheckConstraint("ck_fund_reserve_plans_end_date", "end_date IS NULL OR (frequency = 'Monthly' AND end_date >= start_date)");
                    table.CheckConstraint("ck_fund_reserve_plans_frequency", "frequency IN ('Once', 'Monthly')");
                    table.ForeignKey(
                        name: "fk_fund_reserve_plans_funds_fund_id",
                        column: x => x.fund_id,
                        principalSchema: "funds",
                        principalTable: "funds",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_fund_reserve_plans_fund",
                schema: "funds",
                table: "fund_reserve_plans",
                column: "fund_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "fund_reserve_plans",
                schema: "funds");
        }
    }
}
