using System.Net;
using FluentAssertions;
using LupexWallet.IntegrationTests.Infrastructure;
using Xunit;
using static LupexWallet.IntegrationTests.MultiCurrency.MultiCurrencyWorld;

namespace LupexWallet.IntegrationTests.MultiCurrency;

/// <summary>
/// Stage 2 end to end through the API: transfers between accounts of different currencies (ADR-0012 §3, М2, М15;
/// ADR-0013 §7) and the life cycle of an account with history (М16, К8, К10). Rates: USD→EUR 0.8, GBP→EUR 1.25.
/// </summary>
public sealed class TransferAndAccountScenariosTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private async Task<MultiCurrencyWorld> WorldAsync()
    {
        await AuthenticateAsync();
        return await MultiCurrencyWorld.CreateAsync(Client, Fixture);
    }

    [Fact]
    public async Task TransferBetweenCurrencies_CreditsAtTheCurrentRate_DeleteAndRestoreMoveBothSides()
    {
        var world = await WorldAsync();
        var source = await world.CreateWalletAsync("Евро", (world.Eur, 200m));
        var target = await world.CreateWalletAsync("Доллары", (world.Usd, 0m));

        var transfer = await ReadAsync<McTransfer>(
            await world.PostTransferAsync(source.Id, 100m, targetAccountId: target.Id), HttpStatusCode.Created);

        transfer.TargetAmount.Value.Should().Be(125m, "М2: by default the current rate EUR→USD 1.25");
        transfer.TargetAmount.CurrencyId.Should().Be(world.Usd);
        transfer.RateValue.Should().Be(1.25m);
        (await world.GetWalletAsync(source.Id)).Balance(world.Eur).Should().Be(100m);
        (await world.GetWalletAsync(target.Id)).Balance(world.Usd).Should().Be(125m);

        (await Client.DeleteAsync($"/api/v1/transfers/{transfer.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await world.GetWalletAsync(source.Id)).Balance(world.Eur).Should().Be(200m);
        (await world.GetWalletAsync(target.Id)).Balance(world.Usd).Should().Be(0m);

        (await Client.PostAsync($"/api/v1/transfers/{transfer.Id}/restore", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await world.GetWalletAsync(source.Id)).Balance(world.Eur).Should().Be(100m);
        (await world.GetWalletAsync(target.Id)).Balance(world.Usd).Should().Be(125m, "the stored target amount, not a new rate");
        await Fixture.AssertWalletInvariantAsync(source.Id);
        await Fixture.AssertWalletInvariantAsync(target.Id);
    }

    [Fact]
    public async Task TransferBetweenCurrencies_EditedTargetAmount_IsCreditedAndGivesTheRate()
    {
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Банк", (world.Eur, 200m), (world.Usd, 0m));

        var transfer = await ReadAsync<McTransfer>(
            await world.PostTransferAsync(wallet.Account(world.Eur).Id, 100m, targetAccountId: wallet.Account(world.Usd).Id, targetAmount: 120m),
            HttpStatusCode.Created);

        transfer.SourceWalletId.Should().Be(wallet.Id);
        transfer.TargetWalletId.Should().Be(wallet.Id, "ADR-0012 §3: a transfer between the accounts of one wallet is allowed");
        transfer.TargetAmount.Value.Should().Be(120m);
        transfer.RateValue.Should().Be(1.2m, "rate = target amount / amount");
        var after = await world.GetWalletAsync(wallet.Id);
        after.Balance(world.Eur).Should().Be(100m);
        after.Balance(world.Usd).Should().Be(120m);
        await Fixture.AssertWalletInvariantAsync(wallet.Id);
    }

    [Fact]
    public async Task TransferToAWalletWithoutTheCurrency_CreatesTheAccountOfTheTarget()
    {
        var world = await WorldAsync();
        var source = await world.CreateWalletAsync("Евро", (world.Eur, 300m));
        var target = await world.CreateWalletAsync("Доллары", (world.Usd, 0m));

        // Without targetCurrencyId — the source currency (ADR-0013 §7); with it — the given one, converted.
        var sameCurrency = await ReadAsync<McTransfer>(
            await world.PostTransferAsync(source.Id, 100m, targetWalletId: target.Id), HttpStatusCode.Created);
        var converted = await ReadAsync<McTransfer>(
            await world.PostTransferAsync(source.Id, 100m, targetWalletId: target.Id, targetCurrencyId: world.Gbp), HttpStatusCode.Created);

        var after = await world.GetWalletAsync(target.Id);
        after.Accounts.Should().HaveCount(3, "М15, К7: EUR and GBP accounts are created at the target during the transfers");
        sameCurrency.TargetAccountId.Should().Be(after.Account(world.Eur).Id);
        sameCurrency.TargetAmount.Value.Should().Be(100m, "Q10: same currency — the same amount");
        converted.TargetAccountId.Should().Be(after.Account(world.Gbp).Id);
        converted.TargetAmount.Value.Should().Be(80m, "EUR→GBP 0.8 (cross rate through the primary currency)");
        after.Balance(world.Eur).Should().Be(100m);
        after.Balance(world.Gbp).Should().Be(80m);
        (await world.GetWalletAsync(source.Id)).Balance(world.Eur).Should().Be(100m);

        (await Client.DeleteAsync($"/api/v1/transfers/{converted.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var afterDelete = await world.GetWalletAsync(target.Id);
        afterDelete.Account(world.Gbp).Should().Match<McAccount>(
            a => a.CurrentBalance.Value == 0m && a.HasHistory, "ADR-0013 §7: deleting the transfer keeps the created account (the leg is its history)");
        await Fixture.AssertWalletInvariantAsync(target.Id);
    }

    [Fact]
    public async Task AccountLifeCycle_EmptyIsDeleted_WithOperationsIsArchived_LastActiveStays()
    {
        var world = await WorldAsync();
        var wallet = await world.CreateWalletAsync("Банк", (world.Eur, 100m), (world.Usd, 0m), (world.Gbp, 0m));
        var usd = wallet.Account(world.Usd).Id;
        var gbp = wallet.Account(world.Gbp).Id;
        await world.IncomeAsync(wallet.Id, world.Usd, 30m);

        (await world.DeleteAccountAsync(wallet.Id, gbp)).StatusCode.Should().Be(HttpStatusCode.NoContent, "М16: an account without operations is deleted");
        var hasHistory = await world.DeleteAccountAsync(wallet.Id, usd);
        (await ProblemAsync(hasHistory, HttpStatusCode.Conflict)).Type.Should().EndWith("/account-has-history");

        var archived = await ReadAsync<McAccount>(await world.ArchiveAccountAsync(wallet.Id, usd), HttpStatusCode.OK);
        archived.IsArchived.Should().BeTrue("М16: an account with operations is archived");
        var lastActive = await world.ArchiveAccountAsync(wallet.Id, wallet.Account(world.Eur).Id);
        (await ProblemAsync(lastActive, HttpStatusCode.Conflict)).Type.Should().EndWith("/account-is-last");

        var after = await world.GetWalletAsync(wallet.Id);
        after.Accounts.Select(a => a.CurrencyId).Should().BeEquivalentTo(new[] { world.Eur, world.Usd });
        after.CurrentBalance.Value.Should().Be(124m, "К8: the archived account stays in the wallet balance: 100 EUR + 30 USD × 0.8");

        // A soft-deleted operation is history too: the account still cannot be deleted.
        var operations = await Client.ListOperationsAsync(wallet.Id);
        (await Client.DeleteAsync($"/api/v1/operations/{operations.Single().Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await world.DeleteAccountAsync(wallet.Id, usd)).StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task ConcurrentFirstEntriesInANewCurrency_CreateExactlyOneAccount()
    {
        var world = await WorldAsync();
        var source = await world.CreateWalletAsync("Евро", (world.Eur, 500m));
        var target = await world.CreateWalletAsync("Доллары", (world.Usd, 0m));

        var responses = await Task.WhenAll(
            world.PostTransferAsync(source.Id, 50m, targetWalletId: target.Id, targetCurrencyId: world.Gbp),
            world.PostOperationAsync(target.Id, world.IncomeTypeId, world.Gbp, 10m),
            world.PostTransferAsync(source.Id, 25m, targetWalletId: target.Id, targetCurrencyId: world.Gbp),
            world.PostOperationAsync(target.Id, world.IncomeTypeId, world.Gbp, 5m));

        foreach (var response in responses)
        {
            response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        }

        var after = await world.GetWalletAsync(target.Id);
        after.Accounts.Where(a => a.CurrencyId == world.Gbp).Should().ContainSingle("М1: one account per currency, the wallet lock serializes the creation");
        after.Balance(world.Gbp).Should().Be(40m + 10m + 20m + 5m);
        await Fixture.AssertWalletInvariantAsync(target.Id);
    }
}
