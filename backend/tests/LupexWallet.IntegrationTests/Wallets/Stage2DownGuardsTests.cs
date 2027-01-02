using System.Globalization;
using System.Net.Http.Json;
using FluentAssertions;
using LupexWallet.Funds.Infrastructure;
using LupexWallet.IntegrationTests.Funds;
using LupexWallet.IntegrationTests.Infrastructure;
using LupexWallet.IntegrationTests.MultiCurrency;
using LupexWallet.Wallets.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LupexWallet.IntegrationTests.Wallets;

/// <summary>
/// Review W3 R1: Down of the stage 2 migrations of Wallets (AddAccounts) and Funds (AllocationsPerAccount) fails while
/// data of several accounts exists, instead of losing it silently; without such data Wallets copies the account back into
/// the legacy wallet columns. A test always leaves the database migrated to the latest version.
/// </summary>
public sealed class Stage2DownGuardsTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private const string WalletsPrevious = "20260806193458_InitialCreate";
    private const string WalletsBeforePrimaryAccount = "20261202142434_AddAccounts";
    private const string FundsPrevious = "20261202122032_MergeDebtsIntoFunds";

    private async Task MigrateWalletsAsync(string? target = null)
    {
        using var scope = Fixture.Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<WalletsDbContext>().Database.GetService<IMigrator>().MigrateAsync(target);
    }

    private async Task MigrateFundsAsync(string? target = null)
    {
        using var scope = Fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FundsDbContext>().Database;
        if (target is not null)
        {
            // These tests are about the guards of the earlier migrations: the dated reserve journal of #126 (whose Down refuses while it
            // has a line, critic N7) is emptied first — the database as it was before FundKindAndReserveJournal.
            await db.ExecuteSqlRawAsync("DO $$ BEGIN IF to_regclass('funds.fund_reserve_entries') IS NOT NULL THEN DELETE FROM funds.fund_reserve_entries; END IF; END $$;");
        }

        await db.GetService<IMigrator>().MigrateAsync(target);
    }

    private static async Task<Exception> DownFailsAsync(Func<Task> down, Func<Task> up)
    {
        try
        {
            return (await down.Should().ThrowAsync<Exception>()).Which;
        }
        finally
        {
            await up();
        }
    }

    private async Task<MultiCurrencyWorld> WorldAsync()
    {
        await AuthenticateAsync();
        return await MultiCurrencyWorld.CreateAsync(Client, Fixture);
    }

    [Fact]
    public async Task WalletsDown_WithASecondAccount_FailsAndLosesNothing()
    {
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Банк", (world.Eur, 100m), (world.Usd, 10m));
        await using var connection = await Fixture.OpenConnectionAsync();

        var thrown = await DownFailsAsync(() => MigrateWalletsAsync(WalletsPrevious), () => MigrateWalletsAsync());

        thrown.ToString().Should().Contain("AddAccounts (wallets) cannot be reverted");
        (await connection.CountAsync("SELECT count(*) FROM wallets.accounts WHERE wallet_id = @w", ("w", wallet.Id))).Should().Be(2);
        (await connection.CountAsync(
            "SELECT count(*) FROM wallets.__ef_migrations_history WHERE migration_id LIKE '%AddAccounts'")).Should().Be(1);
    }

    [Fact]
    public async Task WalletsDown_WithADisplayCurrencyOtherThanTheAccounts_Fails()
    {
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Банк", (world.Eur, 100m));
        await using var connection = await Fixture.OpenConnectionAsync();
        // ADR-0032 §1: since PrimaryAccount the FK keeps the currency equal to the primary account's — the old state is
        // produced on the schema before it (Up then derives the currency from the account again).
        await MigrateWalletsAsync(WalletsBeforePrimaryAccount);
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "UPDATE wallets.wallets SET display_currency_id = @c WHERE id = @w";
            command.Parameters.AddWithValue("c", world.Usd);
            command.Parameters.AddWithValue("w", wallet.Id);
            await command.ExecuteNonQueryAsync();
        }

        var thrown = await DownFailsAsync(() => MigrateWalletsAsync(WalletsPrevious), () => MigrateWalletsAsync());

        thrown.ToString().Should().Contain("cannot be reverted");
    }

    [Fact]
    public async Task WalletsDown_WithOneAccountPerWallet_CopiesTheCurrentAccountBackIntoTheWallet()
    {
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Банк", (world.Eur, 100m));
        await world.ExpenseAsync(wallet.Id, world.Eur, 30m);
        await using var connection = await Fixture.OpenConnectionAsync();

        await MigrateWalletsAsync(WalletsPrevious);
        try
        {
            (await connection.CountAsync(
                "SELECT count(*) FROM wallets.wallets WHERE id = @w AND currency_id = @c AND initial_balance_amount = 100 " +
                "AND current_balance_amount = 70",
                ("w", wallet.Id), ("c", world.Eur))).Should().Be(1, "the balance after the migration is kept, not the migration-day snapshot");
        }
        finally
        {
            await MigrateWalletsAsync();
        }

        (await world.GetWalletAsync(wallet.Id)).Balance(world.Eur).Should().Be(70m);
    }

    [Fact]
    public async Task FundsDown_WithAReserveOnAnAccountOfAnotherCurrency_FailsAndLosesNothing()
    {
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Банк", (world.Eur, 100m), (world.Usd, 50m));
        var fund = await Client.CreateFundAsync(world.Eur, 500m, name: "Отпуск");
        var response = await Client.PostAsJsonAsync(
            $"/api/v1/funds/{fund.Id}/reserve",
            new { AccountId = wallet.Account(world.Usd).Id, Amount = 20m.ToString(CultureInfo.InvariantCulture) });
        response.IsSuccessStatusCode.Should().BeTrue(await response.Content.ReadAsStringAsync());
        await using var connection = await Fixture.OpenConnectionAsync();

        var thrown = await DownFailsAsync(() => MigrateFundsAsync(FundsPrevious), () => MigrateFundsAsync());

        thrown.ToString().Should().Contain("AllocationsPerAccount cannot be reverted");
        (await connection.CountAsync("SELECT count(*) FROM funds.fund_allocations WHERE currency_id = @c", ("c", world.Usd))).Should().Be(1);
    }

    [Fact]
    public async Task FundsDown_WithASpendingAtAManualRate_Fails()
    {
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Банк", (world.Eur, 100m));
        var fund = await Client.CreateFundAsync(world.Eur, 500m, name: "Отпуск");
        var spend = await Client.SpendAsync(fund.Id, wallet.Id, world.ExpenseTypeId, 10m);
        spend.IsSuccessStatusCode.Should().BeTrue(await spend.Content.ReadAsStringAsync());
        await using var connection = await Fixture.OpenConnectionAsync();
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "UPDATE funds.fund_spendings SET manual_rate = 1.1";
            await command.ExecuteNonQueryAsync();
        }

        var thrown = await DownFailsAsync(() => MigrateFundsAsync(FundsPrevious), () => MigrateFundsAsync());

        thrown.ToString().Should().Contain("AllocationsPerAccount cannot be reverted");
    }

    [Fact]
    public async Task FundsDown_WithoutPerAccountData_Succeeds()
    {
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Банк", (world.Eur, 100m));
        var fund = await Client.CreateFundAsync(world.Eur, 500m, name: "Отпуск");
        await Client.ReserveFundAsync(fund.Id, wallet.Id, 40m);
        await using var connection = await Fixture.OpenConnectionAsync();

        await MigrateFundsAsync(FundsPrevious);
        try
        {
            (await connection.CountAsync(
                "SELECT count(*) FROM information_schema.columns WHERE table_schema = 'funds' AND column_name = 'manual_rate'"))
                .Should().Be(0);
            (await connection.CountAsync("SELECT count(*) FROM funds.fund_allocations WHERE amount = 40")).Should().Be(1);
        }
        finally
        {
            await MigrateFundsAsync();
        }

        (await Client.GetFundAsync(fund.Id)).Reserved.Amount.Should().Be("40");
    }
}
