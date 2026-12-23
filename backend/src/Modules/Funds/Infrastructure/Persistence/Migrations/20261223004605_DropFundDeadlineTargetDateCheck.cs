using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LupexWallet.Funds.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// #139 follow-up: the strategy column is history only (ADR-0028), the target date is optional — the check that tied them made
    /// clearing the date of a former Deadline fund fail on save.
    /// </summary>
    public partial class DropFundDeadlineTargetDateCheck : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_funds_deadline_target_date",
                schema: "funds",
                table: "funds");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // NOT VALID: funds whose date was cleared after Up must not block the rollback; the rule returns for new writes only.
            migrationBuilder.Sql(
                "ALTER TABLE funds.funds ADD CONSTRAINT ck_funds_deadline_target_date "
                + "CHECK (strategy <> 'Deadline' OR target_date IS NOT NULL) NOT VALID;");
        }
    }
}
