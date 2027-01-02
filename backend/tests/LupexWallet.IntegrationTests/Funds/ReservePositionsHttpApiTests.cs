using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using LupexWallet.IntegrationTests.Infrastructure;
using LupexWallet.IntegrationTests.MultiCurrency;
using Xunit;

namespace LupexWallet.IntegrationTests.Funds;

/// <summary>
/// #161 (ADR-0032 §2, §4): the HTTP form of the new reserve positions on PostgreSQL — POST /funds/{id}/reserve with walletId and
/// currencyId (a position of the whole wallet, or an addressed position in another currency), POST /funds/{id}/release with
/// allocationId (the chosen position in its own currency); the legacy bodies { accountId, amount } keep working.
/// World: USD primary, EUR→USD 1.10; wallet USD 1000 + EUR 500 (example 2 of §5).
/// </summary>
public sealed class ReservePositionsHttpApiTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private sealed record Money(string Amount, Guid CurrencyId)
    {
        public decimal Value => decimal.Parse(Amount, CultureInfo.InvariantCulture);
    }

    private sealed record Position(Guid Id, Guid WalletId, Guid? AccountId, Money Amount);

    private sealed record Fund(Guid Id, List<Position> Allocations);

    private sealed record WalletRow(Guid WalletId, Money Free, Money Reserved);

    private async Task<(MultiCurrencyWorld World, McWallet Wallet, Guid FundId)> ArrangeAsync()
    {
        await AuthenticateAsync();
        var world = await MultiCurrencyWorld.CreateAsync(Client, Fixture, seedRates: false);
        await world.SetLatestRateAsync(world.Eur, world.Usd, 1.10m);
        var wallet = await world.CreateWalletAsync("Кошелёк", (world.Usd, 1000m), (world.Eur, 500m));
        var fund = await Client.CreateFundAsync(world.Eur, 100000m, name: "Отпуск");
        return (world, wallet, fund.Id);
    }

    private Task<HttpResponseMessage> ReserveAsync(Guid fundId, object body) =>
        Client.PostAsJsonAsync($"/api/v1/funds/{fundId}/reserve", body);

    private Task<HttpResponseMessage> ReleaseAsync(Guid fundId, object body) =>
        Client.PostAsJsonAsync($"/api/v1/funds/{fundId}/release", body);

    private async Task<Fund> FundAsync(Guid fundId) => (await Client.GetFromJsonAsync<Fund>($"/api/v1/funds/{fundId}"))!;

    [Fact]
    public async Task Reserve_WalletAndCurrencyWithoutAccount_CreatesThePositionOfTheWholeWallet_AndRepeatIncreasesIt()
    {
        var (world, wallet, fundId) = await ArrangeAsync();

        (await ReserveAsync(fundId, new { WalletId = wallet.Id, CurrencyId = world.Eur, Amount = "400" })).StatusCode.Should().Be(HttpStatusCode.OK);
        var first = (await FundAsync(fundId)).Allocations.Single();
        first.AccountId.Should().BeNull("«Весь кошелёк» — no account, even with an account of that currency in the wallet");
        first.WalletId.Should().Be(wallet.Id);
        (first.Amount.Value, first.Amount.CurrencyId).Should().Be((400m, world.Eur));

        (await ReserveAsync(fundId, new { WalletId = wallet.Id, AccountId = (Guid?)null, CurrencyId = world.Eur, Amount = "300" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        var position = (await FundAsync(fundId)).Allocations.Single();
        position.Id.Should().Be(first.Id, "the same fund, wallet, scope and currency increase the position (§2)");
        position.Amount.Value.Should().Be(700m);

        var reservations = (await Client.GetFromJsonAsync<WalletRow>($"/api/v1/funds/wallet-reservations/{wallet.Id}"))!;
        reservations.Reserved.Value.Should().Be(770m, "700 EUR at 1.10 in the wallet currency USD");
        reservations.Free.Value.Should().Be(780m);
    }

    [Fact]
    public async Task Reserve_AccountWithAnotherCurrency_CreatesAnAddressedPositionInThatCurrency()
    {
        var (world, wallet, fundId) = await ArrangeAsync();
        var usdAccount = wallet.Account(world.Usd).Id;

        (await ReserveAsync(fundId, new { WalletId = wallet.Id, AccountId = usdAccount, CurrencyId = world.Eur, Amount = "100" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var position = (await FundAsync(fundId)).Allocations.Single();
        position.AccountId.Should().Be(usdAccount);
        (position.Amount.Value, position.Amount.CurrencyId).Should().Be((100m, world.Eur), "the currency of the reserve needs no account of it (§2)");
    }

    [Fact]
    public async Task Reserve_InvalidNewForms_Return400_AndWriteNothing()
    {
        var (world, wallet, fundId) = await ArrangeAsync();
        var other = await world.CreateWalletAsync("Другой", (world.Usd, 100m));

        (await ReserveAsync(fundId, new { Amount = "10" })).StatusCode.Should().Be(HttpStatusCode.BadRequest, "neither wallet nor account");
        (await ReserveAsync(fundId, new { WalletId = wallet.Id, Amount = "10" })).StatusCode.Should().Be(HttpStatusCode.BadRequest, "no currency");
        (await ReserveAsync(fundId, new { WalletId = wallet.Id, CurrencyId = world.Eur })).StatusCode.Should().Be(HttpStatusCode.BadRequest, "no amount");
        (await ReserveAsync(fundId, new { WalletId = wallet.Id, CurrencyId = Guid.NewGuid(), Amount = "10" }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest, "an unknown currency");
        (await ReserveAsync(fundId, new { WalletId = other.Id, AccountId = wallet.Account(world.Usd).Id, CurrencyId = world.Usd, Amount = "10" }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest, "the account is not of the chosen wallet");

        (await FundAsync(fundId)).Allocations.Should().BeEmpty();
    }

    [Fact]
    public async Task Release_ByAllocationId_ReleasesThatPositionInItsCurrency()
    {
        var (world, wallet, fundId) = await ArrangeAsync();
        var eurAccount = wallet.Account(world.Eur).Id;
        (await ReserveAsync(fundId, new { WalletId = wallet.Id, CurrencyId = world.Eur, Amount = "700" })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await ReserveAsync(fundId, new { AccountId = eurAccount, Amount = "50" })).StatusCode.Should().Be(HttpStatusCode.OK, "the legacy body");
        var general = (await FundAsync(fundId)).Allocations.Single(p => p.AccountId is null);

        (await ReleaseAsync(fundId, new { AllocationId = general.Id, Amount = "200" })).StatusCode.Should().Be(HttpStatusCode.OK);

        var after = await FundAsync(fundId);
        after.Allocations.Single(p => p.Id == general.Id).Amount.Value.Should().Be(500m);
        after.Allocations.Single(p => p.AccountId == eurAccount).Amount.Value.Should().Be(50m, "another position of the same currency is untouched");

        (await ReleaseAsync(fundId, new { AllocationId = general.Id, Amount = "600" })).StatusCode.Should().Be(HttpStatusCode.Conflict, "more than the position");
        (await ReleaseAsync(fundId, new { AllocationId = Guid.NewGuid(), Amount = "1" })).StatusCode.Should().Be(HttpStatusCode.Conflict, "not a position of this fund");
        (await ReleaseAsync(fundId, new { AllocationId = general.Id })).StatusCode.Should().Be(HttpStatusCode.BadRequest, "no amount");
        (await ReleaseAsync(fundId, new { Amount = "1" })).StatusCode.Should().Be(HttpStatusCode.BadRequest, "neither position nor account");

        (await ReleaseAsync(fundId, new { AccountId = eurAccount, Amount = "50" })).StatusCode.Should().Be(HttpStatusCode.OK, "the legacy body");
        (await FundAsync(fundId)).Allocations.Select(p => p.Id).Should().Equal(general.Id);
    }
}
