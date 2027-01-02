using FluentAssertions;
using LupexWallet.Debts.Application;
using LupexWallet.Funds.Application;
using LupexWallet.Funds.Domain;
using LupexWallet.Operations.Application;
using LupexWallet.SharedKernel;
using LupexWallet.UnitTests.Debts;
using NSubstitute;
using Xunit;

namespace LupexWallet.UnitTests.Funds;

/// <summary>
/// Порт IFundReservesSource (ADR-0017 §7, §8): цель, остаток до цели (как <c>remaining</c> фонда: засчитанные траты по
/// текущему курсу, трата удалённой операции не считается, валюта без курса — не 1:1 и перечислена), связь с кредитом,
/// CreatedAt и ненулевые аллокации по счетам в валюте счёта; порядок — oldest-first.
/// </summary>
public sealed class FundReserveViewBuilderTests
{
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly CurrencyId Eur = new(Guid.NewGuid());
    private static readonly CurrencyId Gbp = new(Guid.NewGuid());
    private static readonly WalletId Wallet = new(Guid.NewGuid());
    private static readonly AccountId UsdAccount = Wallet.Account();
    private static readonly AccountId EurAccount = AccountId.New();
    private static readonly DateOnly Date = new(2026, 11, 1);

    private static FundReserveViewBuilder Builder(IOperationFactsLookup facts) =>
        new(new PaymentFactsReader(facts, TestBusinessDate.Utc), FundsTestDoubles.Rates((Eur, Usd, 1.1m)), TestBusinessDate.Utc);

    private static IOperationFactsLookup Facts(params OperationFact[] facts)
    {
        var lookup = Substitute.For<IOperationFactsLookup>();
        lookup.GetByIdsAsync(Arg.Any<IReadOnlyCollection<OperationId>>(), Arg.Any<CancellationToken>()).Returns(facts);
        return lookup;
    }

    [Fact]
    public async Task View_HasTargetRemainingLoanLinkAndNonZeroAllocationsInTheAccountCurrency()
    {
        var loanId = Guid.NewGuid();
        var fund = Fund.Create(FundId.New(), "Кредит", 1000m, Usd, null, null, loanId);
        fund.Reserve(Wallet, UsdAccount, Usd, 100m);
        fund.Reserve(Wallet, EurAccount, Eur, 200m);
        fund.Release(UsdAccount, 100m);
        var live = OperationId.New();
        var deleted = OperationId.New();
        fund.RecordSpending(live, Wallet, EurAccount, new Money(100m, Eur), null, 110m, Date, 0m);
        fund.RecordSpending(deleted, Wallet, new Money(300m, Usd), Date, 110m);

        var views = await Builder(Facts(
            TransactionFacts.Expense(live, Wallet, EurAccount, Eur, 100m, Date),
            TransactionFacts.Expense(deleted, Wallet, UsdAccount, Usd, 300m, Date, isDeleted: true)))
            .BuildAsync([fund], CancellationToken.None);

        var view = views.Should().ContainSingle().Subject;
        view.FundId.Should().Be(fund.Id);
        view.Name.Should().Be("Кредит");
        view.CurrencyId.Should().Be(Usd);
        view.TargetAmount.Should().Be(1000m);
        view.RemainingToTarget.Should().Be(890m, "1000 − 100 EUR × 1.1; трата удалённой операции не считается");
        view.LinkedLoanId.Should().Be(loanId);
        view.CreatedAt.Should().Be(fund.CreatedAt);
        view.MissingRateCurrencyIds.Should().BeEmpty();
        // #160: only the non-zero positions (the USD one was released to 0), nominal in the position currency.
        var eurPosition = fund.Allocations.Single(a => a.AccountId == EurAccount);
        view.Positions.Should().Equal(new FundReservePosition(eurPosition.Id, Wallet, EurAccount, Eur, 200m));
    }

    [Fact]
    public async Task SpendingWithoutARate_IsNotTakenOneToOne_AndItsCurrencyIsReported()
    {
        var fund = Fund.Create(FundId.New(), "Отпуск", 500m, Usd, null, null, null);
        var spending = OperationId.New();
        var gbpAccount = AccountId.New();
        fund.RecordSpending(spending, Wallet, gbpAccount, new Money(50m, Gbp), null, 60m, Date, 0m);

        var view = (await Builder(Facts(TransactionFacts.Expense(spending, Wallet, gbpAccount, Gbp, 50m, Date)))
            .BuildAsync([fund], CancellationToken.None)).Single();

        view.RemainingToTarget.Should().Be(500m);
        view.MissingRateCurrencyIds.Should().Equal(Gbp);
        view.LinkedLoanId.Should().BeNull();
        view.Positions.Should().BeEmpty();
    }

    [Fact]
    public async Task RemainingIsNeverBelowZero_AndFundsAreOrderedOldestFirst()
    {
        var older = Fund.Create(FundId.New(), "Старый", 100m, Usd, null, null, null);
        await Task.Delay(5);
        var newer = Fund.Create(FundId.New(), "Новый", 100m, Usd, null, null, null);
        var spending = OperationId.New();
        // Записано при курсе 1.0 (95 ≤ 100); сейчас 95 EUR × 1.1 = 104.5 > цели.
        newer.RecordSpending(spending, Wallet, EurAccount, new Money(95m, Eur), null, 95m, Date, 0m);

        var views = await Builder(Facts(TransactionFacts.Expense(spending, Wallet, EurAccount, Eur, 95m, Date)))
            .BuildAsync([newer, older], CancellationToken.None);

        views.Select(v => v.Name).Should().Equal("Старый", "Новый");
        views[1].RemainingToTarget.Should().Be(0m);
    }

    [Fact]
    public async Task NoFunds_ReadsNothing()
    {
        var facts = Substitute.For<IOperationFactsLookup>();

        (await Builder(facts).BuildAsync([], CancellationToken.None)).Should().BeEmpty();
        await facts.DidNotReceiveWithAnyArgs().GetByIdsAsync(default!, default);
    }
}
