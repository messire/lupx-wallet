using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LupexWallet.Operations.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Issue #130: the optional description of an income or an expense — one nullable column
    /// operations.transactions.description varchar(255) (255 characters = code points, as the domain counts) and two
    /// CHECKs (only Income/Expense; never blank). Additive only: existing transactions get NULL (no description), no row
    /// is updated. Down fails (RAISE EXCEPTION, nothing changed) while any description exists, so a rollback never drops
    /// user text silently; without one it drops the constraints and the column.
    /// </summary>
    public partial class AddOperationDescription : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "description",
                schema: "operations",
                table: "transactions",
                type: "character varying(255)",
                maxLength: 255,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_transactions_description_kind",
                schema: "operations",
                table: "transactions",
                sql: "description IS NULL OR kind IN ('Income', 'Expense')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_transactions_description_not_blank",
                schema: "operations",
                table: "transactions",
                sql: "description IS NULL OR btrim(description) <> ''");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM operations.transactions WHERE description IS NOT NULL) THEN
                        RAISE EXCEPTION 'AddOperationDescription cannot be reverted: operations with a description exist';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "ck_transactions_description_kind",
                schema: "operations",
                table: "transactions");

            migrationBuilder.DropCheckConstraint(
                name: "ck_transactions_description_not_blank",
                schema: "operations",
                table: "transactions");

            migrationBuilder.DropColumn(
                name: "description",
                schema: "operations",
                table: "transactions");
        }
    }
}
