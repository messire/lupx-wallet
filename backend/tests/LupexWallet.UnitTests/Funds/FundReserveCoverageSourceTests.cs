using FluentAssertions;
using LupexWallet.Funds.Application;
using LupexWallet.Funds.Domain;
using LupexWallet.Funds.Infrastructure;
using LupexWallet.Operations.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using NSubstitute;
using Xunit;

namespace LupexWallet.UnitTests.Funds;

/// <summary>
/// #174 R3 + #158: the single reserve coverage read port answers Reporting and Operations from the single coverage calculator
/// (ADR-0032 §3) over one positions query; with addressed reserves in the account currency the answers are the former ones.
/// </summary>
public sealed class FundReserveCoverageSourceTests
{
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly CurrencyId Eur = new(Guid.NewGuid());
    private static readonly WalletId Wallet = new(Guid.NewGuid());
    private static readonly AccountId A = new(Guid.NewGuid());
    private static readonly AccountId B = new(Guid.NewGuid());
    private static readonly AccountId C = new(Guid.NewGuid());

    private readonly IFundRepository _repository = Substitute.For<IFundRepository>();

    private static readonly WalletAccountsTotalInfo WalletInfo = new(Wallet, Usd, true, true, false,
    [
        new AccountTotalInfo(A, Usd, 500m, false),
        new AccountTotalInfo(B, Usd, 100m, false),
        new AccountTotalInfo(C, Eur, 0m, false),
    ]);

    private FundReserveCoverageSource Source() =>
        new(FundsTestDoubles.Coverage(_repository, FundsTestDoubles.WalletsWithAccounts((Wallet, Usd, WalletInfo.Accounts.ToArray())), FundsTestDoubles.Rates((Eur, Usd, 1.1m))));


    [Fact]
    public async Task GetReservedByAccount_AddressedInTheAccountCurrency_AreTheSumsPerAccount()
    {
        _repository.ReturnsReserved(new AccountReservation(Wallet, A, Usd, 70m), new AccountReservation(Wallet, A, Usd, 30m), new AccountReservation(Wallet, B, Usd, 30.5m));

        var result = await Source().GetReservedByAccountAsync([WalletInfo], CancellationToken.None);

        result.Should().BeEquivalentTo(new[]
        {
            new AccountReservation(Wallet, A, Usd, 100m),
            new AccountReservation(Wallet, B, Usd, 30.5m),
        });
        await _repository.Received(1).ListActivePositionsAsync(null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GetReservedByAccount_NoPositions_IsEmpty_WithoutReadingRates()
    {
        _repository.ReturnsReserved();

        var result = await Source().GetReservedByAccountAsync([WalletInfo], CancellationToken.None);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task GetFree_IsTheCoverage_ForTheGivenBalances()
    {
        _repository.ReturnsReserved(new AccountReservation(Wallet, A, Usd, 200m), new AccountReservation(Wallet, B, Usd, 150m));

        var free = await Source().GetFreeAsync(
            Wallet,
            [new ReserveCoverageAccount(A, Usd, 500m, true), new ReserveCoverageAccount(B, Usd, 100m, true), new ReserveCoverageAccount(C, Eur, 0m, true)],
            CancellationToken.None);

        free.Free.Should().BeEquivalentTo(new Dictionary<AccountId, decimal> { [A] = 300m, [B] = -50m, [C] = 0m });
        free.Unproven.Should().BeEmpty();
        await _repository.Received(1).ListActivePositionsAsync(Wallet, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GetFree_GeneralPositionWithoutARate_LeavesTheAccountUnproven()
    {
        // A general EUR position, no rate EUR→USD: the USD accounts may be needed to cover it — their free part is unproven.
        _repository.ListActivePositionsAsync(Arg.Any<WalletId?>(), Arg.Any<CancellationToken>())
            .Returns([new ReservePosition(Guid.NewGuid(), FundId.New(), Wallet, null, Eur, 100m)]);
        var source = new FundReserveCoverageSource(FundsTestDoubles.Coverage(
            _repository, FundsTestDoubles.WalletsWithAccounts((Wallet, Usd, WalletInfo.Accounts.ToArray())), FundsTestDoubles.NoRates()));

        var free = await source.GetFreeAsync(Wallet, [new ReserveCoverageAccount(A, Usd, 500m, true)], CancellationToken.None);

        free.Unproven.Should().Contain(A);
    }

    [Fact]
    public async Task GetFree_AnAddressedPositionWithoutARate_TheOtherAccountsAreNotProvenFree_AndTheSpillTakesNothing()
    {
        // Codex P2 on #183: USD 100 (primary), EUR 100, D (USD, 0); an addressed GBP 50 on the USD account without a GBP rate and
        // a general 100 USD. The general one is covered by EUR (the USD free part is unknown), so no account is free to spill.
        var gbp = new CurrencyId(Guid.NewGuid());
        var usdAccount = new AccountId(Guid.NewGuid());
        var eurAccount = new AccountId(Guid.NewGuid());
        var d = new AccountId(Guid.NewGuid());
        _repository.ListActivePositionsAsync(Arg.Any<WalletId?>(), Arg.Any<CancellationToken>()).Returns(
        [
            new ReservePosition(Guid.NewGuid(), FundId.New(), Wallet, usdAccount, gbp, 50m),
            new ReservePosition(Guid.NewGuid(), FundId.New(), Wallet, null, Usd, 100m),
        ]);
        var accounts = new[]
        {
            new AccountTotalInfo(usdAccount, Usd, 100m, false),
            new AccountTotalInfo(eurAccount, Eur, 100m, false),
            new AccountTotalInfo(d, Usd, 0m, false),
        };
        var rates = FundsTestDoubles.Rates((Eur, Usd, 1m));
        var source = new FundReserveCoverageSource(FundsTestDoubles.Coverage(_repository, FundsTestDoubles.WalletsWithAccounts((Wallet, Usd, accounts)), rates));

        var free = await source.GetFreeAsync(
            Wallet, accounts.Select(a => new ReserveCoverageAccount(a.AccountId, a.CurrencyId, a.CurrentBalance, true)).ToList(), CancellationToken.None);

        free.Free[eurAccount].Should().Be(0m, "the EUR balance covers the general reserve");
        free.Unproven.Should().Contain(usdAccount).And.NotContain(eurAccount);

        var plan = await new ExpenseSplitPlanner(source, rates).ComputeAsync(
            [
                FundsTestDoubles.AccountInfo(d, Wallet, Usd, 0m),
                FundsTestDoubles.AccountInfo(usdAccount, Wallet, Usd, 100m),
                FundsTestDoubles.AccountInfo(eurAccount, Wallet, Eur, 100m),
            ],
            d, Usd, 50m, null, new Dictionary<AccountId, decimal>(), CancellationToken.None);

        plan.Split.Parts.Should().BeEmpty("neither the unproven USD account nor the fully reserved EUR account spills");
        plan.Split.Uncovered.Should().Be(50m);
    }

    // ---- #160 ----

    private static FundReserveView View(FundId fund, params FundReservePosition[] positions) =>
        new(fund, "Фонд", Eur, 1000m, 1000m, null, DateTimeOffset.UnixEpoch, []) { Positions = positions };

    [Fact]
    public async Task GetReservedByAccount_OverTheGivenFunds_NoPositionsQuery_WholeWalletPositionCovered()
    {
        var fund = FundId.New();

        var result = await Source().GetReservedByAccountAsync(
            [WalletInfo], [View(fund, new FundReservePosition(Guid.NewGuid(), Wallet, null, Usd, 550m))], CancellationToken.None);

        result.Sum(r => r.Reserved).Should().Be(550m, "the whole-wallet position over the free parts of the USD accounts");
        result.Should().OnlyContain(r => r.Reserved <= (r.AccountId == A ? 500m : 100m) && r.MissingRates.Count == 0);
        await _repository.DidNotReceive().ListActivePositionsAsync(Arg.Any<WalletId?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GetReservedByAccount_AMissingRate_IsCarriedOnceOnThePrimaryAccount_WithThePairAndTheAmount()
    {
        var gbp = new CurrencyId(Guid.NewGuid());
        var fund = FundId.New();

        var result = await Source().GetReservedByAccountAsync(
            [WalletInfo], [View(fund, new FundReservePosition(Guid.NewGuid(), Wallet, null, gbp, 50m))], CancellationToken.None);

        var carrier = result.Where(r => r.MissingRates.Count > 0).Should().ContainSingle().Subject;
        carrier.AccountId.Should().Be(A, "the primary account (the active account in the wallet currency)");
        carrier.MissingRates.Should().OnlyContain(m => m.FromCurrencyId == gbp && m.Amount > 0m)
            .And.Contain(m => m.ToCurrencyId == Usd, "the pair to the wallet currency");
        result.Sum(r => r.Reserved).Should().Be(0m, "the unvalued part is named, not valued");
    }
}
