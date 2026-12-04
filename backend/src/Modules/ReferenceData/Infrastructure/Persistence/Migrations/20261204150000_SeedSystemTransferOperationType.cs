using LupexWallet.ReferenceData.Infrastructure;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LupexWallet.ReferenceData.Infrastructure.Migrations
{
    /// <summary>
    /// Seeds the system "Перевод" operation type (behavior Transfer, id 5f3b0c1e-…; issue #45).
    /// Superseded by ADR-0014 §2: migration OperationBehaviorAsCode deactivates this row (a transfer has no
    /// operation type any more); the migration is kept for the history of already migrated databases.
    /// A transfer's legs need an active Transfer-behavior type, and the UI deliberately cannot create one,
    /// so before this migration no transfer could be created on a database nobody seeded by hand.
    /// Data only: the model is unchanged, so there is no model snapshot change.
    /// The name must not break ux_operation_types_active_name (lower(name) among active types): if
    /// "Перевод" is taken in any case, "Перевод (системный)" is used, then a name with the id prefix.
    /// </summary>
    [DbContext(typeof(ReferenceDataDbContext))]
    [Migration("20261204150000_SeedSystemTransferOperationType")]
    public partial class SeedSystemTransferOperationType : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
INSERT INTO reference_data.operation_types (id, name, behavior_kind_id, is_active, created_at, updated_at)
SELECT '5f3b0c1e-8a2d-4c6b-9e71-2d4a6f8b9c10',
       CASE WHEN NOT EXISTS (SELECT 1 FROM reference_data.operation_types WHERE is_active AND lower(name) = lower('Перевод'))
                THEN 'Перевод'
            WHEN NOT EXISTS (SELECT 1 FROM reference_data.operation_types WHERE is_active AND lower(name) = lower('Перевод (системный)'))
                THEN 'Перевод (системный)'
            ELSE 'Перевод (системный, 5f3b0c1e)' END,
       '107ca9ff-3b38-4a58-85d7-236703f49a46', true, now(), now()
ON CONFLICT (id) DO NOTHING;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Transfers' legs may reference the row (operations keep the id), so it is left in place.
        }
    }
}
