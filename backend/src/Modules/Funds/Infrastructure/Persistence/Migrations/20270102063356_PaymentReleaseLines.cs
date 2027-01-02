using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LupexWallet.Funds.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// ADR-0032 §4 (issue #159, contract §1.4): the lines of a linked payment release. funds.fund_linked_releases gets the paying
    /// account (source_account_id — part of the new key (fund_id, operation_id, allocation_id, source_account_id)), the part of the
    /// payment used (source_amount, in the source account currency) and the rate used (rate — units of the position currency per one
    /// unit of the source currency, NULL for one currency; rate_kind Same | Payment | Manual | Historical; rate_date — the date of a
    /// historical rate). amount keeps its meaning: what is released now, in the position currency (0 after the cancellation).
    /// <para>
    /// Data: every existing line is addressed and in the account currency (#157: the old payment path released only the addressed
    /// position in the account currency), so it is filled as source_account_id = account_id, source_amount = amount,
    /// rate_kind = 'Same' (rate and rate_date NULL). No amount changes; only the key and the new columns are written. Zero lines
    /// (cancelled) and partly restored lines keep their amount. A line without an account (impossible before #159) stops the
    /// migration before any write, listing the ids (<see cref="ProblemsReportSql"/>). The lines per position currency (count, zero
    /// lines, amount) are reported by RAISE NOTICE before and after (<see cref="TotalsReportSql"/> — the same numbers for a
    /// reconciliation of a copy).
    /// </para>
    /// <para>
    /// Down is lossless while every (fund, operation, position) has at most one line, every line is rate_kind 'Same' and its
    /// source_account_id equals account_id (NULL compared as a value: a line of a general position never passes). Otherwise Down
    /// refuses before any write (RAISE EXCEPTION with the ids, <see cref="DownProblemsReportSql"/>): the old key cannot hold two
    /// paying accounts of one position, and the old model reads the amount as released from the position's own account in its
    /// currency — a line paid by another account or through a rate would be silently reinterpreted. The old schema is then
    /// restored only from an agreed copy (ADR-0032 §5). Merged on staging only under the migration HOLD of #174.
    /// </para>
    /// <para>
    /// funds.payment_release_facts (critic GPT_FIX 0201 of #174): one row per processed linked payment — the fingerprint of its
    /// facts and whether its distribution counts now; the repeat of a payment is decided by it, not by the lines. Created empty (the
    /// existing lines keep the former rule until the payment is processed again); Down drops it after the checks above.
    /// </para>
    /// </summary>
    public partial class PaymentReleaseLines : Migration
    {
        /// <summary>Lines the migration cannot fill (a line without an account): kind and ids. Empty on consistent data.</summary>
        public const string ProblemsReportSql = """
            SELECT 'linked release without an account' AS problem,
                   r.fund_id::text || '/' || r.operation_id::text || '/' || r.allocation_id::text AS row_id
            FROM funds.fund_linked_releases r
            WHERE r.account_id IS NULL
            ORDER BY 1, 2
            """;

        /// <summary>
        /// The lines per position currency — the same before and after Up and after Down/Up: count, zero (cancelled) lines, the
        /// released amount now.
        /// </summary>
        public const string TotalsReportSql = """
            SELECT a.currency_id, count(*) AS lines, count(*) FILTER (WHERE r.amount = 0) AS zero_lines, sum(r.amount) AS amount
            FROM funds.fund_linked_releases r
            JOIN funds.fund_allocations a ON a.id = r.allocation_id
            GROUP BY a.currency_id
            ORDER BY a.currency_id
            """;

        /// <summary>
        /// Lines the old schema cannot hold (Down refuses): several paying accounts of one position, a rate other than one
        /// currency, a paying account other than the position's account (a general position included — IS DISTINCT FROM, NULL is
        /// never skipped). Empty — Down is lossless.
        /// </summary>
        public const string DownProblemsReportSql = """
            SELECT 'several paying accounts of one position' AS problem,
                   r.fund_id::text || '/' || r.operation_id::text || '/' || r.allocation_id::text || '/' || r.source_account_id::text AS row_id
            FROM funds.fund_linked_releases r
            WHERE (r.fund_id, r.operation_id, r.allocation_id) IN (
                SELECT fund_id, operation_id, allocation_id FROM funds.fund_linked_releases
                GROUP BY fund_id, operation_id, allocation_id HAVING count(*) > 1)
            UNION ALL
            SELECT 'released through a rate',
                   r.fund_id::text || '/' || r.operation_id::text || '/' || r.allocation_id::text || '/' || r.source_account_id::text
            FROM funds.fund_linked_releases r
            WHERE r.rate_kind <> 'Same'
            UNION ALL
            SELECT 'paid by another account than the position''s',
                   r.fund_id::text || '/' || r.operation_id::text || '/' || r.allocation_id::text || '/' || r.source_account_id::text
            FROM funds.fund_linked_releases r
            WHERE r.source_account_id IS DISTINCT FROM r.account_id
            ORDER BY 1, 2
            """;

        private const string ReportTotals = $"""
            FOR report IN {TotalsReportSql} LOOP
                RAISE NOTICE 'PaymentReleaseLines (ADR-0032 §4) %: currency % lines % (zero %) amount %',
                    stage, report.currency_id, report.lines, report.zero_lines, report.amount;
            END LOOP;
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Checked first, before any write.
            migrationBuilder.Sql($"""
                DO $$
                DECLARE
                    problems text;
                    report record;
                    stage text := 'before';
                BEGIN
                    SELECT string_agg(p.problem || ' ' || p.row_id, '; ') INTO problems FROM ({ProblemsReportSql}) p;
                    IF problems IS NOT NULL THEN
                        RAISE EXCEPTION 'PaymentReleaseLines (ADR-0032 §4): linked releases that cannot be filled, nothing was changed: %', problems
                            USING HINT = 'Run PaymentReleaseLines.ProblemsReportSql, fix the rows from an agreed copy, then run the migration again.';
                    END IF;
                    {ReportTotals}
                END $$;
                """);

            migrationBuilder.Sql("""
                ALTER TABLE funds.fund_linked_releases
                    ADD COLUMN source_account_id uuid,
                    ADD COLUMN source_amount numeric,
                    ADD COLUMN rate numeric,
                    ADD COLUMN rate_kind text,
                    ADD COLUMN rate_date date;
                """);

            // Every existing line: addressed, in the account currency, released from its own account (#157).
            migrationBuilder.Sql("""
                UPDATE funds.fund_linked_releases
                SET source_account_id = account_id, source_amount = amount, rate_kind = 'Same';
                """);

            migrationBuilder.Sql("""
                ALTER TABLE funds.fund_linked_releases
                    ALTER COLUMN source_account_id SET NOT NULL,
                    ALTER COLUMN source_amount SET NOT NULL,
                    ALTER COLUMN rate_kind SET NOT NULL;
                """);

            migrationBuilder.DropPrimaryKey(
                name: "pk_fund_linked_releases",
                schema: "funds",
                table: "fund_linked_releases");

            migrationBuilder.AddPrimaryKey(
                name: "pk_fund_linked_releases",
                schema: "funds",
                table: "fund_linked_releases",
                columns: new[] { "fund_id", "operation_id", "allocation_id", "source_account_id" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_fund_linked_releases_rate_kind",
                schema: "funds",
                table: "fund_linked_releases",
                sql: "rate_kind IN ('Same', 'Payment', 'Manual', 'Historical')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_fund_linked_releases_source_amount_non_negative",
                schema: "funds",
                table: "fund_linked_releases",
                sql: "source_amount >= 0");

            // The processed facts of a linked payment (critic GPT_FIX 0201 of #174): created empty — a payment processed before
            // keeps the former repeat rule until its next processing (PaymentReleaseService.IsRepeat).
            migrationBuilder.CreateTable(
                name: "payment_release_facts",
                schema: "funds",
                columns: table => new
                {
                    operation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    fingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    is_released = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_payment_release_facts", x => x.operation_id);
                });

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
            // The old key is (fund, operation, position) and the old model reads a line as released from the position's own
            // account in its currency. Checked first, before any write.
            migrationBuilder.Sql($"""
                DO $$
                DECLARE
                    problems text;
                BEGIN
                    SELECT string_agg(p.problem || ' ' || p.row_id, '; ') INTO problems FROM ({DownProblemsReportSql}) p;
                    IF problems IS NOT NULL THEN
                        RAISE EXCEPTION 'PaymentReleaseLines cannot be reverted: linked releases the old schema cannot hold exist (%); restore the old schema only from an agreed copy (ADR-0032 §5)', problems
                            USING HINT = 'Run PaymentReleaseLines.DownProblemsReportSql for the list.';
                    END IF;
                END $$;
                """);

            // The old model keeps no processed facts (its repeat rule reads the lines only): nothing it needs is lost.
            migrationBuilder.DropTable(
                name: "payment_release_facts",
                schema: "funds");

            migrationBuilder.DropPrimaryKey(
                name: "pk_fund_linked_releases",
                schema: "funds",
                table: "fund_linked_releases");

            migrationBuilder.DropCheckConstraint(
                name: "ck_fund_linked_releases_rate_kind",
                schema: "funds",
                table: "fund_linked_releases");

            migrationBuilder.DropCheckConstraint(
                name: "ck_fund_linked_releases_source_amount_non_negative",
                schema: "funds",
                table: "fund_linked_releases");

            migrationBuilder.Sql("""
                ALTER TABLE funds.fund_linked_releases
                    DROP COLUMN source_account_id,
                    DROP COLUMN source_amount,
                    DROP COLUMN rate,
                    DROP COLUMN rate_kind,
                    DROP COLUMN rate_date;
                """);

            migrationBuilder.AddPrimaryKey(
                name: "pk_fund_linked_releases",
                schema: "funds",
                table: "fund_linked_releases",
                columns: new[] { "fund_id", "operation_id", "allocation_id" });
        }
    }
}
