using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LupexWallet.Debts.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Issue #140 (ADR-0026 §11): the creditor dictionary is removed, a loan stores its creditor as text.
    /// <list type="number">
    /// <item>debts.loans.creditor_name is added nullable and filled for every loan — cancelled and repaid ones included —
    /// from debts.creditors by creditor_id, regardless of is_active (a deactivated creditor keeps its loans' name).</item>
    /// <item>Check before anything is dropped: every loan has a name, it equals btrim of its creditor's name and is
    /// 1–200 characters long. Otherwise the migration raises an exception and its transaction is rolled back — nothing
    /// changes, the dictionary and creditor_id stay.</item>
    /// <item>The unmapped legacy table debts.debts (kept until the owner approves dropping it, ADR-0010 B16) references
    /// the dictionary by fk_debts_creditor: it gets its own creditor_name copy (checked for completeness the same way),
    /// its creditor_id stays as a plain legacy value and the FK is dropped. No legacy row is deleted.</item>
    /// <item>Then creditor_name becomes NOT NULL with ck_loans_creditor_name, and fk_loans_creditor, ix_loans_creditor,
    /// debts.loans.creditor_id and debts.creditors are dropped.</item>
    /// </list>
    /// Down rebuilds a dictionary from the names without losing any of them: the legacy debts get creditors with their old
    /// ids and copied names, every distinct loan creditor name (exact text) gets a creditor (reusing one of a legacy debt with
    /// the same name), all active; the FKs and the index come back. Deactivation and creditors no loan or debt used are not
    /// restored — they are gone with the dictionary. A legacy debt without a copied name makes Down fail, changing nothing.
    /// </summary>
    public partial class LoanCreditorName : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "creditor_name",
                schema: "debts",
                table: "loans",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.Sql(
                """
                UPDATE debts.loans l
                SET creditor_name = btrim(c.name)
                FROM debts.creditors c
                WHERE c.id = l.creditor_id;

                DO $check$
                DECLARE
                    mismatched integer;
                BEGIN
                    SELECT count(*) INTO mismatched
                    FROM debts.loans l
                    LEFT JOIN debts.creditors c ON c.id = l.creditor_id
                    WHERE c.id IS NULL
                       OR l.creditor_name IS NULL
                       OR l.creditor_name IS DISTINCT FROM btrim(c.name)
                       OR char_length(l.creditor_name) NOT BETWEEN 1 AND 200;
                    IF mismatched > 0 THEN
                        RAISE EXCEPTION 'LoanCreditorName: % loan(s) without a valid creditor name (1-200 characters after trim); migration rolled back', mismatched;
                    END IF;

                    IF to_regclass('debts.debts') IS NOT NULL THEN
                        ALTER TABLE debts.debts ADD COLUMN IF NOT EXISTS creditor_name character varying(200) NULL;
                        UPDATE debts.debts d SET creditor_name = c.name FROM debts.creditors c WHERE c.id = d.creditor_id;

                        SELECT count(*) INTO mismatched
                        FROM debts.debts d
                        LEFT JOIN debts.creditors c ON c.id = d.creditor_id
                        WHERE c.id IS NULL OR d.creditor_name IS DISTINCT FROM c.name;
                        IF mismatched > 0 THEN
                            RAISE EXCEPTION 'LoanCreditorName: % legacy debt(s) without a copied creditor name; migration rolled back', mismatched;
                        END IF;

                        ALTER TABLE debts.debts DROP CONSTRAINT IF EXISTS fk_debts_creditor;
                    END IF;
                END
                $check$;
                """);

            migrationBuilder.AlterColumn<string>(
                name: "creditor_name",
                schema: "debts",
                table: "loans",
                type: "character varying(200)",
                maxLength: 200,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(200)",
                oldMaxLength: 200,
                oldNullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_loans_creditor_name",
                schema: "debts",
                table: "loans",
                sql: "creditor_name = btrim(creditor_name) AND char_length(creditor_name) BETWEEN 1 AND 200");

            migrationBuilder.DropForeignKey(
                name: "fk_loans_creditor",
                schema: "debts",
                table: "loans");

            migrationBuilder.DropIndex(
                name: "ix_loans_creditor",
                schema: "debts",
                table: "loans");

            migrationBuilder.DropColumn(
                name: "creditor_id",
                schema: "debts",
                table: "loans");

            migrationBuilder.DropTable(
                name: "creditors",
                schema: "debts");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "creditors",
                schema: "debts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_creditors", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_creditors_name",
                schema: "debts",
                table: "creditors",
                columns: new[] { "name", "created_at" });

            migrationBuilder.AddColumn<Guid>(
                name: "creditor_id",
                schema: "debts",
                table: "loans",
                type: "uuid",
                nullable: true);

            migrationBuilder.Sql(
                """
                DO $restore$
                BEGIN
                    IF to_regclass('debts.debts') IS NOT NULL THEN
                        IF EXISTS (SELECT 1 FROM debts.debts WHERE creditor_name IS NULL) THEN
                            RAISE EXCEPTION 'LoanCreditorName cannot be reverted: a legacy debt has no copied creditor name';
                        END IF;

                        INSERT INTO debts.creditors (id, name, is_active, created_at, updated_at)
                        SELECT DISTINCT ON (d.creditor_id) d.creditor_id, d.creditor_name, true, d.created_at, d.updated_at
                        FROM debts.debts d
                        ORDER BY d.creditor_id, d.created_at;
                    END IF;

                    INSERT INTO debts.creditors (id, name, is_active, created_at, updated_at)
                    SELECT gen_random_uuid(), l.creditor_name, true, min(l.created_at), max(l.updated_at)
                    FROM debts.loans l
                    WHERE NOT EXISTS (SELECT 1 FROM debts.creditors c WHERE c.name = l.creditor_name)
                    GROUP BY l.creditor_name;

                    UPDATE debts.loans l
                    SET creditor_id = (SELECT c.id FROM debts.creditors c WHERE c.name = l.creditor_name ORDER BY c.created_at, c.id LIMIT 1);

                    IF to_regclass('debts.debts') IS NOT NULL THEN
                        ALTER TABLE debts.debts DROP COLUMN creditor_name;
                        ALTER TABLE debts.debts ADD CONSTRAINT fk_debts_creditor FOREIGN KEY (creditor_id)
                            REFERENCES debts.creditors (id) ON DELETE RESTRICT;
                    END IF;
                END
                $restore$;
                """);

            migrationBuilder.AlterColumn<Guid>(
                name: "creditor_id",
                schema: "debts",
                table: "loans",
                type: "uuid",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_loans_creditor",
                schema: "debts",
                table: "loans",
                column: "creditor_id");

            migrationBuilder.AddForeignKey(
                name: "fk_loans_creditor",
                schema: "debts",
                table: "loans",
                column: "creditor_id",
                principalSchema: "debts",
                principalTable: "creditors",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.DropCheckConstraint(
                name: "ck_loans_creditor_name",
                schema: "debts",
                table: "loans");

            migrationBuilder.DropColumn(
                name: "creditor_name",
                schema: "debts",
                table: "loans");
        }
    }
}
