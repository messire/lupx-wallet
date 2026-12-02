using FluentAssertions;
using LupexWallet.IntegrationTests.Infrastructure;
using LupexWallet.Operations.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace LupexWallet.IntegrationTests.Operations;

/// <summary>
/// Migration AddAccounts (stage 2; ADR-0012, ADR-0013 §2, §5, §7) on rows of the previous format: the account of a
/// migrated wallet has the wallet's id, so operations get account_id = wallet_id and transfers get
/// source/target_account_id = source/target_wallet_id, target_amount = amount, target_currency_id = currency_id. The
/// shared test database is rolled back to the previous migration, rows are seeded with SQL and the migration is applied
/// again; a test always leaves the database migrated to the latest version (one collection, run sequentially).
/// </summary>
public sealed class AccountsMigrationTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private const string PreviousMigration = "20261001021231_AddStatedBalanceCorrections";
    private static DateOnly Today => RecordLifecycleTestHelpers.Today;

    private async Task MigrateAsync(string? target = null)
    {
        using var scope = Fixture.Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<OperationsDbContext>().Database.GetService<IMigrator>().MigrateAsync(target);
    }

    private static async Task ExecAsync(NpgsqlConnection connection, string sql, params (string Name, object? Value)[] parameters)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        await command.ExecuteNonQueryAsync();
    }

    private sealed record Seed(Guid Wallet, Guid OtherWallet, Guid Currency, Guid Income, Guid Correction, Guid Transfer, Guid SourceLeg, Guid TargetLeg);

    /// <summary>At the previous schema: an income, a correction and a transfer (two legs) between two wallets.</summary>
    private static async Task<Seed> SeedPreviousFormatAsync(NpgsqlConnection connection)
    {
        var seed = new Seed(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var type = Guid.NewGuid();
        var date = Today.AddDays(-5);

        await using var transaction = await connection.BeginTransactionAsync();
        const string insertOperation =
            "INSERT INTO operations.operations (id, wallet_id, operation_type_id, currency_id, operation_date, created_at, updated_at, " +
            "amount, applied_delta_amount, is_correction, stated_balance_amount, transfer_id) " +
            "VALUES (@id, @wallet, @type, @currency, @date, now(), now(), @amount, @delta, @isCorrection, @stated, @transfer)";
        async Task Operation(Guid id, Guid wallet, Guid? typeId, decimal amount, decimal delta, bool isCorrection, decimal? stated, Guid? transfer)
        {
            await using var command = new NpgsqlCommand(insertOperation, connection, transaction);
            command.Parameters.AddWithValue("id", id);
            command.Parameters.AddWithValue("wallet", wallet);
            command.Parameters.AddWithValue("type", (object?)typeId ?? DBNull.Value);
            command.Parameters.AddWithValue("currency", seed.Currency);
            command.Parameters.AddWithValue("date", date);
            command.Parameters.AddWithValue("amount", amount);
            command.Parameters.AddWithValue("delta", delta);
            command.Parameters.AddWithValue("isCorrection", isCorrection);
            command.Parameters.AddWithValue("stated", (object?)stated ?? DBNull.Value);
            command.Parameters.AddWithValue("transfer", (object?)transfer ?? DBNull.Value);
            await command.ExecuteNonQueryAsync();
        }

        await Operation(seed.Income, seed.Wallet, type, 500m, 500m, false, null, null);
        await Operation(seed.Correction, seed.Wallet, null, -20m, -20m, true, 300m, null);
        await Operation(seed.SourceLeg, seed.Wallet, type, 70m, -70m, false, null, seed.Transfer);
        await Operation(seed.TargetLeg, seed.OtherWallet, type, 70m, 70m, false, null, seed.Transfer);
        await using (var command = new NpgsqlCommand(
            "INSERT INTO operations.transfers (id, source_wallet_id, target_wallet_id, source_operation_id, target_operation_id, " +
            "currency_id, transfer_date, created_at, amount) VALUES (@id, @source, @target, @sourceLeg, @targetLeg, @currency, @date, now(), 70)",
            connection, transaction))
        {
            command.Parameters.AddWithValue("id", seed.Transfer);
            command.Parameters.AddWithValue("source", seed.Wallet);
            command.Parameters.AddWithValue("target", seed.OtherWallet);
            command.Parameters.AddWithValue("sourceLeg", seed.SourceLeg);
            command.Parameters.AddWithValue("targetLeg", seed.TargetLeg);
            command.Parameters.AddWithValue("currency", seed.Currency);
            command.Parameters.AddWithValue("date", date);
            await command.ExecuteNonQueryAsync();
        }

        await transaction.CommitAsync();
        return seed;
    }

    private static async Task<Dictionary<Guid, Guid>> OperationAccountsAsync(NpgsqlConnection connection)
    {
        await using var command = new NpgsqlCommand("SELECT id, account_id FROM operations.operations", connection);
        var rows = new Dictionary<Guid, Guid>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            rows[reader.GetGuid(0)] = reader.GetGuid(1);
        }

        return rows;
    }

    private sealed record TransferRow(Guid SourceAccount, Guid TargetAccount, decimal TargetAmount, Guid TargetCurrency);

    private static async Task<TransferRow> TransferAsync(NpgsqlConnection connection, Guid id)
    {
        await using var command = new NpgsqlCommand(
            "SELECT source_account_id, target_account_id, target_amount, target_currency_id FROM operations.transfers WHERE id = @id", connection);
        command.Parameters.AddWithValue("id", id);
        await using var reader = await command.ExecuteReaderAsync();
        (await reader.ReadAsync()).Should().BeTrue();
        return new TransferRow(reader.GetGuid(0), reader.GetGuid(1), reader.GetDecimal(2), reader.GetGuid(3));
    }

    private async Task<Seed> SeedAndMigrateAsync(NpgsqlConnection connection)
    {
        await MigrateAsync(PreviousMigration);
        try
        {
            return await SeedPreviousFormatAsync(connection);
        }
        finally
        {
            await MigrateAsync();
        }
    }

    // ---- Up ----

    [Fact]
    public async Task Up_EveryReferenceGetsTheAccountOfItsWallet_AndTransfersGetTheirTargetAmountAndCurrency()
    {
        await using var connection = await Fixture.OpenConnectionAsync();

        var seed = await SeedAndMigrateAsync(connection);

        var accounts = await OperationAccountsAsync(connection);
        accounts[seed.Income].Should().Be(seed.Wallet);
        accounts[seed.Correction].Should().Be(seed.Wallet, "a balance correction moves to the account of its wallet");
        accounts[seed.SourceLeg].Should().Be(seed.Wallet);
        accounts[seed.TargetLeg].Should().Be(seed.OtherWallet);
        (await TransferAsync(connection, seed.Transfer)).Should().Be(new TransferRow(seed.Wallet, seed.OtherWallet, 70m, seed.Currency));
        (await connection.CountAsync("SELECT count(*) FROM operations.operation_spill_parts")).Should().Be(0);
        (await connection.CountAsync(
            "SELECT count(*) FROM information_schema.columns WHERE table_schema = 'operations' " +
            "AND ((table_name = 'operations' AND column_name = 'account_id') OR (table_name = 'transfers' AND column_name IN " +
            "('source_account_id', 'target_account_id', 'target_amount', 'target_currency_id'))) AND is_nullable = 'NO'"))
            .Should().Be(5, "the columns are NOT NULL once filled");
    }

    [Fact]
    public async Task Up_DataTransferStatements_AreIdempotentAndTouchOnlyEmptyColumns()
    {
        await using var connection = await Fixture.OpenConnectionAsync();
        var seed = await SeedAndMigrateAsync(connection);
        var before = await OperationAccountsAsync(connection);

        // The very statements the migration runs, once more: nothing is NULL any longer, nothing changes.
        await ExecAsync(connection, OperationsAccountsTransfer.Sql);

        (await OperationAccountsAsync(connection)).Should().BeEquivalentTo(before);
        (await TransferAsync(connection, seed.Transfer)).Should().Be(new TransferRow(seed.Wallet, seed.OtherWallet, 70m, seed.Currency));
    }

    [Fact]
    public async Task Up_OnEmptyTables_Succeeds()
    {
        await MigrateAsync(PreviousMigration);
        await MigrateAsync();

        await using var connection = await Fixture.OpenConnectionAsync();
        (await connection.CountAsync("SELECT count(*) FROM operations.operations")).Should().Be(0);
    }

    // ---- Constraints ----

    [Fact]
    public async Task StatedBalanceDate_IsUniquePerAccount_NotPerWallet()
    {
        await using var connection = await Fixture.OpenConnectionAsync();
        var wallet = Guid.NewGuid();
        var date = Today.AddDays(-3);
        const string insert =
            "INSERT INTO operations.operations (id, wallet_id, account_id, currency_id, operation_date, created_at, updated_at, " +
            "amount, applied_delta_amount, is_correction, stated_balance_amount) " +
            "VALUES (gen_random_uuid(), @wallet, @account, gen_random_uuid(), @date, now(), now(), 0, 0, true, 1)";

        await ExecAsync(connection, insert, ("wallet", wallet), ("account", wallet), ("date", date));
        await ExecAsync(connection, insert, ("wallet", wallet), ("account", Guid.NewGuid()), ("date", date));
        var act = () => ExecAsync(connection, insert, ("wallet", wallet), ("account", wallet), ("date", date));

        (await act.Should().ThrowAsync<PostgresException>()).Which.ConstraintName.Should().Be("ux_operations_account_correction_date");
        (await connection.CountAsync("SELECT count(*) FROM operations.operations WHERE is_correction")).Should().Be(2);
    }

    // ---- Down ----

    [Fact]
    public async Task Down_WithoutAccountsData_RestoresTheFormerSchemaAndKeepsTheRows()
    {
        await using var connection = await Fixture.OpenConnectionAsync();
        var seed = await SeedAndMigrateAsync(connection);

        await MigrateAsync(PreviousMigration);
        try
        {
            (await connection.CountAsync(
                "SELECT count(*) FROM information_schema.columns WHERE table_schema = 'operations' AND column_name LIKE '%account_id'"))
                .Should().Be(0);
            (await connection.CountAsync("SELECT count(*) FROM operations.operations")).Should().Be(4);
            (await connection.CountAsync("SELECT count(*) FROM operations.transfers WHERE id = @id", ("id", seed.Transfer))).Should().Be(1);
        }
        finally
        {
            await MigrateAsync();
        }

        (await OperationAccountsAsync(connection))[seed.TargetLeg].Should().Be(seed.OtherWallet, "the migration applies again");
    }

    [Fact]
    public async Task Down_WithASpillPart_FailsAndLosesNothing()
    {
        await using var connection = await Fixture.OpenConnectionAsync();
        var seed = await SeedAndMigrateAsync(connection);
        await ExecAsync(
            connection,
            "INSERT INTO operations.operation_spill_parts (id, operation_id, account_id, currency_id, amount, covered_amount, rate, is_manual_rate, position) " +
            "VALUES (gen_random_uuid(), @operation, gen_random_uuid(), gen_random_uuid(), -5, 5, 1, false, 0)",
            ("operation", seed.Income));

        var act = () => MigrateAsync(PreviousMigration);

        Exception thrown;
        try
        {
            thrown = (await act.Should().ThrowAsync<Exception>()).Which;
        }
        finally
        {
            await MigrateAsync();
        }

        thrown.ToString().Should().Contain("AddAccounts cannot be reverted");
        (await connection.CountAsync("SELECT count(*) FROM operations.operation_spill_parts")).Should().Be(1);
        (await connection.CountAsync(
            "SELECT count(*) FROM operations.__ef_migrations_history WHERE migration_id LIKE '%AddAccounts'")).Should().Be(1);
    }

    [Fact]
    public async Task Down_WithATransferBetweenAccountsOfOneWallet_Fails()
    {
        await using var connection = await Fixture.OpenConnectionAsync();
        var seed = await SeedAndMigrateAsync(connection);
        await ExecAsync(
            connection,
            "UPDATE operations.transfers SET target_wallet_id = source_wallet_id, target_account_id = gen_random_uuid() WHERE id = @id",
            ("id", seed.Transfer));

        var act = () => MigrateAsync(PreviousMigration);

        try
        {
            await act.Should().ThrowAsync<Exception>();
        }
        finally
        {
            await MigrateAsync();
        }

        (await connection.CountAsync("SELECT count(*) FROM operations.transfers WHERE source_wallet_id = target_wallet_id")).Should().Be(1);
    }
}
