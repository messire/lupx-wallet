using FluentAssertions;
using LupexWallet.IntegrationTests.Infrastructure;
using LupexWallet.IntegrationTests.MultiCurrency;
using LupexWallet.Operations.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace LupexWallet.IntegrationTests.Operations;

/// <summary>
/// Issue #46: migration UnifiedTransactions on data in the pre-#46 format (regular operations, an expense with a spill
/// part, a delta adjustment, a stated-balance correction, a transfer with a conversion, a deleted transfer). The wallets
/// are created through the API, the Operations schema is rolled back to AddAccounts, the old rows are seeded with SQL and
/// the account balances are set to match them; then the migration runs again. Checked: backend/scripts/issue46-verify.sql
/// (no violation; a perturbation is found), the account sums, the kinds, and backend/scripts/issue46-catchup.sql
/// (idempotent, carries over the changes of the old version, refuses to run once the new version has written).
/// </summary>
public sealed class UnifiedTransactionsMigrationTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private const string PreviousMigration = "20261202143337_AddAccounts";
    private static DateOnly Today => RecordLifecycleTestHelpers.Today;

    private async Task MigrateAsync(string? target = null)
    {
        using var scope = Fixture.Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<OperationsDbContext>().Database.GetService<IMigrator>().MigrateAsync(target);
    }

    private static string Script(string name)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "scripts", name);
            if (File.Exists(path))
            {
                return File.ReadAllText(path);
            }
        }

        throw new FileNotFoundException($"backend/scripts/{name} not found above the test output directory.");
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

    private static async Task<object?> ScalarAsync(NpgsqlConnection connection, string sql, params (string Name, object Value)[] parameters)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return await command.ExecuteScalarAsync();
    }

    /// <summary>The first result set of issue46-verify.sql: the violations.</summary>
    private async Task<List<string>> VerifyAsync()
    {
        await using var connection = await Fixture.OpenConnectionAsync();
        await using var command = new NpgsqlCommand(Script("issue46-verify.sql"), connection);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<string>();
        while (await reader.ReadAsync())
        {
            rows.Add($"{reader.GetString(0)} {(reader.IsDBNull(1) ? "" : reader.GetGuid(1).ToString())} {reader.GetString(2)}");
        }

        return rows;
    }

    private async Task CatchUpAsync()
    {
        await using var connection = await Fixture.OpenConnectionAsync();
        await ExecAsync(connection, Script("issue46-catchup.sql"));
    }

    private sealed record Seed(
        Guid IncomeId, Guid ExpenseId, Guid SpillId, Guid AdjustmentId, Guid CorrectionId, Guid DeletedExpenseId,
        Guid TransferId, Guid SourceLegId, Guid TargetLegId, Guid DeletedTransferId, McWallet Bank, McWallet Box,
        MultiCurrencyWorld World);

    private static async Task InsertOperationAsync(
        NpgsqlConnection connection, Guid id, Guid walletId, Guid accountId, Guid currencyId, Guid? typeId, string? mode,
        decimal amount, decimal applied, DateOnly date, bool isCorrection = false, decimal? stated = null,
        Guid? transferId = null, DateTimeOffset? deletedAt = null) =>
        await ExecAsync(
            connection,
            "INSERT INTO operations.operations (id, wallet_id, account_id, operation_type_id, currency_id, operation_date, " +
            "adjustment_mode, transfer_id, created_at, updated_at, amount, applied_delta_amount, deleted_at, is_correction, " +
            "stated_balance_amount) VALUES (@id, @wallet, @account, @type, @currency, @date, @mode, @transfer, now() - interval '1 day', " +
            "now() - interval '1 day', @amount, @applied, @deleted, @correction, @stated)",
            ("id", id), ("wallet", walletId), ("account", accountId), ("type", typeId), ("currency", currencyId), ("date", date),
            ("mode", mode), ("transfer", transferId), ("amount", amount), ("applied", applied), ("deleted", deletedAt),
            ("correction", isCorrection), ("stated", stated));

    private static async Task InsertTransferAsync(
        NpgsqlConnection connection, Guid id, Guid sourceLeg, Guid targetLeg, McWallet from, McAccount source, McWallet to,
        McAccount target, decimal amount, decimal targetAmount, DateOnly date, DateTimeOffset? deletedAt = null)
    {
        // The foreign keys between a transfer and its legs are deferred: all three rows go in one transaction.
        await using var transaction = await connection.BeginTransactionAsync();
        await InsertOperationAsync(connection, sourceLeg, from.Id, source.Id, source.CurrencyId, Guid.NewGuid(), null, amount, -amount, date,
            transferId: id, deletedAt: deletedAt);
        await InsertOperationAsync(connection, targetLeg, to.Id, target.Id, target.CurrencyId, Guid.NewGuid(), null, targetAmount, targetAmount,
            date, transferId: id, deletedAt: deletedAt);
        await ExecAsync(
            connection,
            "INSERT INTO operations.transfers (id, source_wallet_id, target_wallet_id, source_operation_id, target_operation_id, " +
            "currency_id, transfer_date, created_at, amount, deleted_at, source_account_id, target_account_id, target_amount, " +
            "target_currency_id) VALUES (@id, @sw, @tw, @so, @to, @c, @date, now() - interval '1 day', @amount, @deleted, @sa, @ta, " +
            "@tamount, @tc)",
            ("id", id), ("sw", from.Id), ("tw", to.Id), ("so", sourceLeg), ("to", targetLeg), ("c", source.CurrencyId), ("date", date),
            ("amount", amount), ("deleted", deletedAt), ("sa", source.Id), ("ta", target.Id), ("tamount", targetAmount),
            ("tc", target.CurrencyId));
        await transaction.CommitAsync();
    }

    /// <summary>The account balances follow the old journal, as the previous version kept them.</summary>
    private const string AlignBalancesWithOldJournalSql = @"
UPDATE wallets.accounts a
SET current_balance_amount = a.initial_balance_amount
    + COALESCE((SELECT sum(o.applied_delta_amount) FROM operations.operations o
                WHERE o.account_id = a.id AND o.deleted_at IS NULL), 0)
    + COALESCE((SELECT sum(sp.amount) FROM operations.operation_spill_parts sp
                JOIN operations.operations o ON o.id = sp.operation_id
                WHERE sp.account_id = a.id AND o.deleted_at IS NULL), 0);
DELETE FROM balance_history.balance_snapshots;";

    private async Task<Seed> SeedPreviousVersionAsync()
    {
        await AuthenticateAsync();
        var world = await MultiCurrencyWorld.CreateAsync(Client, Fixture);
        var bank = await world.CreateWalletAsync("Банк", (world.Eur, 100m), (world.Usd, 200m));
        var box = await world.CreateWalletAsync("Копилка", (world.Usd, 0m));

        await MigrateAsync(PreviousMigration);

        var seed = new Seed(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), bank, box, world);
        var eur = bank.Account(world.Eur);
        var usd = bank.Account(world.Usd);
        var boxUsd = box.Account(world.Usd);
        await using var connection = await Fixture.OpenConnectionAsync();
        await InsertOperationAsync(connection, seed.IncomeId, bank.Id, eur.Id, world.Eur, Guid.NewGuid(), null, 40m, 40m, Today.AddDays(-9));
        // An expense of 150 EUR: 140 from the EUR account (balance 140), 10 EUR covered by 12 USD.
        await InsertOperationAsync(connection, seed.ExpenseId, bank.Id, eur.Id, world.Eur, Guid.NewGuid(), null, 150m, -140m, Today.AddDays(-8));
        await ExecAsync(
            connection,
            "INSERT INTO operations.operation_spill_parts (id, operation_id, account_id, currency_id, amount, covered_amount, rate, " +
            "is_manual_rate, position) VALUES (@id, @op, @account, @currency, -12, 10, 1.2, true, 0)",
            ("id", seed.SpillId), ("op", seed.ExpenseId), ("account", usd.Id), ("currency", world.Usd));
        await InsertOperationAsync(connection, seed.AdjustmentId, bank.Id, usd.Id, world.Usd, Guid.NewGuid(), "Delta", 5m, 5m, Today.AddDays(-7));
        await InsertOperationAsync(connection, seed.CorrectionId, bank.Id, usd.Id, world.Usd, null, null, 20m, 20m, Today.AddDays(-6),
            isCorrection: true, stated: 213m);
        await InsertOperationAsync(connection, seed.DeletedExpenseId, bank.Id, eur.Id, world.Eur, Guid.NewGuid(), null, 7m, -7m,
            Today.AddDays(-5), deletedAt: DateTimeOffset.UtcNow.AddHours(-20));
        await InsertTransferAsync(connection, seed.TransferId, seed.SourceLegId, seed.TargetLegId, bank, usd, box, boxUsd, 30m, 30m, Today.AddDays(-4));
        await InsertTransferAsync(connection, seed.DeletedTransferId, Guid.NewGuid(), Guid.NewGuid(), bank, eur, box, boxUsd, 10m, 11m,
            Today.AddDays(-3), DateTimeOffset.UtcNow.AddHours(-10));
        await ExecAsync(connection, AlignBalancesWithOldJournalSql);
        return seed;
    }

    [Fact]
    public async Task Migration_OnPreviousVersionData_KeepsIdsKindsAndAccountSums_AndVerifyFindsNoViolation()
    {
        Seed seed;
        try
        {
            seed = await SeedPreviousVersionAsync();
        }
        finally
        {
            await MigrateAsync();
        }

        (await VerifyAsync()).Should().BeEmpty();

        await using var connection = await Fixture.OpenConnectionAsync();
        async Task<string> KindAsync(Guid id) => (string)(await ScalarAsync(connection, "SELECT kind FROM operations.transactions WHERE id = @id", ("id", id)))!;
        (await KindAsync(seed.IncomeId)).Should().Be("Income");
        (await KindAsync(seed.ExpenseId)).Should().Be("Expense");
        (await KindAsync(seed.AdjustmentId)).Should().Be("DeltaAdjustment");
        (await KindAsync(seed.CorrectionId)).Should().Be("StatedBalanceCorrection");
        (await KindAsync(seed.TransferId)).Should().Be("Transfer");
        (await connection.CountAsync("SELECT count(*) FROM operations.transactions WHERE id = @id AND deleted_at IS NOT NULL",
            ("id", seed.DeletedTransferId))).Should().Be(1);
        (await connection.CountAsync(
            "SELECT count(*) FROM operations.postings WHERE id = @id AND transaction_id = @op AND role = 'Spill' AND amount = -12 " +
            "AND covered_amount = 10 AND rate = 1.2 AND is_manual_rate", ("id", seed.SpillId), ("op", seed.ExpenseId))).Should().Be(1);
        (await connection.CountAsync(
            "SELECT count(*) FROM operations.postings WHERE transaction_id = @t AND ((id = @s AND role = 'TransferSource' AND amount = -30) " +
            "OR (id = @g AND role = 'TransferTarget' AND amount = 30))",
            ("t", seed.TransferId), ("s", seed.SourceLegId), ("g", seed.TargetLegId))).Should().Be(2);

        // The account sums through the API — the readers see the postings.
        var bank = await seed.World.GetWalletAsync(seed.Bank.Id);
        bank.Balance(seed.World.Eur).Should().Be(100m + 40m - 140m);
        bank.Balance(seed.World.Usd).Should().Be(200m - 12m + 5m + 20m - 30m);
        (await seed.World.GetWalletAsync(seed.Box.Id)).Balance(seed.World.Usd).Should().Be(30m);
        var operation = await (await Client.GetAsync($"/api/v1/operations/{seed.SourceLegId}")).Content.ReadAsStringAsync();
        operation.Should().Contain(seed.TransferId.ToString(), "a former leg id resolves to its transfer");

        // A perturbation is found.
        await ExecAsync(connection, "UPDATE operations.postings SET amount = amount - 1 WHERE id = @id", ("id", seed.IncomeId));
        (await VerifyAsync()).Should().Contain(x => x.StartsWith("V3 "));
    }

    [Fact]
    public async Task CatchUp_IsIdempotent_CarriesOverTheChangesOfTheOldVersion_AndRefusesAfterTheNewVersionWrote()
    {
        Seed seed;
        try
        {
            seed = await SeedPreviousVersionAsync();
        }
        finally
        {
            await MigrateAsync();
        }

        await CatchUpAsync();
        await CatchUpAsync();
        (await VerifyAsync()).Should().BeEmpty("a repeated run changes nothing");

        // The old container keeps writing during the deploy window.
        await using var connection = await Fixture.OpenConnectionAsync();
        var lateIncome = Guid.NewGuid();
        await InsertOperationAsync(connection, lateIncome, seed.Bank.Id, seed.Bank.Account(seed.World.Eur).Id, seed.World.Eur,
            Guid.NewGuid(), null, 3m, 3m, Today.AddDays(-1));
        await ExecAsync(connection,
            "UPDATE operations.operations SET amount = 70, applied_delta_amount = 70, updated_at = now() WHERE id = @id", ("id", seed.IncomeId));
        await ExecAsync(connection,
            "UPDATE operations.operations SET deleted_at = now(), updated_at = now() WHERE id = @id", ("id", seed.ExpenseId));
        var deletedAt = DateTimeOffset.UtcNow; // the old version stamps the transfer and its legs with one moment
        await ExecAsync(connection, "UPDATE operations.transfers SET deleted_at = @at WHERE id = @id", ("at", deletedAt), ("id", seed.TransferId));
        await ExecAsync(connection,
            "UPDATE operations.operations SET deleted_at = @at, updated_at = @at WHERE transfer_id = @id", ("at", deletedAt), ("id", seed.TransferId));
        await ExecAsync(connection, "DELETE FROM operations.operations WHERE id = @id", ("id", seed.CorrectionId));
        await ExecAsync(connection, AlignBalancesWithOldJournalSql);
        (await VerifyAsync()).Should().NotBeEmpty("the changes of the old version are not carried over yet");

        await CatchUpAsync();

        (await VerifyAsync()).Should().BeEmpty();
        (await connection.CountAsync("SELECT count(*) FROM operations.transactions WHERE id = @id", ("id", lateIncome))).Should().Be(1);
        (await connection.CountAsync(
            "SELECT count(*) FROM operations.postings WHERE id = @id AND amount = 70", ("id", seed.IncomeId))).Should().Be(1);
        (await connection.CountAsync(
            "SELECT count(*) FROM operations.transactions WHERE id IN (@e, @t) AND deleted_at IS NOT NULL",
            ("e", seed.ExpenseId), ("t", seed.TransferId))).Should().Be(2);
        (await connection.CountAsync("SELECT count(*) FROM operations.transactions WHERE id = @id", ("id", seed.CorrectionId))).Should().Be(0);
        (await connection.CountAsync("SELECT count(*) FROM operations.postings WHERE transaction_id = @id", ("id", seed.CorrectionId))).Should().Be(0);

        // The new version writes: the catch-up no longer applies.
        var income = await seed.World.IncomeAsync(seed.Bank.Id, seed.World.Eur, 1m);
        income.Id.Should().NotBeEmpty();
        var act = CatchUpAsync;
        (await act.Should().ThrowAsync<PostgresException>()).Which.MessageText.Should().Contain("new version has already written");
    }

    [Fact]
    public async Task CatchUp_CarriesTheSameBackfillAsTheMigration()
    {
        Normalize(Script("issue46-catchup.sql")).Should().Contain(Normalize(OperationsUnifiedTransactionsBackfill.Sql.Trim()));

        static string Normalize(string sql) => sql.Replace("\r\n", "\n");
    }
}
