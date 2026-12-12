using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LupexWallet.ReferenceData.Infrastructure.Persistence.Migrations
{
    /// <summary>ADR-0020 §1 (R0, #84): singleton reference_data.user_settings with the IANA time zone. Add-only.</summary>
    public partial class UserSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "user_settings",
                schema: "reference_data",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    time_zone_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    is_time_zone_default = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_user_settings", x => x.id);
                    table.CheckConstraint("ck_user_settings_singleton", "id = '00000000-0000-0000-0000-000000000001'");
                });

            // ADR-0020 §1: the only row. Existing data keeps the UTC business date (the behaviour before R0) until the
            // user chooses a zone; is_time_zone_default = true lets the UI show that UTC was set by the migration.
            migrationBuilder.Sql(
                "INSERT INTO reference_data.user_settings (id, time_zone_id, is_time_zone_default, created_at, updated_at) " +
                "VALUES ('00000000-0000-0000-0000-000000000001', 'UTC', TRUE, now(), now()) ON CONFLICT (id) DO NOTHING;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "user_settings",
                schema: "reference_data");
        }
    }
}
