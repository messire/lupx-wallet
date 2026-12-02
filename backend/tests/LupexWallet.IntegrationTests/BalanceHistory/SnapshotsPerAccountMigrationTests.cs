using FluentAssertions;
using LupexWallet.BalanceHistory.Infrastructure;
using LupexWallet.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace LupexWallet.IntegrationTests.BalanceHistory;

/// <summary>
/// Migration SnapshotsPerAccount (ADR-0013 §2, §8; docs/PROGRESS.md, stage 2, section 3) on rows in the
/// pre-stage-2 shape. The shared test database is rolled back to the previous BalanceHistory migration, snapshots
/// of two wallets on the same dates are seeded with SQL, and the migration is applied again — exactly what happens
/// on production. A test always leaves the database migrated to the latest version.
/// </summary>
public sealed class SnapshotsPerAccountMigrationTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private const string PreviousMigration = "20260903202834_InitialCreate";
    private static readonly DateOnly Day1 = new(2026, 11, 1);
    private static readonly DateOnly Day2 = new(2026, 11, 2);

    private async Task MigrateAsync(string? target = null)
    {
        using var scope = Fixture.Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<BalanceHistoryDbContext>().Database.GetService<IMigrator>().MigrateAsync(target);
    }

    private static async Task<int> ExecAsync(NpgsqlConnection connection, string sql, params (string Name, object Value)[] parameters)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return await command.ExecuteNonQueryAsync();
    }

    private static Task InsertLegacyAsync(NpgsqlConnection connection, Guid walletId, DateOnly date, decimal balance, Guid currencyId) =>
        ExecAsync(
            connection,
            "INSERT INTO balance_history.balance_snapshots (wallet_id, snapshot_date, balance_amount, currency_id, created_at, updated_at) " +
            "VALUES (@wallet, @date, @balance, @currency, now(), now())",
            ("wallet", walletId), ("date", date), ("balance", balance), ("currency", currencyId));

    private sealed record Row(Guid AccountId, Guid WalletId, DateOnly Date, decimal Balance, Guid CurrencyId);

    private static async Task<List<Row>> ReadRowsAsync(NpgsqlConnection connection)
    {
        await using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT account_id, wallet_id, snapshot_date, balance_amount, currency_id FROM balance_history.balance_snapshots";
        var rows = new List<Row>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            rows.Add(new Row(
                reader.GetGuid(0), reader.GetGuid(1), DateOnly.FromDateTime(reader.GetDateTime(2)), reader.GetDecimal(3), reader.GetGuid(4)));
        }

        return rows;
    }

    [Fact]
    public async Task Up_EverySnapshotGoesToTheAccountWithTheWalletsId_NothingIsLost_KeyIsAccountAndDate()
    {
        var (walletA, walletB, currencyA, currencyB) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await using var connection = await Fixture.OpenConnectionAsync();

        await MigrateAsync(PreviousMigration);
        try
        {
            // Two wallets with snapshots on the same dates: the old key (wallet_id, date) allowed it, the new
            // (account_id, date) must too — which is why account_id is filled before the key moves.
            await InsertLegacyAsync(connection, walletA, Day1, 100m, currencyA);
            await InsertLegacyAsync(connection, walletA, Day2, 150.5m, currencyA);
            await InsertLegacyAsync(connection, walletB, Day1, -20m, currencyB);
            await InsertLegacyAsync(connection, walletB, Day2, 0m, currencyB);
        }
        finally
        {
            await MigrateAsync();
        }

        var rows = await ReadRowsAsync(connection);
        rows.Should().BeEquivalentTo(new[]
        {
            new Row(walletA, walletA, Day1, 100m, currencyA),
            new Row(walletA, walletA, Day2, 150.5m, currencyA),
            new Row(walletB, walletB, Day1, -20m, currencyB),
            new Row(walletB, walletB, Day2, 0m, currencyB),
        });

        (await connection.CountAsync(
            "SELECT count(*) FROM information_schema.columns WHERE table_schema = 'balance_history' " +
            "AND table_name = 'balance_snapshots' AND column_name = 'account_id' AND is_nullable = 'NO'"))
            .Should().Be(1, "account_id is NOT NULL after the transfer");

        await using var keyCommand = connection.CreateCommand();
        keyCommand.CommandText =
            "SELECT string_agg(a.attname, ',' ORDER BY array_position(i.indkey, a.attnum)) " +
            "FROM pg_index i JOIN pg_attribute a ON a.attrelid = i.indrelid AND a.attnum = ANY(i.indkey) " +
            "WHERE i.indrelid = 'balance_history.balance_snapshots'::regclass AND i.indisprimary";
        (await keyCommand.ExecuteScalarAsync()).Should().Be("account_id,snapshot_date");
    }

    [Fact]
    public async Task TransferSql_IsIdempotent_ARepeatedRunChangesNothing()
    {
        var wallet = Guid.NewGuid();
        await using var connection = await Fixture.OpenConnectionAsync();

        await MigrateAsync(PreviousMigration);
        try
        {
            await InsertLegacyAsync(connection, wallet, Day1, 10m, Guid.NewGuid());
        }
        finally
        {
            await MigrateAsync();
        }

        var before = await ReadRowsAsync(connection);

        (await ExecAsync(connection, SnapshotsPerAccountTransfer.Sql)).Should().Be(0, "every row already has its account");
        (await ReadRowsAsync(connection)).Should().BeEquivalentTo(before);
    }

    [Fact]
    public async Task UpOnAnEmptyTable_Succeeds()
    {
        await MigrateAsync(PreviousMigration);
        await MigrateAsync();

        await using var connection = await Fixture.OpenConnectionAsync();
        (await connection.CountAsync("SELECT count(*) FROM balance_history.balance_snapshots")).Should().Be(0);
    }
}
