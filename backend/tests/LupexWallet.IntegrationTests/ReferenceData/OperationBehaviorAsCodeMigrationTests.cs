using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using LupexWallet.IntegrationTests.Infrastructure;
using LupexWallet.ReferenceData.Application;
using LupexWallet.ReferenceData.Infrastructure;
using LupexWallet.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace LupexWallet.IntegrationTests.ReferenceData;

/// <summary>
/// Migration OperationBehaviorAsCode (issue #46, ADR-0014 §2, PROGRESS П46.4 п.1) on rows in the pre-#46 format.
/// The shared test database is rolled back to the previous ReferenceData migration, legacy rows are seeded with SQL
/// (behavior_kind_id → operation_behavior_kinds), and the migration is applied again — exactly what happens to a
/// database that already holds such rows. A test always leaves the database migrated to the latest version.
/// </summary>
public sealed class OperationBehaviorAsCodeMigrationTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private const string PreviousMigration = "20261204150000_SeedSystemTransferOperationType";
    private static readonly Guid SystemTransferTypeId = new("5f3b0c1e-8a2d-4c6b-9e71-2d4a6f8b9c10");

    private static readonly Guid IncomeKindId = new("24064f7c-82b3-4407-a1bb-b3706c0643c1");
    private static readonly Guid ExpenseKindId = new("d042ac13-0644-4ded-8fdd-518e6035b107");
    private static readonly Guid TransferKindId = new("107ca9ff-3b38-4a58-85d7-236703f49a46");
    private static readonly Guid AdjustmentKindId = new("322fb879-0c8e-464e-bca1-9e84964ad232");

    private static readonly Guid Salary = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid Food = Guid.Parse("00000000-0000-0000-0000-000000000002");
    private static readonly Guid Fix = Guid.Parse("00000000-0000-0000-0000-000000000003");
    private static readonly Guid UserTransfer = Guid.Parse("00000000-0000-0000-0000-000000000004");
    private static readonly Guid OldInactiveExpense = Guid.Parse("00000000-0000-0000-0000-000000000005");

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

    private sealed record Row(string? BehaviorKind, Guid? BehaviorKindId, bool IsActive, DateTimeOffset UpdatedAt);

    private static async Task<Dictionary<Guid, Row>> ReadRowsAsync(NpgsqlConnection connection, bool withCode = true)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = withCode
            ? "SELECT id, behavior_kind, behavior_kind_id, is_active, updated_at FROM reference_data.operation_types"
            : "SELECT id, NULL::text, behavior_kind_id, is_active, updated_at FROM reference_data.operation_types";
        var rows = new Dictionary<Guid, Row>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            rows[reader.GetGuid(0)] = new Row(
                reader.IsDBNull(1) ? null : reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetGuid(2),
                reader.GetBoolean(3), reader.GetFieldValue<DateTimeOffset>(4));
        }

        return rows;
    }

    private static async Task<long> CountAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (long)(await command.ExecuteScalarAsync())!;
    }

    /// <summary>Rolls back to the pre-#46 schema and seeds the legacy rows the way the old code wrote them.</summary>
    private async Task SeedLegacyAsync(NpgsqlConnection connection)
    {
        await MigrateAsync(PreviousMigration);
        await ExecAsync(connection, $"""
            INSERT INTO reference_data.operation_types (id, name, behavior_kind_id, is_active, created_at, updated_at) VALUES
              ('{SystemTransferTypeId}', 'Перевод', '{TransferKindId}', true, '2026-01-01', '2026-01-01'),
              ('{Salary}', 'Зарплата', '{IncomeKindId}', true, '2026-01-01', '2026-01-01'),
              ('{Food}', 'Еда', '{ExpenseKindId}', true, '2026-01-01', '2026-01-01'),
              ('{Fix}', 'Правка', '{AdjustmentKindId}', true, '2026-01-01', '2026-01-01'),
              ('{UserTransfer}', 'Мой перевод', '{TransferKindId}', true, '2026-01-01', '2026-01-01'),
              ('{OldInactiveExpense}', 'Старое', '{ExpenseKindId}', false, '2026-01-01', '2026-01-01')
            ON CONFLICT (id) DO NOTHING;
            """);
    }

    [Fact]
    public async Task Up_FillsBehaviorFromOldCodes_DeactivatesTransferTypes_KeepsOldColumnAndTable()
    {
        await using var connection = await Fixture.OpenConnectionAsync();
        try
        {
            await SeedLegacyAsync(connection);

            await MigrateAsync();

            var rows = await ReadRowsAsync(connection);
            rows[Salary].Should().Be(rows[Salary] with { BehaviorKind = "Income", BehaviorKindId = IncomeKindId, IsActive = true });
            rows[Food].BehaviorKind.Should().Be("Expense");
            rows[Fix].BehaviorKind.Should().Be("DeltaAdjustment", "старый код Adjustment = DeltaAdjustment");
            rows[OldInactiveExpense].Should().Be(rows[OldInactiveExpense] with { BehaviorKind = "Expense", IsActive = false });
            rows[Salary].UpdatedAt.Should().Be(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), "у обычных типов ничего не меняется");

            foreach (var transferType in new[] { SystemTransferTypeId, UserTransfer })
            {
                rows[transferType].BehaviorKind.Should().Be("Transfer", "смысл строки сохраняется для истории");
                rows[transferType].BehaviorKindId.Should().Be(TransferKindId);
                rows[transferType].IsActive.Should().BeFalse("у перевода больше нет типа операции");
                rows[transferType].UpdatedAt.Should().BeAfter(new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.Zero));
            }

            (await CountAsync(connection, "SELECT count(*) FROM reference_data.operation_behavior_kinds")).Should().Be(4);

            // The new column is guarded by the CHECK; the old one is nullable now (new types do not fill it).
            var bad = async () => await ExecAsync(connection,
                "UPDATE reference_data.operation_types SET behavior_kind = 'StatedBalanceCorrection' WHERE id = '" + Salary + "'");
            await bad.Should().ThrowAsync<PostgresException>().Where(e => e.ConstraintName == "ck_operation_types_behavior_kind");

            // Through the API: legacy Transfer types are listed only as inactive and are not usable by the lookup.
            await AuthenticateAsync();
            var active = await Client.GetStringAsync("/api/v1/operation-types");
            active.Should().NotContain(SystemTransferTypeId.ToString()).And.Contain(Salary.ToString());
            var all = await Client.GetStringAsync("/api/v1/operation-types?includeInactive=true");
            all.Should().Contain($"\"id\":\"{UserTransfer}\",\"name\":\"Мой перевод\",\"behaviorKind\":\"Transfer\",\"isActive\":false");

            using var scope = Fixture.Factory.Services.CreateScope();
            var lookup = scope.ServiceProvider.GetRequiredService<IOperationTypeLookup>();
            (await lookup.GetAsync(new OperationTypeId(Fix), CancellationToken.None))!.Behavior.Should().Be(OperationKind.DeltaAdjustment);
            (await lookup.GetAsync(new OperationTypeId(SystemTransferTypeId), CancellationToken.None))
                .Should().Be(new OperationTypeLookupResult(new OperationTypeId(SystemTransferTypeId), "Перевод", OperationKind.Transfer, false));
#pragma warning disable CS0618 // obsolete S0 member: kept until S6, finds no transfer type any more
            (await lookup.FindActiveByBehaviorKindCodeAsync("Transfer", CancellationToken.None)).Should().BeNull();
            (await lookup.FindActiveByBehaviorKindCodeAsync("Adjustment", CancellationToken.None))!.Id.Value.Should().Be(Fix);
#pragma warning restore CS0618

            // The legacy name is free among active types again, so a user type can take it.
            var create = await Client.PostAsJsonAsync("/api/v1/operation-types", new { Name = "Перевод", BehaviorKind = "Expense" });
            create.StatusCode.Should().Be(HttpStatusCode.Created);
        }
        finally
        {
            await MigrateAsync();
        }
    }

    [Fact]
    public async Task Up_OnAlreadyMigratedDatabase_IsNoOp_AndDownRestoresOldColumn()
    {
        await using var connection = await Fixture.OpenConnectionAsync();
        try
        {
            await SeedLegacyAsync(connection);
            await MigrateAsync();

            // A type created by the new code has no behavior_kind_id.
            await AuthenticateAsync();
            var created = await Client.CreateOperationTypeAsync("Adjustment", "Новая правка");
            (await ReadRowsAsync(connection))[created.Id].BehaviorKindId.Should().BeNull();

            await MigrateAsync(PreviousMigration);

            var rolledBack = await ReadRowsAsync(connection, withCode: false);
            rolledBack[created.Id].BehaviorKindId.Should().Be(AdjustmentKindId, "Down восстанавливает старый FK из кода");
            rolledBack[Food].BehaviorKindId.Should().Be(ExpenseKindId);
            rolledBack[SystemTransferTypeId].IsActive.Should().BeTrue("старому коду нужен активный системный тип перевода");
            rolledBack[UserTransfer].IsActive.Should().BeFalse();
            (await CountAsync(connection,
                "SELECT count(*) FROM information_schema.columns WHERE table_schema = 'reference_data' " +
                "AND table_name = 'operation_types' AND column_name = 'behavior_kind'")).Should().Be(0);

            // Up again after Down (recovery after a failure) gives the same result.
            await MigrateAsync();
            var again = await ReadRowsAsync(connection);
            again[created.Id].BehaviorKind.Should().Be("DeltaAdjustment");
            again[SystemTransferTypeId].IsActive.Should().BeFalse();
        }
        finally
        {
            await MigrateAsync();
        }
    }
}
