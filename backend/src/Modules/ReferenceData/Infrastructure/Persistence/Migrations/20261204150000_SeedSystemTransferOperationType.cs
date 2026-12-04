using LupexWallet.ReferenceData.Infrastructure;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LupexWallet.ReferenceData.Infrastructure.Migrations
{
    /// <summary>
    /// Seeds the system "Перевод" operation type (behavior Transfer, id OperationType.SystemTransferId).
    /// A transfer's legs need an active Transfer-behavior type, and the UI deliberately cannot create one,
    /// so before this migration no transfer could be created on a database nobody seeded by hand.
    /// Data only: the model is unchanged, so there is no model snapshot change.
    /// If an active type is already named "Перевод", the system one is named "Перевод (системный)"
    /// to keep ux_operation_types_active_name.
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
       CASE WHEN EXISTS (SELECT 1 FROM reference_data.operation_types WHERE is_active AND name = 'Перевод')
            THEN 'Перевод (системный)' ELSE 'Перевод' END,
       '107ca9ff-3b38-4a58-85d7-236703f49a46', true, now(), now()
ON CONFLICT (id) DO UPDATE SET is_active = true, updated_at = now();");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Transfers' legs may reference the row (operations keep the id), so it is left in place.
        }
    }
}
