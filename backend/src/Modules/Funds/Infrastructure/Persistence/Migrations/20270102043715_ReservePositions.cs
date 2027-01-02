using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LupexWallet.Funds.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// ADR-0032 §2, §5 (issue #157): reserve positions. A position of a fund gets a stable id (the former surrogate column
    /// fund_allocations.id of issue #46 — kept where it was set, filled with a new uuid where it was NULL), an optional account
    /// (account_id NULL — the whole wallet) and its own currency. One position per fund, scope and currency, also with a NULL
    /// account: two partial unique indexes. The journal (fund_reserve_entries) and the linked releases (fund_linked_releases) refer
    /// to the position by allocation_id; the linked releases are keyed by (fund_id, operation_id, allocation_id).
    /// <para>
    /// Data (§5): the existing positions stay addressed with their amount, currency and account, zero positions with history
    /// included; the journal lines and the linked releases are bound to the position of their fund and account. Nothing is
    /// revalued and no amount, currency or account is changed. The migration stops before any write, listing the ids, when a
    /// journal line or a linked release has no position of its fund and account, when a journal line is in another currency than
    /// its position, or when the legacy ids are not unique (<see cref="ProblemsReportSql"/> lists the same rows and can be run
    /// before the migration). The positions per currency (count, zero positions, nominal sum) are reported by RAISE NOTICE before
    /// and after; <see cref="PositionTotalsReportSql"/> gives the same numbers for a reconciliation of a copy.
    /// </para>
    /// <para>
    /// Down restores the old keys; it refuses (RAISE EXCEPTION, before any write, listing the position ids —
    /// <see cref="DownProblemsReportSql"/>) once a general position, a second position of a fund on one account, or an addressed
    /// position in another currency than its account exists — the old model reads an addressed position in the account currency,
    /// so such a position (with its journal lines and linked releases) would be silently revalued; after that the old schema is
    /// restored only from an agreed copy (ADR-0032 §5). Otherwise Down is lossless: positions (zero ones included), journal lines
    /// and linked releases keep their rows, amounts, currencies and accounts. The column id of fund_allocations is kept (nullable
    /// and unmapped again, as before).
    /// </para>
    /// </summary>
    public partial class ReservePositions : Migration
    {
        /// <summary>
        /// Rows that stop the migration (ADR-0032 §5: fail before any write): kind and ids. Empty on consistent data.
        /// </summary>
        public const string ProblemsReportSql = """
            SELECT 'journal line without a position' AS problem, e.id::text AS row_id, e.fund_id, e.account_id
            FROM funds.fund_reserve_entries e
            WHERE NOT EXISTS (SELECT 1 FROM funds.fund_allocations a WHERE a.fund_id = e.fund_id AND a.account_id = e.account_id)
            UNION ALL
            SELECT 'journal line in another currency than its position', e.id::text, e.fund_id, e.account_id
            FROM funds.fund_reserve_entries e
            JOIN funds.fund_allocations a ON a.fund_id = e.fund_id AND a.account_id = e.account_id
            WHERE e.currency_id <> a.currency_id
            UNION ALL
            SELECT 'linked release without a position', r.operation_id::text, r.fund_id, r.account_id
            FROM funds.fund_linked_releases r
            WHERE NOT EXISTS (SELECT 1 FROM funds.fund_allocations a WHERE a.fund_id = r.fund_id AND a.account_id = r.account_id)
            UNION ALL
            SELECT 'duplicate legacy position id', a.id::text, a.fund_id, a.account_id
            FROM funds.fund_allocations a
            WHERE a.id IN (SELECT id FROM funds.fund_allocations WHERE id IS NOT NULL GROUP BY id HAVING count(*) > 1)
            ORDER BY 1, 2
            """;

        /// <summary>
        /// Positions per currency — the same before and after the migration (nothing is revalued): count, zero positions (history
        /// only), nominal sum, and the journal sum of the same currency.
        /// </summary>
        public const string PositionTotalsReportSql = """
            SELECT p.currency_id, p.positions, p.zero_positions, p.amount, coalesce(j.journal_amount, 0) AS journal_amount
            FROM (SELECT currency_id, count(*) AS positions, count(*) FILTER (WHERE amount = 0) AS zero_positions, sum(amount) AS amount
                  FROM funds.fund_allocations GROUP BY currency_id) p
            LEFT JOIN (SELECT currency_id, sum(amount) AS journal_amount FROM funds.fund_reserve_entries GROUP BY currency_id) j
              ON j.currency_id = p.currency_id
            ORDER BY p.currency_id
            """;

        /// <summary>
        /// Positions that the old schema cannot hold (ADR-0032 §5): a general position, several positions of a fund on one
        /// account, an addressed position in another currency than its account (wallets.accounts). Empty — Down is lossless.
        /// </summary>
        public const string DownProblemsReportSql = """
            SELECT 'general position' AS problem, a.id::text AS position_id, a.fund_id, a.account_id
            FROM funds.fund_allocations a
            WHERE a.account_id IS NULL
            UNION ALL
            SELECT 'several positions of a fund on one account', a.id::text, a.fund_id, a.account_id
            FROM funds.fund_allocations a
            WHERE a.account_id IS NOT NULL
              AND (a.fund_id, a.account_id) IN (SELECT fund_id, account_id FROM funds.fund_allocations
                                                WHERE account_id IS NOT NULL GROUP BY fund_id, account_id HAVING count(*) > 1)
            UNION ALL
            SELECT 'position in another currency than its account', a.id::text, a.fund_id, a.account_id
            FROM funds.fund_allocations a
            JOIN wallets.accounts acc ON acc.id = a.account_id
            WHERE a.currency_id <> acc.currency_id
            ORDER BY 1, 2
            """;

        private const string ReportTotals = $"""
            FOR report IN {PositionTotalsReportSql} LOOP
                RAISE NOTICE 'ReservePositions (ADR-0032 §5) %: currency % positions % (zero %) amount % journal %',
                    stage, report.currency_id, report.positions, report.zero_positions, report.amount, report.journal_amount;
            END LOOP;
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Checked first, before any write (ADR-0032 §5).
            migrationBuilder.Sql($"""
                DO $$
                DECLARE
                    problems text;
                    report record;
                    stage text := 'before';
                BEGIN
                    SELECT string_agg(p.problem || ' ' || p.row_id, '; ') INTO problems FROM ({ProblemsReportSql}) p;
                    IF problems IS NOT NULL THEN
                        RAISE EXCEPTION 'ReservePositions (ADR-0032 §5): inconsistent reserve data, nothing was changed: %', problems
                            USING HINT = 'Run ReservePositions.ProblemsReportSql, fix the rows from an agreed copy, then run the migration again.';
                    END IF;
                    {ReportTotals}
                END $$;
                """);

            // ---- fund_allocations: the stable id of a position, an optional account ----
            migrationBuilder.Sql("ALTER TABLE funds.fund_allocations ADD COLUMN IF NOT EXISTS id uuid;");
            migrationBuilder.Sql("UPDATE funds.fund_allocations SET id = gen_random_uuid() WHERE id IS NULL;");

            migrationBuilder.DropPrimaryKey(
                name: "pk_fund_allocations",
                schema: "funds",
                table: "fund_allocations");

            migrationBuilder.Sql("ALTER TABLE funds.fund_allocations ALTER COLUMN id SET NOT NULL;");

            migrationBuilder.AddPrimaryKey(
                name: "pk_fund_allocations",
                schema: "funds",
                table: "fund_allocations",
                column: "id");

            migrationBuilder.Sql("ALTER TABLE funds.fund_allocations ALTER COLUMN account_id DROP NOT NULL;");

            migrationBuilder.CreateIndex(
                name: "ux_fund_allocations_account_position",
                schema: "funds",
                table: "fund_allocations",
                columns: new[] { "fund_id", "account_id", "currency_id" },
                unique: true,
                filter: "account_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_fund_allocations_wallet_position",
                schema: "funds",
                table: "fund_allocations",
                columns: new[] { "fund_id", "wallet_id", "currency_id" },
                unique: true,
                filter: "account_id IS NULL");

            // ---- fund_reserve_entries: the position of a journal line ----
            migrationBuilder.AddColumn<Guid>(
                name: "allocation_id",
                schema: "funds",
                table: "fund_reserve_entries",
                type: "uuid",
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE funds.fund_reserve_entries e
                SET allocation_id = a.id
                FROM funds.fund_allocations a
                WHERE a.fund_id = e.fund_id AND a.account_id = e.account_id;
                """);

            migrationBuilder.Sql("""
                ALTER TABLE funds.fund_reserve_entries ALTER COLUMN allocation_id SET NOT NULL;
                ALTER TABLE funds.fund_reserve_entries ALTER COLUMN account_id DROP NOT NULL;
                """);

            migrationBuilder.CreateIndex(
                name: "ix_fund_reserve_entries_allocation",
                schema: "funds",
                table: "fund_reserve_entries",
                column: "allocation_id");

            // ---- fund_linked_releases: keyed by the position ----
            migrationBuilder.DropPrimaryKey(
                name: "pk_fund_linked_releases",
                schema: "funds",
                table: "fund_linked_releases");

            migrationBuilder.AddColumn<Guid>(
                name: "allocation_id",
                schema: "funds",
                table: "fund_linked_releases",
                type: "uuid",
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE funds.fund_linked_releases r
                SET allocation_id = a.id
                FROM funds.fund_allocations a
                WHERE a.fund_id = r.fund_id AND a.account_id = r.account_id;
                """);

            migrationBuilder.Sql("""
                ALTER TABLE funds.fund_linked_releases ALTER COLUMN allocation_id SET NOT NULL;
                ALTER TABLE funds.fund_linked_releases ALTER COLUMN account_id DROP NOT NULL;
                """);

            migrationBuilder.AddPrimaryKey(
                name: "pk_fund_linked_releases",
                schema: "funds",
                table: "fund_linked_releases",
                columns: new[] { "fund_id", "operation_id", "allocation_id" });

            migrationBuilder.CreateIndex(
                name: "ix_fund_linked_releases_allocation",
                schema: "funds",
                table: "fund_linked_releases",
                column: "allocation_id");

            migrationBuilder.AddForeignKey(
                name: "fk_fund_linked_releases_allocation",
                schema: "funds",
                table: "fund_linked_releases",
                column: "allocation_id",
                principalSchema: "funds",
                principalTable: "fund_allocations",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.Sql($"""
                DO $$
                DECLARE
                    report record;
                    stage text := 'after';
                BEGIN
                    {ReportTotals}
                END $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The old schema has one position per fund and account in the account currency (ADR-0032 §5). Checked first, before
            // any write.
            migrationBuilder.Sql($"""
                DO $$
                DECLARE
                    problems text;
                BEGIN
                    SELECT string_agg(p.problem || ' ' || p.position_id, '; ') INTO problems FROM ({DownProblemsReportSql}) p;
                    IF problems IS NOT NULL THEN
                        RAISE EXCEPTION 'ReservePositions cannot be reverted: positions the old schema cannot hold exist (%); restore the old schema only from an agreed copy (ADR-0032 §5)', problems
                            USING HINT = 'Run ReservePositions.DownProblemsReportSql for the list.';
                    END IF;
                END $$;
                """);

            // ---- fund_linked_releases ----
            migrationBuilder.DropForeignKey(
                name: "fk_fund_linked_releases_allocation",
                schema: "funds",
                table: "fund_linked_releases");

            migrationBuilder.DropIndex(
                name: "ix_fund_linked_releases_allocation",
                schema: "funds",
                table: "fund_linked_releases");

            migrationBuilder.DropPrimaryKey(
                name: "pk_fund_linked_releases",
                schema: "funds",
                table: "fund_linked_releases");

            migrationBuilder.Sql("ALTER TABLE funds.fund_linked_releases ALTER COLUMN account_id SET NOT NULL;");

            migrationBuilder.DropColumn(
                name: "allocation_id",
                schema: "funds",
                table: "fund_linked_releases");

            migrationBuilder.AddPrimaryKey(
                name: "pk_fund_linked_releases",
                schema: "funds",
                table: "fund_linked_releases",
                columns: new[] { "fund_id", "operation_id", "account_id" });

            // ---- fund_reserve_entries ----
            migrationBuilder.DropIndex(
                name: "ix_fund_reserve_entries_allocation",
                schema: "funds",
                table: "fund_reserve_entries");

            migrationBuilder.Sql("ALTER TABLE funds.fund_reserve_entries ALTER COLUMN account_id SET NOT NULL;");

            migrationBuilder.DropColumn(
                name: "allocation_id",
                schema: "funds",
                table: "fund_reserve_entries");

            // ---- fund_allocations: the id stays, nullable and unmapped ----
            migrationBuilder.DropIndex(
                name: "ux_fund_allocations_account_position",
                schema: "funds",
                table: "fund_allocations");

            migrationBuilder.DropIndex(
                name: "ux_fund_allocations_wallet_position",
                schema: "funds",
                table: "fund_allocations");

            migrationBuilder.DropPrimaryKey(
                name: "pk_fund_allocations",
                schema: "funds",
                table: "fund_allocations");

            migrationBuilder.Sql("""
                ALTER TABLE funds.fund_allocations ALTER COLUMN account_id SET NOT NULL;
                ALTER TABLE funds.fund_allocations ALTER COLUMN id DROP NOT NULL;
                """);

            migrationBuilder.AddPrimaryKey(
                name: "pk_fund_allocations",
                schema: "funds",
                table: "fund_allocations",
                columns: new[] { "fund_id", "account_id" });
        }
    }
}
