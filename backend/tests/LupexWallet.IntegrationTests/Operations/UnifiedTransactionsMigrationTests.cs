using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using LupexWallet.IntegrationTests.BalanceHistory;
using LupexWallet.IntegrationTests.Debts;
using LupexWallet.IntegrationTests.Funds;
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
        MultiCurrencyWorld World, Guid AdjustmentTypeId);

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

    /// <param name="extra">More rows of the previous format, inserted before the balances are aligned with the old journal.</param>
    private async Task<Seed> SeedPreviousVersionAsync(Func<NpgsqlConnection, Seed, Task>? extra = null)
    {
        await AuthenticateAsync();
        var world = await MultiCurrencyWorld.CreateAsync(Client, Fixture);
        var adjustmentTypeId = await Client.CreateOperationTypeIdAsync("DeltaAdjustment", "Корректировка");
        var bank = await world.CreateWalletAsync("Банк", (world.Eur, 100m), (world.Usd, 200m));
        var box = await world.CreateWalletAsync("Копилка", (world.Usd, 0m));

        await MigrateAsync(PreviousMigration);

        var seed = new Seed(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), bank, box, world, adjustmentTypeId);
        var eur = bank.Account(world.Eur);
        var usd = bank.Account(world.Usd);
        var boxUsd = box.Account(world.Usd);
        await using var connection = await Fixture.OpenConnectionAsync();
        await InsertOperationAsync(connection, seed.IncomeId, bank.Id, eur.Id, world.Eur, world.IncomeTypeId, null, 40m, 40m, Today.AddDays(-9));
        // An expense of 150 EUR: 140 from the EUR account (balance 140), 10 EUR covered by 12 USD.
        await InsertOperationAsync(connection, seed.ExpenseId, bank.Id, eur.Id, world.Eur, world.ExpenseTypeId, null, 150m, -140m, Today.AddDays(-8));
        await ExecAsync(
            connection,
            "INSERT INTO operations.operation_spill_parts (id, operation_id, account_id, currency_id, amount, covered_amount, rate, " +
            "is_manual_rate, position) VALUES (@id, @op, @account, @currency, -12, 10, 1.2, true, 0)",
            ("id", seed.SpillId), ("op", seed.ExpenseId), ("account", usd.Id), ("currency", world.Usd));
        await InsertOperationAsync(connection, seed.AdjustmentId, bank.Id, usd.Id, world.Usd, adjustmentTypeId, "Delta", 5m, 5m, Today.AddDays(-7));
        await InsertOperationAsync(connection, seed.CorrectionId, bank.Id, usd.Id, world.Usd, null, null, 20m, 20m, Today.AddDays(-6),
            isCorrection: true, stated: 213m);
        await InsertOperationAsync(connection, seed.DeletedExpenseId, bank.Id, eur.Id, world.Eur, world.ExpenseTypeId, null, 7m, -7m,
            Today.AddDays(-5), deletedAt: DateTimeOffset.UtcNow.AddHours(-20));
        await InsertTransferAsync(connection, seed.TransferId, seed.SourceLegId, seed.TargetLegId, bank, usd, box, boxUsd, 30m, 30m, Today.AddDays(-4));
        await InsertTransferAsync(connection, seed.DeletedTransferId, Guid.NewGuid(), Guid.NewGuid(), bank, eur, box, boxUsd, 10m, 11m,
            Today.AddDays(-3), DateTimeOffset.UtcNow.AddHours(-10));
        if (extra is not null)
        {
            await extra(connection, seed);
        }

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

        // Review S7, UX R6: a type the legs of the old transfers refer to (in the kept pre-#46 table only — migrated
        // transfers have no type) is still used: it cannot be deleted while operations.operations is kept.
        var legTypeId = await Client.CreateOperationTypeIdAsync("Expense", "Тип ноги перевода");
        await ExecAsync(connection, "UPDATE operations.operations SET operation_type_id = @t WHERE id = @id", ("t", legTypeId), ("id", seed.SourceLegId));
        (await Client.DeleteAsync($"/api/v1/operation-types/{legTypeId}")).StatusCode.Should().Be(HttpStatusCode.Conflict);
        var unusedTypeId = await Client.CreateOperationTypeIdAsync("Expense", "Неиспользуемый тип");
        (await Client.DeleteAsync($"/api/v1/operation-types/{unusedTypeId}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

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
    public async Task CatchUp_OldVersionRecreatedASpillPartOnTheSameAccount_RebuildsThePostingsWithoutAConflict()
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

        // The old version edits the migrated expense: ReplaceSpillParts recreates the part on the same account with a new id.
        await using var connection = await Fixture.OpenConnectionAsync();
        var usd = seed.Bank.Account(seed.World.Usd);
        var newSpillId = Guid.NewGuid();
        await ExecAsync(connection, "DELETE FROM operations.operation_spill_parts WHERE id = @id", ("id", seed.SpillId));
        await ExecAsync(
            connection,
            "INSERT INTO operations.operation_spill_parts (id, operation_id, account_id, currency_id, amount, covered_amount, rate, " +
            "is_manual_rate, position) VALUES (@id, @op, @account, @currency, -24, 20, 1.2, true, 0)",
            ("id", newSpillId), ("op", seed.ExpenseId), ("account", usd.Id), ("currency", seed.World.Usd));
        await ExecAsync(connection,
            "UPDATE operations.operations SET amount = 160, updated_at = now() WHERE id = @id", ("id", seed.ExpenseId));
        await ExecAsync(connection, AlignBalancesWithOldJournalSql);

        await CatchUpAsync();

        (await VerifyAsync()).Should().BeEmpty();
        (await connection.CountAsync(
            "SELECT count(*) FROM operations.postings WHERE id = @id AND transaction_id = @op AND amount = -24 AND covered_amount = 20",
            ("id", newSpillId), ("op", seed.ExpenseId))).Should().Be(1);
        (await connection.CountAsync("SELECT count(*) FROM operations.postings WHERE id = @id", ("id", seed.SpillId))).Should().Be(0);
        (await connection.CountAsync(
            "SELECT count(*) FROM operations.transactions WHERE id = @id AND amount = 160", ("id", seed.ExpenseId))).Should().Be(1);
    }

    [Fact]
    public async Task Down_RefusesWhenTheNewVersionRemovedACorrectionPhysically()
    {
        // Review S7, NOTE 2: a correction removed by the new version with its account or wallet is not in
        // operations.transactions any more; going back would revive it from operations.operations — the guard refuses.
        Seed seed;
        try
        {
            seed = await SeedPreviousVersionAsync();
        }
        finally
        {
            await MigrateAsync();
        }

        await using var connection = await Fixture.OpenConnectionAsync();
        await ExecAsync(connection, "DELETE FROM operations.postings WHERE transaction_id = @id", ("id", seed.CorrectionId));
        await ExecAsync(connection, "DELETE FROM operations.transactions WHERE id = @id", ("id", seed.CorrectionId));

        try
        {
            var act = () => MigrateAsync(PreviousMigration);
            (await act.Should().ThrowAsync<PostgresException>()).Which.MessageText.Should().Contain("stated-balance correction");
        }
        finally
        {
            await MigrateAsync();
        }
    }

    [Fact]
    public void CatchUp_CarriesTheSameBackfillAsTheMigration()
    {
        Normalize(Script("issue46-catchup.sql")).Should().Contain(Normalize(OperationsUnifiedTransactionsBackfill.Sql.Trim()));

        static string Normalize(string sql) => sql.Replace("\r\n", "\n");
    }

    // ---- S6: equivalence of balances and history before and after the migration (issue #46 acceptance criteria) ----

    /// <summary>
    /// The daily balance of every account by the previous version's journal (operations.operations with the applied
    /// delta and operation_spill_parts; transfer legs are ordinary rows there), for the days [from..to]. The old tables
    /// are kept by the migration, so it can be read after it.
    /// </summary>
    private const string OldDailyBalancesSql = @"
SELECT a.id, d::date,
       a.initial_balance_amount
       + COALESCE((SELECT sum(o.applied_delta_amount) FROM operations.operations o
                   WHERE o.account_id = a.id AND o.deleted_at IS NULL AND o.operation_date <= d::date), 0)
       + COALESCE((SELECT sum(sp.amount) FROM operations.operation_spill_parts sp
                   JOIN operations.operations o ON o.id = sp.operation_id
                   WHERE sp.account_id = a.id AND o.deleted_at IS NULL AND o.operation_date <= d::date), 0)
FROM wallets.accounts a
CROSS JOIN generate_series(@from::date, @to::date, interval '1 day') AS d
WHERE a.wallet_id = ANY(@wallets)";

    private async Task<Dictionary<(Guid AccountId, DateOnly Date), decimal>> OldDailyBalancesAsync(Seed seed, DateOnly from, DateOnly to)
    {
        await using var connection = await Fixture.OpenConnectionAsync();
        await using var command = new NpgsqlCommand(OldDailyBalancesSql, connection);
        command.Parameters.AddWithValue("from", from.ToDateTime(TimeOnly.MinValue));
        command.Parameters.AddWithValue("to", to.ToDateTime(TimeOnly.MinValue));
        command.Parameters.AddWithValue("wallets", new[] { seed.Bank.Id, seed.Box.Id });
        await using var reader = await command.ExecuteReaderAsync();
        var result = new Dictionary<(Guid, DateOnly), decimal>();
        while (await reader.ReadAsync())
        {
            result[(reader.GetGuid(0), DateOnly.FromDateTime(reader.GetDateTime(1)))] = reader.GetDecimal(2);
        }

        return result;
    }

    private async Task<decimal> AccountBalanceOnDateAsync(Guid walletId, Guid accountId, DateOnly date)
    {
        var response = await Client.GetAsync($"/api/v1/wallets/{walletId}/balance?date={date:yyyy-MM-dd}&accountId={accountId}");
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<BalanceSnapshotResponse>();
        return decimal.Parse(body!.Balance.Amount, System.Globalization.CultureInfo.InvariantCulture);
    }

    private async Task<List<string>> ReconcileAccountBalancesAsync()
    {
        await using var connection = await Fixture.OpenConnectionAsync();
        await using var command = new NpgsqlCommand(Script("issue46-reconcile-account-balances.sql"), connection);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<string>();
        while (await reader.ReadAsync())
        {
            rows.Add(reader.GetValue(0).ToString()!);
        }

        return rows;
    }

    private async Task<Seed> MigratedSeedAsync(Func<NpgsqlConnection, Seed, Task>? extra = null)
    {
        try
        {
            return await SeedPreviousVersionAsync(extra);
        }
        finally
        {
            await MigrateAsync();
        }
    }

    [Fact]
    public async Task Migration_KeepsTheDailyBalanceOfEveryAccount_AndTheOperationHistory()
    {
        var seed = await MigratedSeedAsync();
        var from = Today.AddDays(-10);
        var old = await OldDailyBalancesAsync(seed, from, Today);
        old.Should().HaveCount(3 * 11, "three accounts, eleven days");

        // The same history through the API (BalanceHistory reads the postings; no snapshot survived the seed).
        foreach (var ((accountId, date), expected) in old)
        {
            var walletId = accountId == seed.Box.Account(seed.World.Usd).Id ? seed.Box.Id : seed.Bank.Id;
            (await AccountBalanceOnDateAsync(walletId, accountId, date))
                .Should().Be(expected, $"the balance of account {accountId} on {date} is the one of the previous version");
        }

        // And straight from the postings.
        await using var connection = await Fixture.OpenConnectionAsync();
        (await connection.CountAsync(
            "SELECT count(*) FROM (" + OldDailyBalancesSql + @") old(account_id, day, balance)
             WHERE old.balance <> (SELECT a.initial_balance_amount + COALESCE(sum(p.amount), 0)
                                   FROM wallets.accounts a
                                   LEFT JOIN operations.postings p ON p.account_id = a.id AND p.operation_date <= old.day::date
                                       AND EXISTS (SELECT 1 FROM operations.transactions t WHERE t.id = p.transaction_id AND t.deleted_at IS NULL)
                                   WHERE a.id = old.account_id GROUP BY a.initial_balance_amount)",
            ("from", from.ToDateTime(TimeOnly.MinValue)), ("to", Today.ToDateTime(TimeOnly.MinValue)),
            ("wallets", new[] { seed.Bank.Id, seed.Box.Id }))).Should().Be(0);

        // The operation history: every record of the previous version is one row; a transfer — one row instead of two legs.
        var bankRows = await Client.ListOperationsAsync(seed.Bank.Id);
        bankRows.Select(o => o.Id).Should().Contain([seed.IncomeId, seed.ExpenseId, seed.AdjustmentId, seed.CorrectionId, seed.TransferId])
            .And.NotContain([seed.SourceLegId, seed.TargetLegId]);
        bankRows.Should().ContainSingle(o => o.Id == seed.TransferId).Which.Kind.Should().Be("Transfer");
        bankRows.Single(o => o.Id == seed.ExpenseId).Amount.Amount.Should().Be("150");
        bankRows.Single(o => o.Id == seed.ExpenseId).Postings.Should().HaveCount(2, "the Main posting and the spill part");
        bankRows.Single(o => o.Id == seed.CorrectionId).StatedBalance!.Amount.Should().Be("213");
        (await Client.ListOperationsAsync(seed.Box.Id)).Select(o => o.Id).Should().Contain(seed.TransferId)
            .And.NotContain([seed.SourceLegId, seed.TargetLegId]);
    }

    [Fact]
    public async Task MigratedRecords_RetroactiveEdit_DeleteAndRestore_KeepBalancesCorrectionsAndHistoryConsistent()
    {
        var seed = await MigratedSeedAsync();
        var world = seed.World;
        var eur = seed.Bank.Account(world.Eur).Id;
        var usd = seed.Bank.Account(world.Usd).Id;
        var boxUsd = seed.Box.Account(world.Usd).Id;
        async Task<(decimal Eur, decimal Usd, decimal Box)> BalancesAsync()
        {
            var bank = await world.GetWalletAsync(seed.Bank.Id);
            return (bank.Balance(world.Eur), bank.Balance(world.Usd), (await world.GetWalletAsync(seed.Box.Id)).Balance(world.Usd));
        }

        async Task<decimal> CorrectionAmountAsync() => decimal.Parse(
            (await Client.ListOperationsAsync(seed.Bank.Id)).Single(o => o.Id == seed.CorrectionId).Amount.Amount,
            System.Globalization.CultureInfo.InvariantCulture);

        (await BalancesAsync()).Should().Be((0m, 183m, 30m));
        (await CorrectionAmountAsync()).Should().Be(20m);

        // Retroactive edit before the stated balance (USD, day -6 = 213): the correction absorbs it, the balance stays.
        (await Client.PatchAsJsonAsync($"/api/v1/operations/{seed.AdjustmentId}", new
        {
            WalletId = seed.Bank.Id, OperationTypeId = seed.AdjustmentTypeId, Amount = 15m, OperationDate = Today.AddDays(-7),
            CurrencyId = world.Usd, AdjustmentMode = "Delta",
        })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await CorrectionAmountAsync()).Should().Be(10m);
        (await AccountBalanceOnDateAsync(seed.Bank.Id, usd, Today.AddDays(-6))).Should().Be(213m);
        (await BalancesAsync()).Should().Be((0m, 183m, 30m));

        // Retroactive edit of a migrated income: amount and an earlier date.
        (await Client.PatchAsJsonAsync($"/api/v1/operations/{seed.IncomeId}", new
        {
            WalletId = seed.Bank.Id, OperationTypeId = world.IncomeTypeId, Amount = 60m, OperationDate = Today.AddDays(-10),
            CurrencyId = world.Eur,
        })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await AccountBalanceOnDateAsync(seed.Bank.Id, eur, Today.AddDays(-10))).Should().Be(160m);
        (await BalancesAsync()).Should().Be((20m, 183m, 30m));

        // A migrated expense with a spill part: deleted and restored as a whole; on USD the correction absorbs the part.
        (await Client.DeleteAsync($"/api/v1/operations/{seed.ExpenseId}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await BalancesAsync()).Should().Be((160m, 183m, 30m));
        (await CorrectionAmountAsync()).Should().Be(-2m);
        (await Client.PostAsync($"/api/v1/operations/{seed.ExpenseId}/restore", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await BalancesAsync()).Should().Be((20m, 183m, 30m));
        (await CorrectionAmountAsync()).Should().Be(10m);

        // The migrated deleted transfer (10 EUR -> 11 USD): restored, then deleted again — both sides at once.
        (await Client.PostAsync($"/api/v1/transfers/{seed.DeletedTransferId}/restore", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await BalancesAsync()).Should().Be((10m, 183m, 41m));
        (await AccountBalanceOnDateAsync(seed.Box.Id, boxUsd, Today.AddDays(-3))).Should().Be(41m);
        (await AccountBalanceOnDateAsync(seed.Box.Id, boxUsd, Today.AddDays(-4))).Should().Be(30m);
        (await Client.DeleteAsync($"/api/v1/transfers/{seed.DeletedTransferId}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await BalancesAsync()).Should().Be((20m, 183m, 30m));

        // The migrated live transfer through /operations/{id} (ADR-0014: delete and restore any kind but a correction).
        (await Client.DeleteAsync($"/api/v1/operations/{seed.TransferId}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await BalancesAsync()).Should().Be((20m, 213m, 0m), "the transfer of 30 USD returns; USD after the stated date grows");
        (await Client.PostAsync($"/api/v1/operations/{seed.TransferId}/restore", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await BalancesAsync()).Should().Be((20m, 183m, 30m));

        // issue46-verify.sql compares with the old tables, which the new version no longer writes: the balances are
        // checked against the postings instead.
        (await ReconcileAccountBalancesAsync()).Should().BeEmpty();
        await Fixture.AssertWalletInvariantAsync(seed.Bank.Id);
        await Fixture.AssertWalletInvariantAsync(seed.Box.Id);
    }

    [Fact]
    public async Task MigratedExpenses_LinkedToAFundALoanAPlanAndABudget_AreCountedOnce()
    {
        var loanExpenseId = Guid.NewGuid();
        var planExpenseId = Guid.NewGuid();
        var expenseDate = Today.AddDays(-8);
        var seed = await MigratedSeedAsync(async (connection, s) =>
        {
            var eur = s.Bank.Account(s.World.Eur);
            await InsertOperationAsync(connection, loanExpenseId, s.Bank.Id, eur.Id, s.World.Eur, s.World.ExpenseTypeId, null, 50m, -50m, expenseDate);
            await InsertOperationAsync(connection, planExpenseId, s.Bank.Id, eur.Id, s.World.Eur, s.World.ExpenseTypeId, null, 30m, -30m, expenseDate);
        });
        var world = seed.World;
        await using var connection = await Fixture.OpenConnectionAsync();

        // Fund: the migrated expense with a spill part (150 EUR = 140 EUR + 10 EUR covered by 12 USD) is spent once.
        var fund = await Client.CreateFundAsync(world.Eur, 1000m, name: "Отпуск");
        await ExecAsync(connection, "INSERT INTO funds.fund_spendings (fund_id, operation_id, created_at) VALUES (@f, @o, now())",
            ("f", fund.Id), ("o", seed.ExpenseId));
        var spent = await Client.GetFundAsync(fund.Id);
        spent.Spent.Value().Should().Be(150m);
        spent.Spendings.Should().ContainSingle().Which.Amount.Value().Should().Be(150m);

        // Loan: the payment is the operation amount, once.
        var creditor = await Client.CreateCreditorAsync();
        var loan = await Client.CreateLoanAsync(creditor.Id, world.Eur, 500m);
        await ExecAsync(connection, "INSERT INTO debts.loan_payments (loan_id, operation_id, created_at) VALUES (@l, @o, now())",
            ("l", loan.Id), ("o", loanExpenseId));
        var paid = await (await Client.GetAsync($"/api/v1/loans/{loan.Id}")).ReadAsync<LoanResponse>();
        paid.PaidAmount.Value().Should().Be(50m);
        paid.RemainingAmount.Value().Should().Be(450m);

        // Plan: a one-off planned expense executed by a migrated expense.
        var planResponse = await Client.PostAsJsonAsync("/api/v1/planned-transactions", new
        {
            OperationTypeId = world.ExpenseTypeId, Amount = "30", CurrencyId = world.Eur, WalletId = seed.Bank.Id,
            Description = (string?)null, StartDate = expenseDate, Recurrence = (object?)null,
        });
        planResponse.StatusCode.Should().Be(HttpStatusCode.Created, await planResponse.Content.ReadAsStringAsync());
        var planId = (await planResponse.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("id").GetGuid();
        await ExecAsync(connection,
            "INSERT INTO planning.occurrence_executions (id, planned_transaction_id, occurrence_date, operation_id, executed_at) " +
            "VALUES (gen_random_uuid(), @p, @d, @o, now())",
            ("p", planId), ("d", expenseDate), ("o", planExpenseId));
        var occurrences = await Client.GetFromJsonAsync<LupexWallet.Planning.Api.PlannedOccurrenceListResponse>(
            $"/api/v1/planned-occurrences?from={expenseDate:yyyy-MM-dd}&to={expenseDate:yyyy-MM-dd}&plannedTransactionId={planId}");
        var occurrence = occurrences!.Data.Should().ContainSingle().Subject;
        occurrence.Status.Should().Be("Executed");
        occurrence.ExecutedAmount.Amount.Should().Be("30");

        // Budget of the month: the three live expenses (150 + 50 + 30), each once; the spill part, the transfers, the
        // delta adjustment, the stated-balance correction and the deleted expense are not expenses of the budget.
        var category = await (await Client.PostAsJsonAsync("/api/v1/expense-categories",
            new { Name = "Всё", OperationTypeIds = new[] { world.ExpenseTypeId } })).Content.ReadFromJsonAsync<LupexWallet.IntegrationTests.Budgeting.ExpenseCategoryDtoResponse>();
        var budgetResponse = await Client.PostAsJsonAsync("/api/v1/budgets", new { Month = $"{expenseDate:yyyy-MM}", CurrencyId = world.Eur });
        budgetResponse.StatusCode.Should().Be(HttpStatusCode.Created, await budgetResponse.Content.ReadAsStringAsync());
        var budget = (await budgetResponse.Content.ReadFromJsonAsync<LupexWallet.IntegrationTests.Budgeting.BudgetDtoResponse>())!;
        (await Client.PutAsJsonAsync($"/api/v1/budgets/{budget.Id}/limits/{category!.Id}", new { Limit = "1000" })).EnsureSuccessStatusCode();
        var execution = await Client.GetFromJsonAsync<LupexWallet.IntegrationTests.Budgeting.BudgetExecutionDtoResponse>(
            $"/api/v1/budgets/{budget.Id}/execution");
        var expectedInMonth = 150m + 50m + 30m;
        decimal.Parse(execution!.Categories.Single(c => c.ExpenseCategoryId == category.Id).Actual, System.Globalization.CultureInfo.InvariantCulture)
            .Should().Be(expectedInMonth);
        decimal.Parse(execution.Totals.Actual, System.Globalization.CultureInfo.InvariantCulture).Should().Be(expectedInMonth);
        execution.ExcludedOperations.Should().BeEmpty();
    }
}
