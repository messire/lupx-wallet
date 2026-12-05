using System.Net;
using FluentAssertions;
using LupexWallet.IntegrationTests.Infrastructure;
using LupexWallet.IntegrationTests.MultiCurrency;
using Npgsql;
using Xunit;

namespace LupexWallet.IntegrationTests.Operations;

/// <summary>
/// The release check-list query backend/scripts/issue46-reconcile-account-balances.sql (successor of the stage 2 query, review W3, R2): no row while every
/// account balance equals its journal of postings (main amounts, spill parts, transfer sides, corrections); one row per account that
/// differs — e.g. a balance changed by an old container during the deploy window.
/// </summary>
public sealed class ReconcileAccountBalancesScriptTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private static string ScriptSql()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "scripts", "issue46-reconcile-account-balances.sql");
            if (File.Exists(path))
            {
                return File.ReadAllText(path);
            }
        }

        throw new FileNotFoundException("backend/scripts/issue46-reconcile-account-balances.sql not found above the test output directory.");
    }

    private async Task<List<(Guid AccountId, decimal Difference)>> RunScriptAsync()
    {
        await using var connection = await Fixture.OpenConnectionAsync();
        await using var command = new NpgsqlCommand(ScriptSql(), connection);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<(Guid, decimal)>();
        while (await reader.ReadAsync())
        {
            rows.Add((reader.GetGuid(reader.GetOrdinal("account_id")), reader.GetDecimal(reader.GetOrdinal("difference"))));
        }

        return rows;
    }

    [Fact]
    public async Task Script_ConsistentAccounts_NoRows_DriftedAccount_IsListedWithTheDifference()
    {
        await AuthenticateAsync();
        var world = await MultiCurrencyWorld.CreateAsync(Client, Fixture);
        var wallet = await world.CreateWalletAsync("Банк", (world.Eur, 10m), (world.Usd, 100m));
        var other = await world.CreateWalletAsync("Копилка", (world.Eur, 0m));
        await world.ExpenseAsync(wallet.Id, world.Eur, 50m); // spills to USD
        var transfer = await world.PostTransferAsync(wallet.Account(world.Usd).Id, 5m, targetWalletId: other.Id, targetCurrencyId: world.Usd);
        transfer.StatusCode.Should().Be(HttpStatusCode.Created, await transfer.Content.ReadAsStringAsync());

        (await RunScriptAsync()).Should().BeEmpty();

        await using (var connection = await Fixture.OpenConnectionAsync())
        await using (var command = new NpgsqlCommand(
                         "UPDATE wallets.accounts SET current_balance_amount = current_balance_amount + 50 WHERE id = @id", connection))
        {
            command.Parameters.AddWithValue("id", wallet.Id);
            await command.ExecuteNonQueryAsync();
        }

        (await RunScriptAsync()).Should().Equal((wallet.Id, 50m));
    }
}
