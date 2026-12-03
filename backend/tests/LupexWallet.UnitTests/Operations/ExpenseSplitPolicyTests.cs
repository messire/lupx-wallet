using FluentAssertions;
using LupexWallet.ExchangeRates.Application;
using LupexWallet.Operations.Application;
using LupexWallet.Operations.Domain;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using NSubstitute;
using Xunit;
using static LupexWallet.UnitTests.Operations.AccountTestSupport;

namespace LupexWallet.UnitTests.Operations;

/// <summary>
/// ExpenseSplitPolicy и ExpenseSplitPlanner (ADR-0012 §2, М6, М10, М11; вопросы 6–7, К2 = Б, К3 = А; ADR-0013 §5):
/// сначала положительный остаток счёта валюты операции C, затем другие счета по убыванию свободных средств в валюте
/// операции, каждый в пределах свободных средств (баланс − резервы фондов); остаток уводит счёт C в минус.
/// </summary>
public sealed class ExpenseSplitPolicyTests
{
    private static readonly CurrencyId Eur = new(Guid.NewGuid());
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly CurrencyId Gbp = new(Guid.NewGuid());
    private static readonly DateOnly RateDate = new(2026, 12, 1);

    private static SpillCandidate Candidate(CurrencyId currency, decimal free, decimal? rate, AccountId? id = null) =>
        new(id ?? AccountId.New(), currency, free, rate, rate is null ? null : RateDate);

    // ---- Pure policy ----

    [Fact]
    public void OwnerExample_100Eur100Usd_Expense150Eur_EurToZeroAnd50EurFromUsd()
    {
        var usd = Candidate(Usd, 100m, rate: 1m);

        var split = ExpenseSplitPolicy.Compute(150m, ownAccountBalance: 100m, [usd]);

        split.CoveredByOwnAccount.Should().Be(100m);
        var part = split.Parts.Should().ContainSingle().Subject;
        part.AccountId.Should().Be(usd.AccountId);
        part.Covered.Should().Be(50m);
        part.Taken.Should().Be(50m);
        split.OwnAccountDelta.Should().Be(-100m, "the EUR account ends at 0");
        split.Uncovered.Should().Be(0m);
        split.SpillNeeded.Should().BeTrue();
        split.RateRequired.Should().BeFalse();
        split.RatesAsOfDate.Should().Be(RateDate);
    }

    [Fact]
    public void OwnAccountCoversTheAmount_NoPartsAndNoRateNeeded()
    {
        var split = ExpenseSplitPolicy.Compute(50m, 100m, [Candidate(Usd, 100m, rate: null)]);

        split.Parts.Should().BeEmpty();
        split.SpillNeeded.Should().BeFalse();
        split.RateRequired.Should().BeFalse("no spill is needed, so the missing rate does not matter");
        split.OwnAccountDelta.Should().Be(-50m);
        split.RatesAsOfDate.Should().BeNull();
    }

    [Fact]
    public void OtherAccounts_AreTakenByDescendingFreeFundsInTheOperationCurrency()
    {
        // In EUR: USD 100 / 2 = 50, GBP 40 / 0.5 = 80 -> GBP first although its nominal is smaller.
        var usd = Candidate(Usd, 100m, rate: 2m);
        var gbp = Candidate(Gbp, 40m, rate: 0.5m);

        var split = ExpenseSplitPolicy.Compute(100m, 0m, [usd, gbp]);

        split.Parts.Select(p => p.AccountId).Should().Equal(gbp.AccountId, usd.AccountId);
        split.Parts[0].Covered.Should().Be(80m);
        split.Parts[0].Taken.Should().Be(40m, "an exhausted account is taken whole");
        split.Parts[1].Covered.Should().Be(20m);
        split.Parts[1].Taken.Should().Be(40m);
        split.Uncovered.Should().Be(0m);
    }

    [Fact]
    public void NotEnoughAnywhere_TheRestTakesAccountCIntoTheNegative()
    {
        var split = ExpenseSplitPolicy.Compute(300m, 50m, [Candidate(Usd, 100m, rate: 1m)]);

        split.CoveredByOwnAccount.Should().Be(50m);
        split.CoveredByParts.Should().Be(100m);
        split.Uncovered.Should().Be(150m);
        split.OwnAccountDelta.Should().Be(-200m, "50 of its own and 150 into the negative");
    }

    [Fact]
    public void AccountCAlreadyNegative_TakesNothingFromItAndSpillsTheWholeAmount()
    {
        var split = ExpenseSplitPolicy.Compute(30m, -10m, [Candidate(Usd, 100m, rate: 1m)]);

        split.CoveredByOwnAccount.Should().Be(0m);
        split.Parts.Single().Covered.Should().Be(30m);
        split.OwnAccountDelta.Should().Be(0m);
    }

    [Fact]
    public void AccountsWithoutFreeFunds_DoNotTakePartAndDoNotNeedARate()
    {
        var split = ExpenseSplitPolicy.Compute(100m, 0m, [Candidate(Usd, 0m, rate: null), Candidate(Gbp, -5m, rate: null)]);

        split.Parts.Should().BeEmpty();
        split.AccountsWithoutRate.Should().BeEmpty();
        split.RateRequired.Should().BeFalse();
        split.Uncovered.Should().Be(100m);
    }

    [Fact]
    public void SpillNeededAndAnAccountWithFreeFundsHasNoRate_RateRequired()
    {
        var noRate = Candidate(Gbp, 100m, rate: null);

        var split = ExpenseSplitPolicy.Compute(100m, 0m, [Candidate(Usd, 10m, rate: 1m), noRate]);

        split.RateRequired.Should().BeTrue();
        split.AccountsWithoutRate.Should().Equal(noRate.AccountId);
    }

    [Fact]
    public void NoRounding_ArbitraryPrecisionIsKept()
    {
        var split = ExpenseSplitPolicy.Compute(10m, 0m, [Candidate(Usd, 100m, rate: 1.0837m)]);

        split.Parts.Single().Taken.Should().Be(10.837m);
        split.Parts.Single().Covered.Should().Be(10m);
    }

    // ---- Planner: reserves, archived accounts, accounting start, rates ----

    private readonly IExchangeRateLookup _rates = Substitute.For<IExchangeRateLookup>();

    private void ArrangeRate(CurrencyId from, CurrencyId to, decimal rate) =>
        _rates.GetLatestRateWithDateAsync(from, to, Arg.Any<CancellationToken>()).Returns((rate, RateDate));

    [Fact]
    public async Task Planner_ReservesAreNotSpent_K2()
    {
        var walletId = WalletId.New();
        var eur = Account(walletId, Eur, currentBalance: 100m);
        var usd = Account(walletId, Usd, currentBalance: 100m);
        ArrangeRate(Eur, Usd, 1m);
        var reserves = Reserves(new Dictionary<AccountId, decimal> { [eur.Id] = 30m, [usd.Id] = 70m });

        var plan = await Planner(reserves, _rates).ComputeAsync(
            [eur, usd], eur.Id, Eur, 150m, Today, new Dictionary<AccountId, decimal>(), CancellationToken.None);

        plan.OwnAccountFree.Should().Be(70m);
        plan.Split.CoveredByOwnAccount.Should().Be(100m, "account C spends its whole positive balance; reserves limit only the other accounts");
        plan.Split.Parts.Single().Taken.Should().Be(30m, "100 − 70 reserved");
        plan.Split.Uncovered.Should().Be(20m);
    }

    [Fact]
    public async Task Planner_ArchivedAndNotYetStartedAccounts_DoNotSpill()
    {
        var walletId = WalletId.New();
        var eur = Account(walletId, Eur);
        var archived = Account(walletId, Usd, currentBalance: 100m, isArchived: true);
        var notStarted = Account(walletId, Gbp, currentBalance: 100m, accountingStartDate: Today.AddDays(1));
        ArrangeRate(Eur, Usd, 1m);
        ArrangeRate(Eur, Gbp, 1m);

        var plan = await Planner(rates: _rates).ComputeAsync(
            [eur, archived, notStarted], eur.Id, Eur, 50m, Today, new Dictionary<AccountId, decimal>(), CancellationToken.None);

        plan.Split.Parts.Should().BeEmpty();
        plan.Split.Uncovered.Should().Be(50m);
    }

    [Fact]
    public async Task Planner_ExcludedEffectsAreTakenOutOfTheBalances()
    {
        var walletId = WalletId.New();
        var eur = Account(walletId, Eur, currentBalance: 0m);
        var usd = Account(walletId, Usd, currentBalance: 45m);
        ArrangeRate(Eur, Usd, 1.1m);
        var excluded = new Dictionary<AccountId, decimal> { [eur.Id] = -100m, [usd.Id] = -55m };

        var plan = await Planner(rates: _rates).ComputeAsync([eur, usd], eur.Id, Eur, 150m, Today, excluded, CancellationToken.None);

        plan.Split.CoveredByOwnAccount.Should().Be(100m);
        plan.Split.Parts.Single().Taken.Should().Be(55m);
        plan.Split.Parts.Single().Free.Should().Be(100m);
    }

    [Fact]
    public async Task Planner_NoOwnAccountYet_EverythingComesFromTheOthers_K1()
    {
        var walletId = WalletId.New();
        var eur = Account(walletId, Eur, currentBalance: 100m);
        ArrangeRate(Usd, Eur, 0.5m);

        var plan = await Planner(rates: _rates).ComputeAsync([eur], null, Usd, 40m, null, new Dictionary<AccountId, decimal>(), CancellationToken.None);

        plan.OwnAccountFree.Should().Be(0m);
        plan.Split.Parts.Single().Taken.Should().Be(20m);
        plan.Split.Parts.Single().Covered.Should().Be(40m);
    }

    [Fact]
    public async Task Planner_ExplicitPartAtTheCurrentRate_IsNotManual()
    {
        var walletId = WalletId.New();
        var eur = Account(walletId, Eur);
        var usd = Account(walletId, Usd, currentBalance: 100m);
        _rates.GetRateAsync(Eur, Usd, Arg.Any<CancellationToken>()).Returns(1.1m);

        var specs = await Planner(rates: _rates).ToSpecsAsync(
            [new OperationPartInput(usd.Id, 55m, 50m)], [eur, usd], eur.Id, Eur, Today, CancellationToken.None);

        var spec = specs.Single();
        spec.Rate.Should().Be(1.1m);
        spec.IsManualRate.Should().BeFalse();
        spec.CurrencyId.Should().Be(Usd);
    }

    [Fact]
    public async Task Planner_ExplicitPartFromAnAccountNotStartedByTheDate_IsInvalid()
    {
        var walletId = WalletId.New();
        var eur = Account(walletId, Eur);
        var usd = Account(walletId, Usd, currentBalance: 100m, accountingStartDate: Today.AddDays(1));

        var act = () => Planner(rates: _rates).ToSpecsAsync(
            [new OperationPartInput(usd.Id, 55m, 50m)], [eur, usd], eur.Id, Eur, Today, CancellationToken.None);

        await act.Should().ThrowAsync<InvalidSpillPartsException>();
    }
}
