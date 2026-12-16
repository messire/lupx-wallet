using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LupexWallet.Operations.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Issue #120 (ADR-0012 §3, ADR-0014 §3): the optional transfer fee — three nullable columns of
    /// operations.transactions (fee_mode, fee_value, fee_amount) and their CHECKs; amount stays the debit G, the fee is
    /// charged on top of the transfer amount N = amount − fee_amount (owner's decision of 2026-12-16). Additive only: existing transactions
    /// get NULL (no fee) and no row, amount, posting, rate, id or balance is touched (no UPDATE). Down fails
    /// (RAISE EXCEPTION, nothing changed) while a transfer with a fee exists, so a rollback never drops a fee silently;
    /// without one it drops the constraints and the columns. Check with backend/scripts/issue120-transfer-fee-verify.sql.
    /// </summary>
    public partial class AddTransferFee : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "fee_amount",
                schema: "operations",
                table: "transactions",
                type: "numeric",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "fee_mode",
                schema: "operations",
                table: "transactions",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "fee_value",
                schema: "operations",
                table: "transactions",
                type: "numeric",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_transactions_fee_amount",
                schema: "operations",
                table: "transactions",
                sql: "fee_mode IS NULL OR (fee_value > 0 AND fee_amount > 0 AND fee_amount < amount)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_transactions_fee_fixed",
                schema: "operations",
                table: "transactions",
                sql: "fee_mode IS DISTINCT FROM 'Fixed' OR fee_amount = fee_value");

            migrationBuilder.AddCheckConstraint(
                name: "ck_transactions_fee_mode",
                schema: "operations",
                table: "transactions",
                sql: "fee_mode IS NULL OR fee_mode IN ('Fixed', 'Percent')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_transactions_fee_percent",
                schema: "operations",
                table: "transactions",
                sql: "fee_mode IS DISTINCT FROM 'Percent' OR (fee_value < 100 AND fee_amount * 100 = (amount - fee_amount) * fee_value)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_transactions_fee_shape",
                schema: "operations",
                table: "transactions",
                sql: "(fee_mode IS NULL) = (fee_value IS NULL) AND (fee_mode IS NULL) = (fee_amount IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_transactions_fee_transfer_only",
                schema: "operations",
                table: "transactions",
                sql: "fee_mode IS NULL OR kind = 'Transfer'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM operations.transactions WHERE fee_mode IS NOT NULL) THEN
                        RAISE EXCEPTION 'AddTransferFee cannot be reverted: transfers with a fee exist';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "ck_transactions_fee_amount",
                schema: "operations",
                table: "transactions");

            migrationBuilder.DropCheckConstraint(
                name: "ck_transactions_fee_fixed",
                schema: "operations",
                table: "transactions");

            migrationBuilder.DropCheckConstraint(
                name: "ck_transactions_fee_mode",
                schema: "operations",
                table: "transactions");

            migrationBuilder.DropCheckConstraint(
                name: "ck_transactions_fee_percent",
                schema: "operations",
                table: "transactions");

            migrationBuilder.DropCheckConstraint(
                name: "ck_transactions_fee_shape",
                schema: "operations",
                table: "transactions");

            migrationBuilder.DropCheckConstraint(
                name: "ck_transactions_fee_transfer_only",
                schema: "operations",
                table: "transactions");

            migrationBuilder.DropColumn(
                name: "fee_amount",
                schema: "operations",
                table: "transactions");

            migrationBuilder.DropColumn(
                name: "fee_mode",
                schema: "operations",
                table: "transactions");

            migrationBuilder.DropColumn(
                name: "fee_value",
                schema: "operations",
                table: "transactions");
        }
    }
}
