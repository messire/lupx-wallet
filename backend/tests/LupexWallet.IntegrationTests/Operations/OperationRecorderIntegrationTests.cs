using System.Net.Http.Json;
using FluentAssertions;
using LupexWallet.BuildingBlocks.Infrastructure;
using LupexWallet.IntegrationTests.Infrastructure;
using LupexWallet.IntegrationTests.MultiCurrency;
using LupexWallet.Operations.Application;
using LupexWallet.Operations.Domain;
using LupexWallet.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static LupexWallet.IntegrationTests.MultiCurrency.MultiCurrencyWorld;

namespace LupexWallet.IntegrationTests.Operations;

/// <summary>
/// IOperationRecorder.RecordAsync(OperationRecordRequest) as registered in the Host (ADR-0013 §3; ADR-0012 М9, М17,
/// К1, К9), called directly the way Debts and Planning call it: the operation lands on the account of the requested
/// currency (created when missing), the spill is computed by the server or taken from the explicit parts, the result
/// carries account C and the parts as stored, and the effect matches GET /operations/{id} and the account balances.
/// </summary>
public sealed class OperationRecorderIntegrationTests(ApiTestFixture fixture) : IntegrationTestBase(fixture)
{
    private async Task<RecordedOperation> RecordAsync(OperationRecordRequest request)
    {
        await using var scope = Fixture.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<IAuditActorAccessor>().SetSystemActor("OperationRecorderTest");
        return await scope.ServiceProvider.GetRequiredService<IOperationRecorder>().RecordAsync(request, CancellationToken.None);
    }

    [Fact]
    public async Task Record_InACurrencyWithoutAnAccount_CreatesItAndSpillsLikePostOperations()
    {
        await AuthenticateAsync();
        var world = await MultiCurrencyWorld.CreateAsync(Client, Fixture);
        var wallet = await world.CreateWalletAsync("Банк", (world.Eur, 100m), (world.Usd, 10m));

        var recorded = await RecordAsync(new OperationRecordRequest(
            new WalletId(wallet.Id), new OperationTypeId(world.ExpenseTypeId), new CurrencyId(world.Gbp), 40m, Today, Parts: null));

        var after = await world.GetWalletAsync(wallet.Id);
        var gbp = after.Account(world.Gbp);
        recorded.AccountId.Should().Be(new AccountId(gbp.Id));
        recorded.CurrencyId.Should().Be(new CurrencyId(world.Gbp));
        recorded.WalletId.Should().Be(new WalletId(wallet.Id));
        recorded.Amount.Should().Be(40m);
        recorded.Parts.Should().ContainSingle("100 EUR (=80 GBP) are enough, the 10 USD are not touched").Which.Should().Match<OperationPartFact>(p =>
            p.AccountId == new AccountId(wallet.Account(world.Eur).Id) && p.Amount == -50m && p.CoveredAmount == 40m && p.Rate == 1.25m && !p.IsManualRate);

        var operation = await Client.GetFromJsonAsync<McOperation>($"/api/v1/operations/{recorded.OperationId.Value}");
        operation!.AccountId.Should().Be(gbp.Id);
        after.Balance(world.Eur).Should().Be(50m);
        gbp.CurrentBalance.Value.Should().Be(0m);
        after.Balance(world.Usd).Should().Be(10m);
        await Fixture.AssertWalletInvariantAsync(wallet.Id);
    }

    [Fact]
    public async Task Record_WithExplicitParts_StoresThemWithTheManualRate()
    {
        await AuthenticateAsync();
        var world = await MultiCurrencyWorld.CreateAsync(Client, Fixture);
        var wallet = await world.CreateWalletAsync("Банк", (world.Eur, 0m), (world.Usd, 100m));
        var usd = new AccountId(wallet.Account(world.Usd).Id);

        var recorded = await RecordAsync(new OperationRecordRequest(
            new WalletId(wallet.Id), new OperationTypeId(world.ExpenseTypeId), new CurrencyId(world.Eur), 50m, Today,
            [new OperationPartInput(usd, 66m, 50m)]));

        recorded.Parts.Should().ContainSingle().Which.Should().Match<OperationPartFact>(p =>
            p.AccountId == usd && p.Amount == -66m && p.CoveredAmount == 50m && p.Rate == 1.32m && p.IsManualRate);
        var after = await world.GetWalletAsync(wallet.Id);
        after.Balance(world.Eur).Should().Be(0m);
        after.Balance(world.Usd).Should().Be(34m);
    }

    [Fact]
    public async Task Record_WithoutCurrency_UsesTheSingleAccount_AndRefusesAWalletWithSeveral()
    {
        await AuthenticateAsync();
        var world = await MultiCurrencyWorld.CreateAsync(Client, Fixture);
        var single = await world.CreateWalletAsync("Один счёт", (world.Usd, 100m));
        var several = await world.CreateWalletAsync("Два счёта", (world.Eur, 100m), (world.Usd, 100m));

        var recorded = await RecordAsync(new OperationRecordRequest(
            new WalletId(single.Id), new OperationTypeId(world.ExpenseTypeId), CurrencyId: null, 30m, Today, Parts: null));
        var refused = () => RecordAsync(new OperationRecordRequest(
            new WalletId(several.Id), new OperationTypeId(world.ExpenseTypeId), CurrencyId: null, 30m, Today, Parts: null));

        recorded.AccountId.Should().Be(new AccountId(single.Id));
        recorded.CurrencyId.Should().Be(new CurrencyId(world.Usd));
        recorded.Parts.Should().BeEmpty();
        await refused.Should().ThrowAsync<CurrencyRequiredException>();
        (await world.GetWalletAsync(several.Id)).Accounts.Select(a => a.CurrentBalance.Value).Should().Equal(100m, 100m);
    }
}
