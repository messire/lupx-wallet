using FluentAssertions;
using LupexWallet.Debts.Application;
using LupexWallet.Funds.Application;
using LupexWallet.Funds.Domain;
using LupexWallet.Operations.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using NSubstitute;
using LupexWallet.UnitTests.Debts;
using Xunit;

namespace LupexWallet.UnitTests.Funds;

/// <summary>
/// Stage 2 views (ADR-0012 М3, М8, open questions 9 A, 11): reserves are kept in the account currency and converted
/// into the fund currency at the current rate when read; progress, "reached" and the deficit follow the converted
/// amounts; an amount without a rate is left out and its currency reported, never taken 1:1. Wallet summaries list the
/// accounts and convert the totals into the wallet's display currency.
/// </summary>
public sealed class FundMultiCurrencyViewTests
{
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly CurrencyId Eur = new(Guid.NewGuid());
    private static readonly CurrencyId Gbp = new(Guid.NewGuid());
    private static readonly WalletId Wallet = new(Guid.NewGuid());
    private static readonly AccountId UsdAccount = Wallet.Account();
    private static readonly AccountId EurAccount = AccountId.New();
    private static readonly AccountId GbpAccount = AccountId.New();

    private static Fund UsdFund(decimal target = 1000m) => Fund.Create(FundId.New(), "Отпуск", target, Usd, null, null, null);

    private static IWalletTotalsSource Accounts(decimal usd = 1000m, decimal eur = 1000m, decimal gbp = 1000m) =>
        FundsTestDoubles.WalletsWithAccounts((Wallet, Usd,
        [
            new AccountTotalInfo(UsdAccount, Usd, usd, false),
            new AccountTotalInfo(EurAccount, Eur, eur, false),
            new AccountTotalInfo(GbpAccount, Gbp, gbp, false),
        ]));

    private static FundViewBuilder Builder(
        IFundRepository repository, IWalletTotalsSource wallets, IOperationFactsLookup? facts = null) =>
        new(FundsTestDoubles.Coverage(repository, wallets, FundsTestDoubles.Rates((Eur, Usd, 1.1m))),
            wallets,
            new PaymentFactsReader(facts ?? Substitute.For<IOperationFactsLookup>(), TestBusinessDate.Utc),
            FundsTestDoubles.Rates((Eur, Usd, 1.1m)), TestBusinessDate.Utc);

    private static IFundRepository Reserved(params AccountReservation[] reservations)
    {
        var repository = Substitute.For<IFundRepository>();
        repository.ReturnsReserved(reservations);
        return repository;
    }

    [Fact]
    public async Task ReserveFromAnAccountInAnotherCurrency_CountsAtTheCurrentRate()
    {
        var fund = UsdFund();
        fund.Reserve(Wallet, Usd, 100m);
        fund.Reserve(Wallet, EurAccount, Eur, 200m);
        var repository = Reserved(
            new AccountReservation(Wallet, UsdAccount, Usd, 100m), new AccountReservation(Wallet, EurAccount, Eur, 200m));

        var dto = await Builder(repository, Accounts()).BuildAsync(fund, CancellationToken.None);

        dto.ReservedAmount.Should().Be(320m, "100 USD + 200 EUR × 1.1");
        dto.Progress.Should().Be(0.32m);
        dto.ToReserveAmount.Should().Be(680m);
        dto.RatesAsOfDate.Should().Be(FundsTestDoubles.RatesDate);
        dto.MissingRateCurrencyIds.Should().BeEmpty();
        var eur = dto.Allocations.Single(a => a.AccountId == EurAccount.Value);
        eur.CurrencyId.Should().Be(Eur.Value);
        eur.Amount.Should().Be(200m);
        eur.ConvertedAmount.Should().Be(220m);
        eur.WalletId.Should().Be(Wallet.Value);
    }

    [Fact]
    public async Task ReserveWithoutARate_IsLeftOutAndReported()
    {
        var fund = UsdFund();
        fund.Reserve(Wallet, GbpAccount, Gbp, 50m);
        var repository = Reserved(new AccountReservation(Wallet, GbpAccount, Gbp, 50m));

        var dto = await Builder(repository, Accounts()).BuildAsync(fund, CancellationToken.None);

        dto.ReservedAmount.Should().Be(0m);
        dto.MissingRateCurrencyIds.Should().Equal(Gbp.Value);
        dto.Allocations.Single().ConvertedAmount.Should().BeNull();
        dto.Allocations.Single().Amount.Should().Be(50m);
    }

    [Fact]
    public async Task DeficitIsPerAccount_InTheAccountCurrency_ConvertedIntoTheFundDeficit()
    {
        var fund = UsdFund();
        fund.Reserve(Wallet, EurAccount, Eur, 80m);
        // The EUR account holds 50 now (an expense after the reserve): 30 EUR of the reserve is not covered.
        var repository = Substitute.For<IFundRepository>();
        repository.ReturnsPositions([fund]);

        var dto = await Builder(repository, Accounts(eur: 50m)).BuildAsync(fund, CancellationToken.None);

        dto.Allocations.Single().DeficitAmount.Should().Be(30m);
        dto.DeficitAmount.Should().Be(33m);
    }

    [Fact]
    public async Task SpendingInAnotherCurrency_MakesTheFundReachedByTheRate()
    {
        var fund = UsdFund(target: 550m);
        var operationId = OperationId.New();
        fund.RecordSpending(operationId, Wallet, EurAccount, new Money(500m, Eur), null, 550m, new DateOnly(2026, 11, 1), 0m);
        var facts = Substitute.For<IOperationFactsLookup>();
        facts.GetByIdsAsync(Arg.Any<IReadOnlyCollection<OperationId>>(), Arg.Any<CancellationToken>()).Returns(
        [
            TransactionFacts.Expense(operationId, Wallet, EurAccount, Eur, 500m, new DateOnly(2026, 11, 1)),
        ]);

        var dto = await Builder(Reserved(), Accounts(), facts).BuildAsync(fund, CancellationToken.None);

        dto.SpentAmount.Should().Be(550m);
        dto.IsReached.Should().BeTrue();
        dto.Spendings.Single().ConvertedAmount.Should().Be(550m);
        dto.Spendings.Single().IsCounted.Should().BeTrue();
    }

    [Fact]
    public async Task SpendingWithAManualRate_KeepsItsRate_WhileTheOperationCurrencyIsUnchanged()
    {
        var fund = UsdFund();
        var operationId = OperationId.New();
        fund.RecordSpending(operationId, Wallet, EurAccount, new Money(100m, Eur), 1.5m, 150m, new DateOnly(2026, 11, 1), 0m);
        var facts = Substitute.For<IOperationFactsLookup>();
        facts.GetByIdsAsync(Arg.Any<IReadOnlyCollection<OperationId>>(), Arg.Any<CancellationToken>()).Returns(
        [
            TransactionFacts.Expense(operationId, Wallet, EurAccount, Eur, 100m, new DateOnly(2026, 11, 1)),
        ]);

        var dto = await Builder(Reserved(), Accounts(), facts).BuildAsync(fund, CancellationToken.None);

        dto.SpentAmount.Should().Be(150m, "the manual rate 1.5, not the current 1.1");
        dto.Spendings.Single().ManualRate.Should().Be(1.5m);
    }

    [Fact]
    public async Task WalletSummary_ListsTheAccounts_AndConvertsTheTotalsIntoTheDisplayCurrency()
    {
        var repository = Reserved(
            new AccountReservation(Wallet, UsdAccount, Usd, 50m), new AccountReservation(Wallet, EurAccount, Eur, 20m));

        var summary = (await Builder(repository, Accounts(usd: 100m, eur: 200m, gbp: 10m))
            .BuildWalletSummariesAsync(CancellationToken.None)).Single();

        summary.CurrencyId.Should().Be(Usd.Value);
        summary.BalanceAmount.Should().Be(320m, "100 USD + 200 EUR × 1.1; GBP has no rate");
        summary.ReservedAmount.Should().Be(72m);
        summary.FreeAmount.Should().Be(248m);
        summary.DeficitAmount.Should().Be(0m);
        summary.ExcludedAccountIds.Should().Equal(GbpAccount.Value);
        summary.RatesAsOfDate.Should().Be(FundsTestDoubles.RatesDate);
        summary.Accounts.Should().BeEquivalentTo(new[]
        {
            new AccountReservationDto(UsdAccount.Value, Usd.Value, false, 100m, 50m, 50m, 0m),
            new AccountReservationDto(EurAccount.Value, Eur.Value, false, 200m, 20m, 180m, 0m),
            new AccountReservationDto(GbpAccount.Value, Gbp.Value, false, 10m, 0m, 10m, 0m),
        });
    }

    [Fact]
    public async Task WalletSummary_DeficitIsSummedPerAccount_SurplusOnAnotherAccountDoesNotCoverIt()
    {
        var repository = Reserved(new AccountReservation(Wallet, UsdAccount, Usd, 100m));

        var summary = (await Builder(repository, Accounts(usd: 0m, eur: 120m, gbp: 0m))
            .BuildWalletSummariesAsync(CancellationToken.None)).Single();

        summary.BalanceAmount.Should().Be(132m, "0 USD + 120 EUR × 1.1");
        summary.FreeAmount.Should().Be(32m);
        summary.DeficitAmount.Should().Be(100m, "the USD reserve is uncovered; EUR money is on another account");
    }

    [Fact]
    public async Task ReleaseLinked_SeveralAccounts_ReleasesEachUpToItsAllocation()
    {
        var loanId = Guid.NewGuid();
        var fund = Fund.Create(FundId.New(), "Кредит", 1000m, Usd, null, null, loanId);
        fund.Reserve(Wallet, Usd, 40m);
        fund.Reserve(Wallet, EurAccount, Eur, 30m);
        var repository = Substitute.For<IFundRepository>();
        repository.GetActiveLinkedAsync(null, loanId, Arg.Any<CancellationToken>()).Returns([fund]);
        var unitOfWork = Substitute.For<IFundsUnitOfWork>();
        var operationId = OperationId.New();
        var context = new PaymentReleaseContext(
            operationId, Wallet, Usd, new DateOnly(2026, 1, 1),
            [
                new PostingFact(UsdAccount, Wallet, Usd, -25m, PostingRole.Main),
                new PostingFact(EurAccount, Wallet, Eur, -45m, PostingRole.Spill, 50m, 0.9m),
            ]);

        var released = await new ReleaseLinkedReserveCommandHandler(repository, unitOfWork, FundsTestDoubles.ReleaseService(repository, unitOfWork))
            .Handle(new ReleaseLinkedReserveCommand(null, loanId, context), CancellationToken.None);

        released.Should().Be(55m, "25 USD + 30 EUR (the EUR allocation)");
        fund.AllocatedOn(UsdAccount).Should().Be(15m);
        fund.AllocatedOn(EurAccount).Should().Be(0m);
        fund.LinkedReleases.Where(r => r.OperationId == operationId && r.AccountId == EurAccount).Sum(r => r.Amount).Should().Be(30m);
        await unitOfWork.Received(1).AcquireWalletLockAsync(Wallet, Arg.Any<CancellationToken>());
    }
}
