using System.Net;
using FluentAssertions;
using LupexWallet.IntegrationTests.Infrastructure;
using LupexWallet.IntegrationTests.MultiCurrency;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace LupexWallet.IntegrationTests.Operations;

/// <summary>
/// Review W3 C1 (lost update): a command reads an account before it takes the wallet lock (to learn the lock key), another
/// command commits a change of that account meanwhile, and the first one then writes a delta. The read under the lock and
/// the write must see the committed state, not the copy the change tracker kept from the first read.
/// </summary>
public sealed class StaleAccountReadTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private async Task<MultiCurrencyWorld> WorldAsync()
    {
        await AuthenticateAsync();
        return await MultiCurrencyWorld.CreateAsync(Client, Fixture);
    }

    /// <summary>Another transaction (another connection) commits a change of the account balance.</summary>
    private async Task CommitConcurrentChangeAsync(Guid accountId, decimal delta)
    {
        await using var connection = await Fixture.OpenConnectionAsync();
        await using var command = new NpgsqlCommand(
            "UPDATE wallets.accounts SET current_balance_amount = current_balance_amount + @d WHERE id = @id", connection);
        command.Parameters.AddWithValue("d", delta);
        command.Parameters.AddWithValue("id", accountId);
        (await command.ExecuteNonQueryAsync()).Should().Be(1);
    }

    private async Task<decimal> StoredBalanceAsync(Guid accountId)
    {
        await using var connection = await Fixture.OpenConnectionAsync();
        await using var command = new NpgsqlCommand("SELECT current_balance_amount FROM wallets.accounts WHERE id = @id", connection);
        command.Parameters.AddWithValue("id", accountId);
        return (decimal)(await command.ExecuteScalarAsync())!;
    }

    [Fact]
    public async Task Gateway_ReadThenConcurrentCommitThenWrite_ReadsAndWritesTheCommittedBalance()
    {
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Евро", (world.Eur, 100m));
        var accountId = new AccountId(wallet.Id);

        using var scope = Fixture.Factory.Services.CreateScope();
        var gateway = scope.ServiceProvider.GetRequiredService<IWalletBalanceGateway>();

        (await gateway.GetAccountAsync(accountId, default))!.CurrentBalance.Amount.Should().Be(100m);
        await CommitConcurrentChangeAsync(wallet.Id, -30m);

        (await gateway.GetAccountAsync(accountId, default))!.CurrentBalance.Amount.Should().Be(70m, "a read under the lock sees the commit");
        (await gateway.GetAccountsAsync(new WalletId(wallet.Id), default)).Single().CurrentBalance.Amount.Should().Be(70m);

        await gateway.ApplyAccountDeltaAsync(accountId, new Money(-50m, new CurrencyId(world.Eur)), default);
        (await StoredBalanceAsync(wallet.Id)).Should().Be(20m, "the delta is applied to the committed balance, not to 100");
    }

    [Fact]
    public async Task Gateway_WriteThenConcurrentCommitThenWrite_RefreshesTheTrackedWallet()
    {
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Евро", (world.Eur, 100m));
        var accountId = new AccountId(wallet.Id);
        var eur = new CurrencyId(world.Eur);

        using var scope = Fixture.Factory.Services.CreateScope();
        var gateway = scope.ServiceProvider.GetRequiredService<IWalletBalanceGateway>();

        await gateway.ApplyAccountDeltaAsync(accountId, new Money(-10m, eur), default); // the wallet is tracked now (90)
        await CommitConcurrentChangeAsync(wallet.Id, -30m);                               // 60 in the database

        await gateway.ApplyAccountDeltaAsync(accountId, new Money(-5m, eur), default);
        (await StoredBalanceAsync(wallet.Id)).Should().Be(55m);

        // An account added by another transaction is seen by EnsureAccount (no second account of the currency).
        var usdAccountId = await world.AddAccountAsync(wallet.Id, world.Usd, 7m);
        var ensured = await gateway.EnsureAccountAsync(new WalletId(wallet.Id), new CurrencyId(world.Usd), default);
        ensured.Id.Value.Should().Be(usdAccountId);
        ensured.CurrentBalance.Amount.Should().Be(7m);
    }

    [Fact]
    public async Task Transfer_QueuedBehindAnExpenseOfTheSourceAccount_DebitsTheBalanceLeftByTheExpense()
    {
        var world = await WorldAsync();
        var source = await world.CreateWalletAsync("Евро", (world.Eur, 100m));
        var target = await world.CreateWalletAsync("Копилка", (world.Eur, 0m));

        // The expense takes the lock first thing and queues first; the transfer reads the source account (100) before
        // it locks and queues second. After the release the expense commits 70, then the transfer debits 50 → 20.
        var responses = await Fixture.SendQueuedBehindWalletLockAsync(
            source.Id,
            () => world.PostOperationAsync(source.Id, world.ExpenseTypeId, world.Eur, 30m),
            () => world.PostTransferAsync(source.Id, 50m, targetAccountId: target.Id));

        responses[0].StatusCode.Should().Be(HttpStatusCode.Created, await responses[0].Content.ReadAsStringAsync());
        responses[1].StatusCode.Should().Be(HttpStatusCode.Created, await responses[1].Content.ReadAsStringAsync());
        (await world.GetWalletAsync(source.Id)).Balance(world.Eur).Should().Be(20m, "no lost update (was 50)");
        (await world.GetWalletAsync(target.Id)).Balance(world.Eur).Should().Be(50m);
        await Fixture.AssertWalletInvariantAsync(source.Id);
        await Fixture.AssertWalletInvariantAsync(target.Id);
    }
}
