using System.Net.Http.Json;
using FluentAssertions;
using LupexWallet.BalanceHistory.Infrastructure;
using LupexWallet.Funds.Infrastructure;
using LupexWallet.IntegrationTests.Funds;
using LupexWallet.IntegrationTests.MultiCurrency;
using LupexWallet.IntegrationTests.Infrastructure;
using LupexWallet.Operations.Infrastructure;
using LupexWallet.Wallets.Infrastructure;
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

    // ---- The whole stage 2 on a production-shaped database (docs/PROGRESS.md, stage 2, section 3; ADR-0013 §2) ----

    private const string WalletsPrevious = "20260806193458_InitialCreate";
    private const string BalanceHistoryPrevious = "20260903202834_InitialCreate";
    private const string FundsPrevious = "20261202122032_MergeDebtsIntoFunds";

    private static readonly string[] Stage2Tables =
    [
        "wallets.wallets", "wallets.accounts", "operations.operations", "operations.transfers", "operations.operation_spill_parts",
        "balance_history.balance_snapshots", "funds.fund_allocations", "funds.fund_linked_releases", "funds.fund_spendings",
    ];

    private async Task MigrateStage2ModulesAsync(bool down)
    {
        using var scope = Fixture.Factory.Services.CreateScope();
        var sp = scope.ServiceProvider;
        if (down)
        {
            await sp.GetRequiredService<FundsDbContext>().Database.GetService<IMigrator>().MigrateAsync(FundsPrevious);
            await sp.GetRequiredService<BalanceHistoryDbContext>().Database.GetService<IMigrator>().MigrateAsync(BalanceHistoryPrevious);
            await sp.GetRequiredService<OperationsDbContext>().Database.GetService<IMigrator>().MigrateAsync(PreviousMigration);
            await sp.GetRequiredService<WalletsDbContext>().Database.GetService<IMigrator>().MigrateAsync(WalletsPrevious);
        }
        else
        {
            // The order of Program.cs (docs/PROGRESS.md, stage 2, section 3).
            await Fixture.Factory.MigrateAllAsync();
        }
    }

    /// <summary>A content hash of every table the stage 2 transfers write, to prove a repeated run changes nothing.</summary>
    private static async Task<Dictionary<string, string>> FingerprintAsync(NpgsqlConnection connection)
    {
        var result = new Dictionary<string, string>();
        foreach (var table in Stage2Tables)
        {
            await using var command = new NpgsqlCommand(
                $"SELECT count(*)::text || ':' || coalesce(md5(string_agg(t::text, '|' ORDER BY t::text)), '') FROM {table} t", connection);
            result[table] = (string)(await command.ExecuteScalarAsync())!;
        }

        return result;
    }

    private sealed record ProdSeed(
        Guid Wallet, Guid OtherWallet, Guid Currency, Guid Income, Guid Expense, Guid Correction, Guid Transfer, Guid Fund, DateOnly Start);

    /// <summary>
    /// Rows exactly as stage 1 wrote them: wallet W (1000 initial; income 500, expense 100 spent from fund F, balance
    /// stated at 1350 → correction −50, transfer of 70 to W2; current 1280) and W2 (0 initial, current 70); snapshots of
    /// every day with a movement; fund F with a reserve of 300 on W, the spending and its linked release.
    /// </summary>
    private async Task<ProdSeed> SeedProductionShapeAsync(NpgsqlConnection connection, Guid currency, Guid walletType, Guid incomeType, Guid expenseType)
    {
        var seed = new ProdSeed(
            Guid.NewGuid(), Guid.NewGuid(), currency, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            Today.AddDays(-10));
        var sourceLeg = Guid.NewGuid();
        var targetLeg = Guid.NewGuid();
        var created = DateTimeOffset.UtcNow.AddDays(-10);

        await using var transaction = await connection.BeginTransactionAsync();
        async Task Exec(string sql, params (string Name, object? Value)[] parameters)
        {
            await using var command = new NpgsqlCommand(sql, connection, transaction);
            foreach (var (name, value) in parameters)
            {
                command.Parameters.AddWithValue(name, value ?? DBNull.Value);
            }

            await command.ExecuteNonQueryAsync();
        }

        const string wallet =
            "INSERT INTO wallets.wallets (id, name, wallet_type_id, purpose_description, currency_id, initial_balance_amount, " +
            "current_balance_amount, accounting_start_date, include_in_total, is_primary, is_archived, display_order, color, icon, " +
            "created_at, updated_at) VALUES (@id, @name, @type, NULL, @currency, @initial, @current, @start, TRUE, @primary, FALSE, @order, " +
            "NULL, NULL, @created, @created)";
        await Exec(wallet, ("id", seed.Wallet), ("name", "Основной"), ("type", walletType), ("currency", currency), ("initial", 1000m),
            ("current", 1280m), ("start", seed.Start), ("primary", true), ("order", 0), ("created", created));
        await Exec(wallet, ("id", seed.OtherWallet), ("name", "Копилка"), ("type", walletType), ("currency", currency), ("initial", 0m),
            ("current", 70m), ("start", seed.Start), ("primary", false), ("order", 1), ("created", created));

        const string operation =
            "INSERT INTO operations.operations (id, wallet_id, operation_type_id, currency_id, operation_date, created_at, updated_at, " +
            "amount, applied_delta_amount, is_correction, stated_balance_amount, transfer_id) " +
            "VALUES (@id, @wallet, @type, @currency, @date, now(), now(), @amount, @delta, @isCorrection, @stated, @transfer)";
        async Task Operation(Guid id, Guid walletId, Guid? type, DateOnly date, decimal amount, decimal delta, decimal? stated = null, Guid? transfer = null) =>
            await Exec(operation, ("id", id), ("wallet", walletId), ("type", type), ("currency", currency), ("date", date), ("amount", amount),
                ("delta", delta), ("isCorrection", stated is not null), ("stated", stated), ("transfer", transfer));
        await Operation(seed.Income, seed.Wallet, incomeType, Today.AddDays(-5), 500m, 500m);
        await Operation(seed.Expense, seed.Wallet, expenseType, Today.AddDays(-4), 100m, -100m);
        await Operation(seed.Correction, seed.Wallet, null, Today.AddDays(-3), -50m, -50m, stated: 1350m);
        await Operation(sourceLeg, seed.Wallet, expenseType, Today.AddDays(-2), 70m, -70m, transfer: seed.Transfer);
        await Operation(targetLeg, seed.OtherWallet, expenseType, Today.AddDays(-2), 70m, 70m, transfer: seed.Transfer);
        await Exec(
            "INSERT INTO operations.transfers (id, source_wallet_id, target_wallet_id, source_operation_id, target_operation_id, " +
            "currency_id, transfer_date, created_at, amount) VALUES (@id, @source, @target, @sourceLeg, @targetLeg, @currency, @date, now(), 70)",
            ("id", seed.Transfer), ("source", seed.Wallet), ("target", seed.OtherWallet), ("sourceLeg", sourceLeg), ("targetLeg", targetLeg),
            ("currency", currency), ("date", Today.AddDays(-2)));

        const string snapshot =
            "INSERT INTO balance_history.balance_snapshots (wallet_id, snapshot_date, balance_amount, currency_id, created_at, updated_at) " +
            "VALUES (@wallet, @date, @balance, @currency, now(), now())";
        foreach (var (walletId, days, balance) in new[]
                 {
                     (seed.Wallet, -5, 1500m), (seed.Wallet, -4, 1400m), (seed.Wallet, -3, 1350m), (seed.Wallet, -2, 1280m),
                     (seed.OtherWallet, -2, 70m),
                 })
        {
            await Exec(snapshot, ("wallet", walletId), ("date", Today.AddDays(days)), ("balance", balance), ("currency", currency));
        }

        await Exec(
            "INSERT INTO funds.funds (id, name, target_amount, currency_id, status, created_at, updated_at) " +
            "VALUES (@id, 'Отпуск', 500, @currency, 'Active', @t, @t)",
            ("id", seed.Fund), ("currency", currency), ("t", created));
        await Exec(
            "INSERT INTO funds.fund_allocations (id, fund_id, wallet_id, amount, created_at, updated_at) VALUES (gen_random_uuid(), @fund, @wallet, 300, @t, @t)",
            ("fund", seed.Fund), ("wallet", seed.Wallet), ("t", created));
        await Exec(
            "INSERT INTO funds.fund_spendings (id, fund_id, operation_id, wallet_id, amount, spending_date, created_at) " +
            "VALUES (gen_random_uuid(), @fund, @operation, @wallet, 100, @date, @t)",
            ("fund", seed.Fund), ("operation", seed.Expense), ("wallet", seed.Wallet), ("date", Today.AddDays(-4)), ("t", created));
        await Exec(
            "INSERT INTO funds.fund_linked_releases (id, fund_id, operation_id, wallet_id, amount, created_at, updated_at) " +
            "VALUES (gen_random_uuid(), @fund, @operation, @wallet, 100, @t, @t)",
            ("fund", seed.Fund), ("operation", seed.Expense), ("wallet", seed.Wallet), ("t", created));

        await transaction.CommitAsync();
        return seed;
    }

    [Fact]
    public async Task Stage2_OnAProductionShapedDatabase_MovesEverythingToTheAccountWithTheWalletsId_SumsUnchanged_RerunIsSafe()
    {
        await AuthenticateAsync();
        var currency = await Client.CreateCurrencyAsync("EUR", "Евро");
        var walletType = await Client.CreateWalletTypeAsync("Банк");
        var incomeType = await Client.CreateOperationTypeIdAsync("Income", "Зарплата");
        var expenseType = await Client.CreateOperationTypeIdAsync("Expense", "Покупки");
        await using var connection = await Fixture.OpenConnectionAsync();

        ProdSeed seed;
        await MigrateStage2ModulesAsync(down: true);
        try
        {
            seed = await SeedProductionShapeAsync(connection, currency.Id, walletType.Id, incomeType, expenseType);
        }
        finally
        {
            await MigrateStage2ModulesAsync(down: false);
        }

        // ---- Tables: one account per wallet with its id; nothing left without an account; sums unchanged ----
        (await connection.CountAsync("SELECT count(*) FROM wallets.accounts")).Should().Be(2);
        (await connection.CountAsync(
            "SELECT count(*) FROM wallets.accounts a JOIN wallets.wallets w ON w.id = a.id AND w.id = a.wallet_id " +
            "WHERE a.currency_id = w.currency_id AND a.initial_balance_amount = w.initial_balance_amount " +
            "AND a.current_balance_amount = w.current_balance_amount AND a.accounting_start_date = w.accounting_start_date " +
            "AND w.display_currency_id = w.currency_id AND NOT a.is_archived")).Should().Be(2, "М5: the account copies the wallet");
        (await connection.CountAsync(
            "SELECT (SELECT count(*) FROM operations.operations WHERE account_id <> wallet_id) " +
            "+ (SELECT count(*) FROM operations.transfers WHERE source_account_id <> source_wallet_id OR target_account_id <> target_wallet_id " +
            "   OR target_amount <> amount OR target_currency_id <> currency_id) " +
            "+ (SELECT count(*) FROM balance_history.balance_snapshots WHERE account_id <> wallet_id) " +
            "+ (SELECT count(*) FROM funds.fund_allocations WHERE account_id <> wallet_id OR currency_id IS NULL) " +
            "+ (SELECT count(*) FROM funds.fund_linked_releases WHERE account_id <> wallet_id) " +
            "+ (SELECT count(*) FROM funds.fund_spendings WHERE account_id <> wallet_id OR currency_id IS NULL)"))
            .Should().Be(0, "every reference moves to account_id = wallet_id (ADR-0013 §2)");
        (await connection.CountAsync(
            "SELECT count(*) FROM operations.operations o JOIN wallets.accounts a ON a.id = o.account_id WHERE o.currency_id <> a.currency_id"))
            .Should().Be(0, "the release check-list query: no operation in a currency other than its account's");
        (await connection.CountAsync("SELECT count(*) FROM balance_history.balance_snapshots")).Should().Be(5);
        await Fixture.AssertWalletInvariantAsync(seed.Wallet, "after the migration");
        await Fixture.AssertWalletInvariantAsync(seed.OtherWallet, "after the migration");

        // ---- Rerun of every data transfer (as an operator would, by hand): nothing changes ----
        var before = await FingerprintAsync(connection);
        foreach (var sql in new[] { WalletsToAccountsTransfer.Sql, OperationsAccountsTransfer.Sql, SnapshotsPerAccountTransfer.Sql, AllocationsPerAccountTransfer.Sql })
        {
            await ExecAsync(connection, sql);
        }

        (await FingerprintAsync(connection)).Should().BeEquivalentTo(before);

        // ---- The API sees the migrated data on the account (stage 2 read paths) ----
        var migrated = (await Client.GetFromJsonAsync<McWallet>($"/api/v1/wallets/{seed.Wallet}"))!;
        var account = migrated.Accounts.Should().ContainSingle().Subject;
        account.Id.Should().Be(seed.Wallet);
        account.CurrentBalance.Value.Should().Be(1280m);
        account.InitialBalance.Value.Should().Be(1000m);
        account.AccountingStartDate.Should().Be(seed.Start);
        account.HasHistory.Should().BeTrue();
        migrated.CurrentBalance.Value.Should().Be(1280m);
        migrated.DisplayCurrencyId.Should().Be(currency.Id);

        (await Client.ListOperationsAsync(seed.Wallet)).Should().HaveCount(4).And.OnlyContain(o => o.WalletId == seed.Wallet);
        (await Client.GetFromJsonAsync<McOperation>($"/api/v1/operations/{seed.Income}"))!.AccountId.Should().Be(seed.Wallet);
        var transfer = (await Client.GetFromJsonAsync<McTransfer>($"/api/v1/transfers/{seed.Transfer}"))!;
        transfer.SourceAccountId.Should().Be(seed.Wallet);
        transfer.TargetAccountId.Should().Be(seed.OtherWallet);
        transfer.TargetAmount.Value.Should().Be(70m);
        (await Client.GetWalletBalanceOnDateAsync(seed.Wallet, Today.AddDays(-3))).Should().Be(1350m);
        var snapshots = await Client.GetSnapshotsAsync(seed.Wallet, Today.AddDays(-5), Today.AddDays(-2));
        snapshots.Select(x => (x.AccountId, x.Balance.Amount)).Should().Equal(
            (seed.Wallet, "1500"), (seed.Wallet, "1400"), (seed.Wallet, "1350"), (seed.Wallet, "1280"));
        var fund = await Client.GetFundAsync(seed.Fund);
        fund.Allocations.Should().ContainSingle().Which.Should().Match<FundAllocationResponse>(a =>
            a.AccountId == seed.Wallet && a.Amount.Amount == "300" && a.Amount.CurrencyId == currency.Id);
        fund.Spendings.Should().ContainSingle().Which.Should().Match<FundSpendingResponse>(s =>
            s.AccountId == seed.Wallet && s.OperationId == seed.Expense && s.IsCounted);
        fund.Reserved.Amount.Should().Be("300");

        // ---- ... and keeps working on it ----
        var response = await Client.PostAsJsonAsync("/api/v1/operations", new
        {
            WalletId = seed.Wallet, OperationTypeId = expenseType, Amount = "30", OperationDate = Today,
            CurrencyId = await Client.GetWalletCurrencyIdAsync(seed.Wallet),
        });
        response.IsSuccessStatusCode.Should().BeTrue(await response.Content.ReadAsStringAsync());
        (await Client.GetFromJsonAsync<McWallet>($"/api/v1/wallets/{seed.Wallet}"))!.CurrentBalance.Value.Should().Be(1250m);
        await Fixture.AssertWalletInvariantAsync(seed.Wallet, "after a new operation on the migrated account");
    }
}
