using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LupexWallet.Budgeting.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Issue #141, ADR-0010 §5: a category stores selected tree nodes and covers their whole branches, so a node whose nearest
    /// explicitly assigned strict ancestor is a node of the <b>same</b> category is redundant («Еда и напитки» and «Еда и
    /// напитки / Мясо» in one category). Such rows are removed: the coverage of every category — and so every budget
    /// execution, analytics and plan — stays exactly the same. A node under an exception of another category («Еда и
    /// напитки» → A, «… / Алкоголь» → B, «… / Алкоголь / Пиво» → A) is not redundant and stays. Data only, no schema change;
    /// reads <c>reference_data.operation_types</c> (ReferenceData migrates before Budgeting, <c>ModuleDatabases</c>).
    /// </summary>
    public partial class NormalizeBranchMembership : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF to_regclass('reference_data.operation_types') IS NULL THEN
                        RETURN;
                    END IF;

                    WITH RECURSIVE ancestors AS (
                        SELECT m.operation_type_id AS type_id, t.parent_id AS ancestor_id, 1 AS depth
                        FROM budgeting.expense_category_operation_types m
                        JOIN reference_data.operation_types t ON t.id = m.operation_type_id
                        WHERE t.parent_id IS NOT NULL
                        UNION ALL
                        SELECT a.type_id, t.parent_id, a.depth + 1
                        FROM ancestors a
                        JOIN reference_data.operation_types t ON t.id = a.ancestor_id
                        WHERE t.parent_id IS NOT NULL AND a.depth < 10000
                    ),
                    nearest AS (
                        SELECT DISTINCT ON (a.type_id) a.type_id, m.expense_category_id AS owner_id
                        FROM ancestors a
                        JOIN budgeting.expense_category_operation_types m ON m.operation_type_id = a.ancestor_id
                        ORDER BY a.type_id, a.depth
                    )
                    DELETE FROM budgeting.expense_category_operation_types e
                    USING nearest n
                    WHERE e.operation_type_id = n.type_id AND e.expense_category_id = n.owner_id;
                END $$;
                """);
        }

        /// <summary>
        /// Nothing to restore: the removed rows were redundant (the coverage is identical without them), so rolling the
        /// schema back loses no budget information.
        /// </summary>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
        }
    }
}
