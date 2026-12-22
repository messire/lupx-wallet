using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LupexWallet.ExchangeRates.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ManualExchangeRates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "is_manual",
                schema: "exchange_rates",
                table: "latest_exchange_rates",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "is_manual",
                schema: "exchange_rates",
                table: "historical_exchange_rates",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "is_manual",
                schema: "exchange_rates",
                table: "latest_exchange_rates");

            migrationBuilder.DropColumn(
                name: "is_manual",
                schema: "exchange_rates",
                table: "historical_exchange_rates");
        }
    }
}
