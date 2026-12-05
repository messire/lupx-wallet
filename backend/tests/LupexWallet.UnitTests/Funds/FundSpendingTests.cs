using FluentAssertions;
using LupexWallet.Funds.Domain;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Funds;

/// <summary>
/// Spendings towards the fund's target (ADR-0010 §4, B13; the former debt repayments): remaining = target − counted
/// spendings, reached when spendings cover the target, the same checks as a repayment had.
/// </summary>
public sealed class FundSpendingTests
{
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);
    private static readonly WalletId WalletA = new(Guid.NewGuid());

    private static Fund NewFund(decimal target = 1000m) => Fund.Create(FundId.New(), "Долг другу", target, Usd, "Иван", Today, null);

    [Fact]
    public void RecordSpending_AddsLinkAndRaisesEventWithWalletAndOperation()
    {
        var fund = NewFund();
        fund.ClearDomainEvents();
        var operationId = OperationId.New();

        fund.RecordSpending(operationId, WalletA, new Money(300m, Usd), Today, countedSpent: 0m);

        // Issue #46 (Р5): the link keeps only the operation id (no copies of the operation); without a manual rate — no rate currency.
        fund.Spendings.Should().ContainSingle(s =>
            s.OperationId == operationId && s.FundId == fund.Id && s.ManualRate == null && s.ManualRateCurrencyId == null);
        fund.HasSpendings.Should().BeTrue();
        fund.DomainEvents.Should().ContainSingle().Which.Should().BeEquivalentTo(
            new FundSpendingRecorded(fund.Id, WalletA, operationId, new Money(300m, Usd)) { SpendingDate = Today, AccountId = WalletA.Account() },
            o => o.Excluding(e => e.EventId).Excluding(e => e.OccurredAt));
    }

    [Fact]
    public void Remaining_IsTargetMinusCountedSpendings_NeverBelowZero_ReachedWhenCovered()
    {
        var fund = NewFund();

        fund.Remaining(400m).Should().Be(600m);
        fund.IsReached(400m).Should().BeFalse();
        fund.Remaining(1000m).Should().Be(0m);
        fund.IsReached(1000m).Should().BeTrue();
        fund.Remaining(1200m).Should().Be(0m, "remaining never goes below zero");
    }

    [Fact]
    public void RecordSpending_MoreThanRemaining_Throws()
    {
        var fund = NewFund();
        var act = () => fund.RecordSpending(OperationId.New(), WalletA, new Money(701m, Usd), Today, countedSpent: 300m);
        act.Should().Throw<FundSpendingExceedsRemainingException>();
    }

    [Fact]
    public void RecordSpending_ExactRemaining_Succeeds()
    {
        var fund = NewFund();
        fund.RecordSpending(OperationId.New(), WalletA, new Money(700m, Usd), Today, countedSpent: 300m);
        fund.Spendings.Should().ContainSingle();
    }

    [Fact]
    public void RecordSpending_TargetReached_ThrowsNothingToSpend()
    {
        var fund = NewFund();
        var act = () => fund.RecordSpending(OperationId.New(), WalletA, new Money(1m, Usd), Today, countedSpent: 1000m);
        act.Should().Throw<FundNothingToSpendException>();
    }

    [Fact]
    public void RecordSpending_OtherCurrency_KeepsTheOperationCurrencyAndManualRate_ChecksTheConvertedAmount()
    {
        // ADR-0012 М8: a spending in another currency; the remaining-amount check is on the amount in the fund currency.
        var fund = NewFund();
        var eur = new CurrencyId(Guid.NewGuid());
        var eurAccount = AccountId.New();

        var act = () => fund.RecordSpending(
            OperationId.New(), WalletA, eurAccount, new Money(100m, eur), 2m, convertedAmount: 200m, Today, countedSpent: 900m);
        act.Should().Throw<FundSpendingExceedsRemainingException>().Which.Message.Should().Contain("100");

        var spending = fund.RecordSpending(
            OperationId.New(), WalletA, eurAccount, new Money(100m, eur), 2m, convertedAmount: 200m, Today, countedSpent: 800m);

        // The manual rate is kept with the currency it is given for (issue #46, Р5); it applies only to that currency.
        spending.ManualRate.Should().Be(2m);
        spending.ManualRateCurrencyId.Should().Be(eur);
        spending.ManualRateFor(eur).Should().Be(2m);
        spending.ManualRateFor(Usd).Should().BeNull();
        fund.DomainEvents.OfType<FundSpendingRecorded>().Single().Should()
            .Match<FundSpendingRecorded>(e => e.ManualRate == 2m && e.AccountId == eurAccount && e.Amount == new Money(100m, eur));
    }

    [Fact]
    public void RecordSpending_NonPositiveManualRate_Throws()
    {
        var fund = NewFund();
        var act = () => fund.RecordSpending(
            OperationId.New(), WalletA, AccountId.New(), new Money(1m, new CurrencyId(Guid.NewGuid())), 0m, 1m, Today, 0m);
        act.Should().Throw<FundManualRateMustBePositiveException>();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void RecordSpending_NonPositive_Throws(decimal amount)
    {
        var fund = NewFund();
        var act = () => fund.RecordSpending(OperationId.New(), WalletA, new Money(amount, Usd), Today, 0m);
        act.Should().Throw<FundAmountMustBePositiveException>();
    }

    [Fact]
    public void ClosedFund_RejectsSpendings()
    {
        var fund = NewFund();
        fund.Close();

        fund.Invoking(f => f.RecordSpending(OperationId.New(), WalletA, new Money(1m, Usd), Today, 0m))
            .Should().Throw<FundClosedException>();
    }

    [Fact]
    public void EnsureCanBeDeleted_WithSpending_Throws()
    {
        var fund = NewFund();
        fund.Invoking(f => f.EnsureCanBeDeleted()).Should().NotThrow();

        fund.RecordSpending(OperationId.New(), WalletA, new Money(1m, Usd), Today, 0m);

        fund.Invoking(f => f.EnsureCanBeDeleted()).Should().Throw<FundDeletionNotAllowedException>();
    }

    [Fact]
    public void Update_CurrencyAfterSpending_Throws()
    {
        var fund = NewFund();
        fund.RecordSpending(OperationId.New(), WalletA, new Money(1m, Usd), Today, 0m);

        var act = () => fund.Update("Долг", 1000m, new CurrencyId(Guid.NewGuid()), null, null, null);

        act.Should().Throw<FundCurrencyChangeNotAllowedException>();
    }
}
