using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using LupexWallet.BuildingBlocks.Infrastructure;
using LupexWallet.IntegrationTests.Infrastructure;
using LupexWallet.IntegrationTests.MultiCurrency;
using LupexWallet.Wallets.Domain;
using MediatR;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static LupexWallet.IntegrationTests.MultiCurrency.MultiCurrencyWorld;

namespace LupexWallet.IntegrationTests.BalanceHistory;

/// <summary>
/// AccountRemoved across modules (К8, ADR-0013 §9; ADR-0002 §2): DELETE …/accounts/{id} of an account without
/// operations — Wallets raises AccountRemoved, BalanceHistory (AccountRemovedHandler) removes that account's snapshots
/// with a SnapshotDeleted audit entry each, Operations removes its stated-balance corrections; the other account keeps
/// everything. One transaction: a failing later subscriber rolls back the account, the snapshots and the corrections.
/// </summary>
public sealed class AccountRemovedCrossModuleTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private sealed class FailingAfterAccountRemoved : INotificationHandler<DomainEventNotification<AccountRemoved>>
    {
        public Task Handle(DomainEventNotification<AccountRemoved> notification, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("simulated failure of a later subscriber");
    }

    private sealed record Arranged(MultiCurrencyWorld World, McWallet Wallet, Guid Removed, Guid Kept, DateOnly Start);

    private async Task<long> CountAsync(string sql, Guid accountId)
    {
        await using var connection = await Fixture.OpenConnectionAsync();
        return await connection.CountAsync(sql, ("a", accountId));
    }

    private Task<long> SnapshotsAsync(Guid accountId) =>
        CountAsync("SELECT count(*) FROM balance_history.balance_snapshots WHERE account_id = @a", accountId);

    private Task<long> CorrectionsAsync(Guid accountId) =>
        CountAsync("SELECT count(*) FROM operations.postings WHERE account_id = @a AND transaction_kind = 'StatedBalanceCorrection'", accountId);

    /// <summary>EUR account (kept) and USD account (to remove), both with snapshots from the start date and a stated balance.</summary>
    private async Task<Arranged> ArrangeAsync()
    {
        await AuthenticateAsync();
        var world = await MultiCurrencyWorld.CreateAsync(Client, Fixture);
        var start = Today.AddDays(-2);
        var walletResponse = await Client.CreateWalletAsync(initialBalanceAmount: 100m, accountingStartDate: start, currencyCode: "EUR");
        var removed = await world.AddAccountAsync(walletResponse.Id, world.Usd, 30m, start);
        var wallet = await world.GetWalletAsync(walletResponse.Id);
        var kept = wallet.Account(world.Eur).Id;
        await Fixture.BackfillSnapshotsAsync(wallet.Id);
        foreach (var account in new[] { kept, removed })
        {
            var response = await Client.PutAsJsonAsync(
                $"/api/v1/wallets/{wallet.Id}/accounts/{account}/stated-balances/{Today.AddDays(-1):yyyy-MM-dd}", new { Amount = 25m });
            response.IsSuccessStatusCode.Should().BeTrue(await response.Content.ReadAsStringAsync());
        }

        (await SnapshotsAsync(removed)).Should().Be(3);
        (await SnapshotsAsync(kept)).Should().Be(3);
        (await CorrectionsAsync(removed)).Should().Be(1);
        return new Arranged(world, wallet, removed, kept, start);
    }

    [Fact]
    public async Task DeletingAnAccountWithoutOperations_RemovesItsSnapshotsWithAuditAndItsCorrections_OnlyItsOwn()
    {
        var (world, wallet, removed, kept, _) = await ArrangeAsync();
        var snapshotAuditBefore = (await Client.GetAuditEntriesAsync("BalanceSnapshot", wallet.Id)).Count(e => e.Action == "SnapshotDeleted");

        var response = await world.DeleteAccountAsync(wallet.Id, removed);

        response.StatusCode.Should().Be(HttpStatusCode.NoContent, "a stated balance is not history (К8): " + await response.Content.ReadAsStringAsync());
        (await SnapshotsAsync(removed)).Should().Be(0);
        (await CorrectionsAsync(removed)).Should().Be(0);
        (await SnapshotsAsync(kept)).Should().Be(3, "the other account of the wallet keeps its snapshots");
        (await CorrectionsAsync(kept)).Should().Be(1);

        var deleted = (await Client.GetAuditEntriesAsync("BalanceSnapshot", wallet.Id)).Where(e => e.Action == "SnapshotDeleted").ToList();
        deleted.Should().HaveCount(snapshotAuditBefore + 3, "one SnapshotDeleted entry per removed snapshot");
        deleted.Should().OnlyContain(e => e.Changes.Any(c => c.Field == "AccountId" && c.OldValue == removed.ToString()));
        (await Client.GetAuditEntriesAsync("Wallet", wallet.Id)).Should().Contain(e => e.Action == "AccountRemoved");
        (await world.GetWalletAsync(wallet.Id)).Accounts.Should().ContainSingle(a => a.Id == kept);
        await Fixture.AssertWalletInvariantAsync(wallet.Id, "after the account removal");
    }

    [Fact]
    public async Task DeletingAnAccount_FailingLaterSubscriber_RollsBackTheAccountItsSnapshotsAndCorrections()
    {
        var (world, wallet, removed, _, _) = await ArrangeAsync();
        await using var factory = Fixture.Factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddScoped<INotificationHandler<DomainEventNotification<AccountRemoved>>, FailingAfterAccountRemoved>()));
        using var faulty = factory.CreateClient();
        faulty.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Fixture.Token);

        var response = await faulty.DeleteAsync($"/api/v1/wallets/{wallet.Id}/accounts/{removed}");

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        (await world.GetWalletAsync(wallet.Id)).Accounts.Should().Contain(a => a.Id == removed);
        (await SnapshotsAsync(removed)).Should().Be(3, "the snapshot removal is part of the rolled-back transaction");
        (await CorrectionsAsync(removed)).Should().Be(1);
        (await Client.GetAuditEntriesAsync("BalanceSnapshot", wallet.Id)).Should().NotContain(e => e.Action == "SnapshotDeleted");
    }
}
