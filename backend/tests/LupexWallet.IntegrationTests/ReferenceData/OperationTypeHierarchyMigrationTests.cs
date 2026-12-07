using FluentAssertions;
using LupexWallet.IntegrationTests.Infrastructure;
using LupexWallet.ReferenceData.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace LupexWallet.IntegrationTests.ReferenceData;

/// <summary>
/// Migration OperationTypeHierarchy (ADR-0018, issue #65) on rows of the flat reference: ids, behavior and activity are
/// kept, every row becomes a root, sort_order is deterministic per behavior (name, created_at, id). The test rolls the
/// ReferenceData schema back to the previous migration, seeds rows, migrates again and always leaves the database at the
/// latest migration.
/// </summary>
public sealed class OperationTypeHierarchyMigrationTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private const string PreviousMigration = "20261204190359_OperationBehaviorAsCode";

    private async Task MigrateAsync(string? target = null)
    {
        using var scope = Fixture.Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ReferenceDataDbContext>().Database.GetService<IMigrator>().MigrateAsync(target);
    }

    private static async Task ExecAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task Up_KeepsIdsBehaviorAndActivity_RowsBecomeOrderedRoots_DownRestoresFlatSchema()
    {
        var ids = Enumerable.Range(1, 6).Select(i => Guid.Parse($"00000000-0000-0000-0000-00000000010{i}")).ToArray();
        await using var connection = await Fixture.OpenConnectionAsync();
        try
        {
            await MigrateAsync(PreviousMigration);
            await ExecAsync(connection, $"""
                INSERT INTO reference_data.operation_types (id, name, behavior_kind, is_active, created_at, updated_at) VALUES
                  ('{ids[0]}', 'Транспорт', 'Expense', true, '2026-01-01', '2026-01-01'),
                  ('{ids[1]}', 'Еда', 'Expense', true, '2026-01-02', '2026-01-02'),
                  ('{ids[2]}', 'Аренда', 'Expense', false, '2026-01-03', '2026-01-03'),
                  ('{ids[3]}', 'Зарплата', 'Income', true, '2026-01-01', '2026-01-01'),
                  ('{ids[4]}', 'Правка', 'DeltaAdjustment', true, '2026-01-01', '2026-01-01'),
                  ('{ids[5]}', 'Перевод', 'Transfer', false, '2026-01-01', '2026-01-01');
                """);

            await MigrateAsync();

            var rows = new Dictionary<Guid, (string Behavior, bool IsActive, Guid? ParentId, int SortOrder, DateTimeOffset UpdatedAt)>();
            await using (var command = connection.CreateCommand())
            {
                command.CommandText = "SELECT id, behavior_kind, is_active, parent_id, sort_order, updated_at FROM reference_data.operation_types";
                await using var reader = await command.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                {
                    rows[reader.GetGuid(0)] = (reader.GetString(1), reader.GetBoolean(2), reader.IsDBNull(3) ? null : reader.GetGuid(3),
                        reader.GetInt32(4), reader.GetFieldValue<DateTimeOffset>(5));
                }
            }

            rows.Keys.Should().BeEquivalentTo(ids, "ID не меняются, строк не теряется");
            rows.Values.Should().OnlyContain(r => r.ParentId == null, "все существующие типы становятся корнями");
            rows[ids[2]].IsActive.Should().BeFalse();
            rows[ids[5]].Behavior.Should().Be("Transfer");
            rows[ids[0]].UpdatedAt.Should().Be(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), "строки не «трогаются» кроме новых колонок");

            // Expense by name: Аренда 0, Еда 1, Транспорт 2; other behaviors start at 0.
            (rows[ids[2]].SortOrder, rows[ids[1]].SortOrder, rows[ids[0]].SortOrder).Should().Be((0, 1, 2));
            rows[ids[3]].SortOrder.Should().Be(0);
            rows[ids[4]].SortOrder.Should().Be(0);

            // The sibling index replaces the global one: same name under another parent is fine, same active sibling is not.
            await ExecAsync(connection, $"""
                INSERT INTO reference_data.operation_types (id, name, behavior_kind, is_active, created_at, updated_at, parent_id, sort_order)
                VALUES (gen_random_uuid(), 'Транспорт', 'Expense', true, now(), now(), '{ids[1]}', 0);
                """);
            var duplicate = async () => await ExecAsync(connection, """
                INSERT INTO reference_data.operation_types (id, name, behavior_kind, is_active, created_at, updated_at, sort_order)
                VALUES (gen_random_uuid(), ' ', 'Expense', true, now(), now(), 0);
                UPDATE reference_data.operation_types SET name = 'ЕДА' WHERE name = ' ';
                """);
            await duplicate.Should().ThrowAsync<PostgresException>().Where(e => e.ConstraintName == "ux_operation_types_active_sibling_name");

            var badColor = async () => await ExecAsync(connection, $"UPDATE reference_data.operation_types SET color = 'red' WHERE id = '{ids[0]}'");
            await badColor.Should().ThrowAsync<PostgresException>().Where(e => e.ConstraintName == "ck_operation_types_color");
            var parentDelete = async () => await ExecAsync(connection, $"DELETE FROM reference_data.operation_types WHERE id = '{ids[1]}'");
            await parentDelete.Should().ThrowAsync<PostgresException>().Where(e => e.SqlState == PostgresErrorCodes.ForeignKeyViolation);

            // Down on a flat reference restores the old schema (the extra child is removed first: Down needs unique names).
            await ExecAsync(connection, "DELETE FROM reference_data.operation_types WHERE parent_id IS NOT NULL");
            await MigrateAsync(PreviousMigration);
            await using (var command = connection.CreateCommand())
            {
                command.CommandText = "SELECT count(*) FROM information_schema.columns WHERE table_schema = 'reference_data' AND table_name = 'operation_types' AND column_name IN ('parent_id', 'sort_order', 'icon', 'color')";
                ((long)(await command.ExecuteScalarAsync())!).Should().Be(0);
            }

            // Down restores the original InitialCreate index — lower(name) among the active types, case ignored.
            var caseDuplicate = async () => await ExecAsync(connection, """
                INSERT INTO reference_data.operation_types (id, name, behavior_kind, is_active, created_at, updated_at)
                VALUES (gen_random_uuid(), 'ТРАНСПОРТ', 'Income', true, now(), now());
                """);
            await caseDuplicate.Should().ThrowAsync<PostgresException>().Where(e => e.ConstraintName == "ux_operation_types_active_name");
        }
        finally
        {
            await MigrateAsync();
        }
    }
}
