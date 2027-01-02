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
}
