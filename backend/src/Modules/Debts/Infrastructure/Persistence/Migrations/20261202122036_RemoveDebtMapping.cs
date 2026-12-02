using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LupexWallet.Debts.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Debts were merged into funds (ADR-0010 B13, B16): the Debt aggregate is no longer mapped, so EF generated
    /// DropTable for debts.debts and debts.debt_repayments here. Dropping them is irreversible and needs a separate
    /// approval of the owner (CLAUDE.md, «Критичный стоп» п.2; docs/PROGRESS.md, stage 1), so this migration is
    /// intentionally empty: the tables and their rows stay as an unmapped legacy copy. The snapshot no longer has
    /// them, so later migrations do not try to drop them again; a future migration drops them explicitly. The data
    /// was copied into funds by the Funds migration MergeDebtsIntoFunds.
    /// </summary>
    public partial class RemoveDebtMapping : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Intentionally empty, see the class summary.
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Intentionally empty: Up did not drop anything.
        }
    }
}
