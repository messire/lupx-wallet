using FluentAssertions;
using LupexWallet.Funds.Application;
using LupexWallet.Funds.Domain;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using NSubstitute;
using Xunit;

namespace LupexWallet.UnitTests.Funds;

/// <summary>
/// ADR-0032 §3 (#158; before — ADR-0010 §4, B7, ADR-0012 М3): a reserve must not create or increase a deficit on any level,
/// over the single coverage of addressed and general positions, at one set of rates; a missing rate refuses the increase.
/// </summary>
public sealed class ReservationPolicyTests
{
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly CurrencyId Eur = new(Guid.NewGuid());
    private static readonly WalletId Wallet = new(Guid.NewGuid());
    private static readonly AccountId UsdAccount = AccountId.OfMigratedWallet(Wallet);
    private static readonly AccountId EurAccount = AccountId.New();

    private static Fund CreateFund() => Fund.Create(FundId.New(), "Фонд", 1000m, Usd, null, null, null);

    private static AccountBalanceInfo Account(
        AccountId id, CurrencyId currency, decimal balance, bool archived = false, bool walletArchived = false) =>
        new(id, Wallet, currency, new Money(0m, currency), new Money(balance, currency), new DateOnly(2026, 1, 1), archived, walletArchived);

    /// <summary>
    /// The policy over one wallet (USD primary account with <paramref name="usd"/>, EUR account with <paramref name="eur"/>),
    /// the given positions and EUR→USD <paramref name="rate"/> (null — no rate).
    /// </summary>
    private static ReservationPolicy Policy(
        decimal usd, decimal eur, IReadOnlyList<ReservePosition> positions, decimal? rate = 1.10m,
        bool usdArchived = false, bool eurArchived = false, bool walletArchived = false)
    {
        var repository = Substitute.For<IFundRepository>();
        repository.ListActivePositionsAsync(Arg.Any<WalletId?>(), Arg.Any<CancellationToken>()).Returns(positions);
        var source = Substitute.For<IWalletTotalsSource>();
        source.GetAllWithAccountsAsync(Arg.Any<CancellationToken>()).Returns(
        [
            new WalletAccountsTotalInfo(Wallet, Usd, true, true, walletArchived,
            [
                new AccountTotalInfo(UsdAccount, Usd, usd, usdArchived),
                new AccountTotalInfo(EurAccount, Eur, eur, eurArchived),
            ]),
        ]);
        var rates = rate is { } r ? FundsTestDoubles.Rates((Eur, Usd, r)) : FundsTestDoubles.NoRates();
        return new ReservationPolicy(FundsTestDoubles.Coverage(repository, source, rates), source);
    }

    private static ReservePosition Addressed(AccountId account, CurrencyId currency, decimal amount) =>
        new(Guid.NewGuid(), FundId.New(), Wallet, account, currency, amount);

    private static ReservePosition General(CurrencyId currency, decimal amount) =>
        new(Guid.NewGuid(), FundId.New(), Wallet, null, currency, amount);

    private static ReserveTarget On(AccountId account, CurrencyId currency) => new(Wallet, account, currency);

    private static ReserveTarget WholeWallet(CurrencyId currency) => new(Wallet, null, currency);

    [Fact]
    public async Task Reserve_WithinFreeFunds_CreatesAllocation()
    {
        var fund = CreateFund();

        await Policy(500m, 0m, [Addressed(UsdAccount, Usd, 200m)]).ReserveAsync(fund, On(UsdAccount, Usd), 300m, CancellationToken.None);

        fund.AllocatedOn(Wallet).Should().Be(300m, "exactly the free amount can be reserved");
    }

    [Fact]
    public async Task Reserve_FromAnAccountInAnotherCurrency_IsAllowed_InTheAccountCurrency()
    {
        // ADR-0012 М3: a reserve in a USD fund from the EUR account of the wallet; the free funds are those of the EUR account.
        var fund = CreateFund();

        await Policy(0m, 100m, [Addressed(EurAccount, Eur, 50m)]).ReserveAsync(fund, On(EurAccount, Eur), 50m, CancellationToken.None);

        var allocation = fund.Allocations.Single();
        allocation.AccountId.Should().Be(EurAccount);
        allocation.CurrencyId.Should().Be(Eur);
        allocation.Amount.Should().Be(50m);
    }

    [Fact]
    public async Task Reserve_MoreThanFreeFunds_Throws()
    {
        var fund = CreateFund();

        var act = () => Policy(500m, 0m, [Addressed(UsdAccount, Usd, 200m)]).ReserveAsync(fund, On(UsdAccount, Usd), 300.0001m, CancellationToken.None);

        (await act.Should().ThrowAsync<FundInsufficientFreeFundsException>()).Which.Free.Should().Be(300m);
        fund.AllocatedOn(Wallet).Should().Be(0m);
    }

    [Fact]
    public async Task Reserve_FreeFundsAreThoseOfTheAccount_NotOfTheWholeWallet()
    {
        var fund = CreateFund();

        var act = () => Policy(1000m, 10m, []).ReserveAsync(fund, On(EurAccount, Eur), 11m, CancellationToken.None);

        (await act.Should().ThrowAsync<FundInsufficientFreeFundsException>()).Which.Free.Should().Be(10m);
    }

    [Fact]
    public async Task Reserve_BalanceBelowReserves_ReportsZeroFree()
    {
        var fund = CreateFund();

        var act = () => Policy(100m, 0m, [Addressed(UsdAccount, Usd, 150m)]).ReserveAsync(fund, On(UsdAccount, Usd), 1m, CancellationToken.None);

        (await act.Should().ThrowAsync<FundInsufficientFreeFundsException>()).Which.Free.Should().Be(0m);
    }

    [Fact]
    public async Task Reserve_ArchivedWallet_Throws()
    {
        var act = () => Policy(500m, 0m, [], walletArchived: true).ReserveAsync(CreateFund(), On(UsdAccount, Usd), 1m, CancellationToken.None);

        await act.Should().ThrowAsync<FundWalletArchivedException>();
    }

    [Fact]
    public async Task Reserve_ArchivedAccount_Throws()
    {
        var act = () => Policy(0m, 500m, [], eurArchived: true).ReserveAsync(CreateFund(), On(EurAccount, Eur), 1m, CancellationToken.None);

        await act.Should().ThrowAsync<FundAccountArchivedException>();
    }

    [Fact]
    public async Task Reserve_NonPositiveAmount_IsAValidationErrorEvenWithoutFreeFunds()
    {
        var act = () => Policy(-10m, 0m, []).ReserveAsync(CreateFund(), On(UsdAccount, Usd), -1m, CancellationToken.None);

        await act.Should().ThrowAsync<FundAmountMustBePositiveException>();
    }

    // ---- ADR-0032 §3 (#158): one coverage for addressed and general positions ----

    [Fact]
    public async Task Reserve_AddressedInAnotherCurrency_ValuedAtTheRate()
    {
        // 1000 USD: 300 EUR at 1.10 = 330 USD fit; 700 EUR = 770 USD do not (ADR-0032 §5, example 1).
        var fund = CreateFund();
        await Policy(1000m, 0m, []).ReserveAsync(fund, On(UsdAccount, Eur), 300m, CancellationToken.None);
        fund.Allocations.Single().CurrencyId.Should().Be(Eur);

        var act = () => Policy(1000m, 0m, [Addressed(UsdAccount, Eur, 300m)]).ReserveAsync(CreateFund(), On(UsdAccount, Eur), 700m, CancellationToken.None);
        (await act.Should().ThrowAsync<FundInsufficientFreeFundsException>()).Which.Free.Should().Be(609.09m, "670 USD free, in the position currency (EUR), rounded down");
    }

    [Fact]
    public async Task Reserve_General_UsesTheWholeWallet()
    {
        // 1000 USD + 500 EUR, general 700 EUR at 1.10: 500 EUR from the EUR account + 220 USD (ADR-0032 §5, example 2).
        var fund = CreateFund();

        await Policy(1000m, 500m, []).ReserveAsync(fund, WholeWallet(Eur), 700m, CancellationToken.None);

        var position = fund.Allocations.Single();
        position.AccountId.Should().BeNull();
        position.Amount.Should().Be(700m);
    }

    [Fact]
    public async Task Reserve_General_AboveTheWholeWallet_Throws_WithTheWalletFreePart()
    {
        // 1000 USD + 500 EUR = 909.09 EUR + 500 EUR at 1.10 (the USD part rounded down).
        var act = () => Policy(1000m, 500m, []).ReserveAsync(CreateFund(), WholeWallet(Eur), 1500m, CancellationToken.None);

        (await act.Should().ThrowAsync<FundInsufficientFreeFundsException>()).Which.Free.Should().Be(1409.09m);
    }

    [Fact]
    public async Task Reserve_AddressedMayMoveAGeneralPosition_WhenTheWalletStillCoversIt()
    {
        // General 400 EUR covered by the EUR account; an addressed 300 EUR on it pushes 300 EUR of the general one to USD (330 USD).
        var fund = CreateFund();

        await Policy(1000m, 500m, [General(Eur, 400m)]).ReserveAsync(fund, On(EurAccount, Eur), 300m, CancellationToken.None);

        fund.Allocations.Single().Amount.Should().Be(300m);
    }

    [Fact]
    public async Task Reserve_AddressedThatWouldUncoverAGeneralPosition_Throws()
    {
        // 100 USD + 500 EUR, general 550 EUR: 500 EUR + 55 USD. An addressed 100 EUR on the EUR account leaves 90.91 EUR of
        // the general one without cover — a wallet-level deficit is refused (ADR-0032 §3: no deficit on any level).
        var policy = Policy(100m, 500m, [General(Eur, 550m)]);

        var act = () => policy.ReserveAsync(CreateFund(), On(EurAccount, Eur), 100m, CancellationToken.None);

        (await act.Should().ThrowAsync<FundInsufficientFreeFundsException>()).Which.Free.Should().Be(40.90m, "45 USD = 40.90 EUR still free in the wallet");
    }

    [Fact]
    public async Task Reserve_GeneralThatWouldTakeTheFreePartOfAnAddressedDeficit_IsRefused()
    {
        // The EUR account is already short (addressed 600 EUR on 500 EUR): a general EUR reserve may not use it, and USD is empty.
        var act = () => Policy(0m, 500m, [Addressed(EurAccount, Eur, 600m)]).ReserveAsync(CreateFund(), WholeWallet(Eur), 1m, CancellationToken.None);

        (await act.Should().ThrowAsync<FundInsufficientFreeFundsException>()).Which.Free.Should().Be(0m);
    }

    [Fact]
    public async Task Reserve_WithoutANeededRate_IsRefused_NotTakenAsZero()
    {
        var act = () => Policy(1000m, 0m, [], rate: null).ReserveAsync(CreateFund(), On(UsdAccount, Eur), 1m, CancellationToken.None);

        (await act.Should().ThrowAsync<FundReserveRateMissingException>()).Which.Pairs.Should().ContainSingle()
            .Which.Should().Be((Eur.Value, Usd.Value, 1m));
    }

    [Fact]
    public async Task Reserve_InTheAccountCurrency_NeedsNoRate()
    {
        var fund = CreateFund();

        await Policy(100m, 0m, [], rate: null).ReserveAsync(fund, On(UsdAccount, Usd), 100m, CancellationToken.None);

        fund.AllocatedOn(Wallet).Should().Be(100m);
    }

    [Fact]
    public async Task Reserve_IncreasesTheSamePosition_CountingItOnce()
    {
        // The fund already has 300 USD on the account (900 of 1000 reserved); +100 fits exactly, the existing position is not doubled.
        var fund = CreateFund();
        var existing = fund.Reserve(Wallet, UsdAccount, Usd, 300m);
        var positions = new[] { existing.ToPosition(fund.Id), Addressed(UsdAccount, Usd, 600m) };

        await Policy(1000m, 0m, positions).ReserveAsync(fund, On(UsdAccount, Usd), 100m, CancellationToken.None);

        fund.Allocations.Single().Amount.Should().Be(400m);
    }

    // ---- FundAccountResolver (ADR-0013 §10) ----

    private static FundAccountResolver Resolver(params AccountBalanceInfo[] accounts)
    {
        var gateway = Substitute.For<IWalletBalanceGateway>();
        gateway.GetAccountsAsync(Arg.Any<WalletId>(), Arg.Any<CancellationToken>()).Returns(ci =>
            (IReadOnlyList<AccountBalanceInfo>)accounts.Where(a => a.WalletId == ci.Arg<WalletId>()).ToList());
        gateway.GetAccountAsync(Arg.Any<AccountId>(), Arg.Any<CancellationToken>()).Returns(ci =>
            accounts.FirstOrDefault(a => a.Id == ci.Arg<AccountId>()));
        return new FundAccountResolver(gateway);
    }

    [Fact]
    public async Task Resolve_ByAccount_ReturnsIt()
    {
        var account = await Resolver(Account(UsdAccount, Usd, 1m), Account(EurAccount, Eur, 1m))
            .ResolveAsync(EurAccount, CancellationToken.None);

        account.Id.Should().Be(EurAccount);
    }

    [Fact]
    public async Task Resolve_UnknownAccount_Throws()
    {
        var resolver = Resolver(Account(UsdAccount, Usd, 1m));

        await resolver.Invoking(r => r.ResolveAsync(new AccountId(Guid.NewGuid()), CancellationToken.None))
            .Should().ThrowAsync<FundAccountNotFoundException>();
    }
}

internal static class ReservePositionTestExtensions
{
    public static ReservePosition ToPosition(this FundAllocation allocation, FundId fundId) =>
        new(allocation.Id, fundId, allocation.WalletId, allocation.AccountId, allocation.CurrencyId, allocation.Amount);
}
