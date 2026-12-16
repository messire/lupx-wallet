using FluentAssertions;
using LupexWallet.Debts.Application;
using LupexWallet.Debts.Domain;
using LupexWallet.Operations.Application;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Debts;

/// <summary>
/// Полный график кредита для финансового плана (ADR-0017 §6, issue #58, P1.2): ограничение графика суммой кредита,
/// распределение оплат, обязательство без даты, переплата, отменённые и погашенные кредиты, два статуса,
/// <c>asOf</c> вместо собственного «сегодня» модуля. Тождество каждой позиции:
/// <c>assigned + overpaid = executed + remaining + cancelled</c>.
/// </summary>
public sealed class LoanScheduleProjectionTests
{
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly CurrencyId Eur = new(Guid.NewGuid());
    private static readonly DateOnly AsOf = new(2026, 12, 6);
    private static readonly WalletId Wallet = WalletId.New();
    private static readonly AccountId Account = AccountId.New();

    private static LoanScheduleEntry Item(DateOnly dueDate, decimal amount, int position) => new(dueDate, amount) { Position = position };

    private static LoanScheduleProjection Project(decimal amountToRepay, decimal paid, bool cancelled = false, params LoanScheduleEntry[] items) =>
        LoanScheduleCalculator.Project(items, amountToRepay, paid, cancelled, AsOf);

    private static void AssertIdentity(LoanScheduleProjection p)
    {
        foreach (var x in p.Items)
        {
            (x.PayableAmount + 0m).Should().Be(x.PaidAmount + x.RemainingAmount + x.CancelledAmount);
            (x.PayableAmount + x.OverLimitAmount).Should().Be(x.Amount);
        }

        (p.UnscheduledAmount + p.OverpaidAmount).Should().Be(p.UnscheduledPaid + p.UnscheduledRemaining + p.UnscheduledCancelled);
    }

    [Fact]
    public void Loan1000_TwoItems700_Paid700_Expects300_OverLimit400()
    {
        var p = Project(1000m, 700m, false, Item(new(2026, 11, 20), 700m, 0), Item(new(2026, 12, 20), 700m, 1));

        p.Items[0].Should().BeEquivalentTo(new { PayableAmount = 700m, PaidAmount = 700m, RemainingAmount = 0m, OverLimitAmount = 0m });
        p.Items[0].Status.Should().Be(LoanScheduleItemProjectedStatus.Paid);
        p.Items[1].Should().BeEquivalentTo(new { Amount = 700m, PayableAmount = 300m, PaidAmount = 0m, RemainingAmount = 300m, OverLimitAmount = 400m });
        p.Items[1].Status.Should().Be(LoanScheduleItemProjectedStatus.Expected);
        p.Items.Sum(x => x.RemainingAmount).Should().Be(300m);
        p.UnscheduledAmount.Should().Be(0m);
        p.OverpaidAmount.Should().Be(0m);
        AssertIdentity(p);
    }

    [Fact]
    public void Loan1000_TwoItems700_Paid1000_IdentityHolds_TwoStatuses()
    {
        var p = Project(1000m, 1000m, false, Item(new(2026, 10, 20), 700m, 0), Item(new(2026, 11, 20), 700m, 1));

        p.Items.Sum(x => x.PayableAmount).Should().Be(1000m);
        p.Items.Sum(x => x.PaidAmount).Should().Be(1000m);
        p.Items.Sum(x => x.RemainingAmount).Should().Be(0m);
        p.Items.Sum(x => x.OverLimitAmount).Should().Be(400m);
        p.Items[1].Should().BeEquivalentTo(new { Amount = 700m, PayableAmount = 300m, PaidAmount = 300m, OverLimitAmount = 400m, IsOverdue = false });
        p.Items[1].Status.Should().Be(LoanScheduleItemProjectedStatus.Paid);
        p.Items[1].OriginalStatus.Should().Be(LoanScheduleItemStatus.Overdue, "страница кредита по-прежнему считает по исходной сумме");
        p.OverpaidAmount.Should().Be(0m);
        AssertIdentity(p);
    }

    [Fact]
    public void ScheduleAboveAmount_WholeItemOverLimit_HasOverLimitStatus()
    {
        var p = Project(500m, 0m, false, Item(new(2026, 12, 10), 500m, 0), Item(new(2026, 12, 20), 200m, 1));

        p.Items[1].Should().BeEquivalentTo(new { PayableAmount = 0m, OverLimitAmount = 200m, RemainingAmount = 0m, IsOverdue = false });
        p.Items[1].Status.Should().Be(LoanScheduleItemProjectedStatus.OverLimit);
        p.Items[1].OriginalStatus.Should().Be(LoanScheduleItemStatus.Expected);
        AssertIdentity(p);
    }

    [Fact]
    public void Schedule700_NoPayments_300WithoutDate()
    {
        var p = Project(1000m, 0m, false, Item(new(2026, 12, 20), 700m, 0));

        p.Items.Single().RemainingAmount.Should().Be(700m);
        p.UnscheduledAmount.Should().Be(300m);
        p.UnscheduledPaid.Should().Be(0m);
        p.UnscheduledRemaining.Should().Be(300m);
        p.OverpaidAmount.Should().Be(0m);
        AssertIdentity(p);
    }

    [Fact]
    public void Schedule700_Paid850_150PaidWithoutSchedule_150Remaining()
    {
        var p = Project(1000m, 850m, false, Item(new(2026, 12, 20), 700m, 0));

        p.Items.Single().Should().BeEquivalentTo(new { PayableAmount = 700m, PaidAmount = 700m, RemainingAmount = 0m });
        p.UnscheduledAmount.Should().Be(300m);
        p.UnscheduledPaid.Should().Be(150m);
        p.UnscheduledRemaining.Should().Be(150m);
        p.OverpaidAmount.Should().Be(0m);
        AssertIdentity(p);
    }

    [Fact]
    public void PaidAboveAmountToRepay_OverpaymentSeparately()
    {
        var p = Project(1000m, 1100m, false, Item(new(2026, 12, 20), 700m, 0));

        p.UnscheduledPaid.Should().Be(400m);
        p.UnscheduledRemaining.Should().Be(0m);
        p.OverpaidAmount.Should().Be(100m);
        AssertIdentity(p);
    }

    [Fact]
    public void Repaid_StaysInSchedule_AllItemsPaid()
    {
        var p = Project(600m, 600m, false, Item(new(2026, 10, 1), 300m, 0), Item(new(2026, 11, 1), 300m, 1));

        p.Items.Should().HaveCount(2).And.OnlyContain(x => x.Status == LoanScheduleItemProjectedStatus.Paid && x.RemainingAmount == 0m);
        p.Items.Sum(x => x.PaidAmount).Should().Be(600m);
        AssertIdentity(p);
    }

    [Fact]
    public void EarlyPayment_IsNotSubtractedTwice()
    {
        // Оплата 300 внесена до даты первого пункта: она закрывает пункт 1, остаток ожидается только по пункту 2.
        var p = Project(600m, 300m, false, Item(new(2027, 1, 10), 300m, 0), Item(new(2027, 2, 10), 300m, 1));

        p.Items.Select(x => x.RemainingAmount).Should().Equal(0m, 300m);
        p.Items[0].Status.Should().Be(LoanScheduleItemProjectedStatus.Paid);
        p.Items.Sum(x => x.RemainingAmount).Should().Be(300m, "600 − 300, а не 600 − 300 − 300");
        AssertIdentity(p);
    }

    [Fact]
    public void Cancelled_ExpectsNothing_PaymentsAndCancelledPartStay()
    {
        var p = Project(1000m, 400m, true, Item(new(2026, 11, 1), 500m, 0), Item(new(2026, 12, 20), 300m, 1));

        p.Items.Select(x => x.PaidAmount).Should().Equal(400m, 0m);
        p.Items.Select(x => x.RemainingAmount).Should().Equal(0m, 0m);
        p.Items.Select(x => x.CancelledAmount).Should().Equal(100m, 300m);
        p.Items.Should().OnlyContain(x => x.Status == LoanScheduleItemProjectedStatus.Cancelled && !x.IsOverdue);
        p.UnscheduledAmount.Should().Be(200m);
        p.UnscheduledRemaining.Should().Be(0m);
        p.UnscheduledCancelled.Should().Be(200m);
        AssertIdentity(p);
    }

    [Fact]
    public void TwoItemsOnOneDate_AreNotMerged_KeyedByPosition()
    {
        var date = new DateOnly(2026, 12, 15);
        var p = Project(1000m, 150m, false, Item(date, 100m, 0), Item(date, 100m, 1));

        p.Items.Should().HaveCount(2);
        p.Items.Select(x => x.Position).Should().Equal(0, 1);
        p.Items.Select(x => x.PaidAmount).Should().Equal(100m, 50m);
        p.Items[1].Status.Should().Be(LoanScheduleItemProjectedStatus.Partial);
        AssertIdentity(p);
    }

    [Fact]
    public void Overdue_IsRelativeToAsOf_NotToday()
    {
        var item = Item(new(2026, 12, 1), 100m, 0);

        LoanScheduleCalculator.Project([item], 100m, 0m, false, new DateOnly(2026, 12, 1)).Items.Single().IsOverdue.Should().BeFalse();
        var later = LoanScheduleCalculator.Project([item], 100m, 0m, false, new DateOnly(2026, 12, 2)).Items.Single();
        later.IsOverdue.Should().BeTrue();
        later.Status.Should().Be(LoanScheduleItemProjectedStatus.Overdue);
        later.OriginalStatus.Should().Be(LoanScheduleItemStatus.Overdue);
    }

    [Fact]
    public void Builder_DeletedAndWrongCurrencyPayments_AreNotCounted()
    {
        // Legacy record (ADR-0026 §7): Σ schedule 1400 above the stored 1000 — the old limit still applies to it.
        var loan = LoanFixtures.Legacy(Usd, 1000m, (new DateOnly(2026, 11, 20), 700m), (new DateOnly(2026, 12, 20), 700m));
        var counted = OperationId.New();
        var deleted = OperationId.New();
        var otherCurrency = OperationId.New();
        loan.RecordPayment(counted, Wallet, new Money(500m, Usd), AsOf, 0m);
        loan.RecordPayment(deleted, Wallet, new Money(200m, Usd), AsOf, 500m);
        loan.RecordPayment(otherCurrency, Wallet, new Money(100m, Usd), AsOf, 700m);
        var facts = new PaymentFacts(new Dictionary<OperationId, OperationFact>
        {
            [counted] = TransactionFacts.Expense(counted, Wallet, Account, Usd, 500m),
            [deleted] = TransactionFacts.Expense(deleted, Wallet, Account, Usd, 200m, isDeleted: true),
            [otherCurrency] = TransactionFacts.Expense(otherCurrency, Wallet, Account, Eur, 100m),
        });

        var view = LoanScheduleViewBuilder.Build(loan, "Банк", facts, AsOf);

        view.CountedPaid.Should().Be(500m);
        view.Status.Should().Be("Active");
        view.Payments.Select(x => (x.OperationId, x.Amount, x.IsCounted)).Should().Equal(
            (counted, 500m, true), (deleted, 200m, false), (otherCurrency, (decimal?)null, false));
        view.Items.Select(x => x.PaidAmount).Should().Equal(500m, 0m);
        view.Items.Select(x => x.RemainingAmount).Should().Equal(200m, 300m);
        view.Items.Select(x => x.Status).Should().Equal("Overdue", "Expected");
        view.Items.Select(x => x.OriginalStatus).Should().Equal("Overdue", "Expected");
        view.Items[1].OverLimitAmount.Should().Be(400m);
        view.CreditorName.Should().Be("Банк");
    }

    [Fact]
    public void Builder_RepaidAndCancelledLoans_AreReported()
    {
        var repaid = LoanFixtures.New(Usd, 300m, new DateOnly(2026, 11, 1), 1, "Погашен");
        var op = OperationId.New();
        repaid.RecordPayment(op, Wallet, new Money(300m, Usd), AsOf, 0m);
        var facts = new PaymentFacts(new Dictionary<OperationId, OperationFact>
        {
            [op] = TransactionFacts.Expense(op, Wallet, Account, Usd, 300m),
        });

        var repaidView = LoanScheduleViewBuilder.Build(repaid, "Банк", facts, AsOf);
        repaidView.Status.Should().Be("Repaid");
        repaidView.Items.Single().Status.Should().Be("Paid");

        var cancelled = LoanFixtures.New(Usd, 300m, new DateOnly(2026, 12, 20), 1, "Отменён");
        cancelled.Cancel();

        var cancelledView = LoanScheduleViewBuilder.Build(cancelled, "Банк", PaymentFacts.Empty, AsOf);
        cancelledView.Status.Should().Be("Cancelled");
        cancelledView.Items.Single().Should().BeEquivalentTo(new { RemainingAmount = 0m, CancelledAmount = 300m, Status = "Cancelled" });
    }

    /// <summary>
    /// ADR-0026: a loan of the new model has amountToRepay = Σ schedule — the projection gives no OverLimit and no unscheduled
    /// part whatever the amounts of the items after a change (4 × 500 + 8 × 300).
    /// </summary>
    [Fact]
    public void NewModelLoan_AfterAmountChange_HasNoOverLimitAndNoUnscheduledPart()
    {
        var loan = LoanFixtures.New(Usd, 500m, new DateOnly(2026, 8, 6), 12);
        loan.ChangeScheduleAmount(4, 300m, LoanScheduleAmountScope.ThisAndFollowing, 2000m, AsOf, acceptLegacyReconciliation: false);

        var projection = LoanScheduleCalculator.Project(loan.OrderedSchedule(), loan.AmountToRepay.Amount, 2000m, false, AsOf);

        loan.AmountToRepay.Amount.Should().Be(4400m);
        projection.Items.Should().OnlyContain(x => x.OverLimitAmount == 0m && x.Status != LoanScheduleItemProjectedStatus.OverLimit);
        projection.UnscheduledAmount.Should().Be(0m);
        projection.UnscheduledRemaining.Should().Be(0m);
        projection.OverpaidAmount.Should().Be(0m);
        projection.Items.Sum(x => x.RemainingAmount).Should().Be(2400m);
        projection.Items.Select(x => x.Position).Should().Equal(Enumerable.Range(0, 12));
        AssertIdentity(projection);
    }
}
