using FluentAssertions;
using LupexWallet.Debts.Domain;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Debts;

/// <summary>
/// «Change the payment amount», explicit structure edits, legacy reconciliation and «fill the schedule» (ADR-0026 §3–§7,
/// issue #121). The numbers are those of the acceptance criteria.
/// </summary>
public sealed class LoanScheduleChangePlannerTests
{
    private static readonly CurrencyId Eur = new(Guid.NewGuid());
    private static readonly DateOnly Today = new(2026, 12, 16);
    private static readonly DateOnly First = new(2026, 8, 10);

    /// <summary>12 × 500 from August; four payments (2000) are counted.</summary>
    private static Loan TwelveBy500() => LoanFixtures.New(Eur, 500m, First, 12);

    private static decimal Remaining(Loan loan, decimal paid) => loan.RemainingAmount(paid).Amount;

    [Fact]
    public void ThisAndFollowing_From5th_To300_After4Paid_Gives4400_Remaining2400_DatesAndPositionsKept()
    {
        var loan = TwelveBy500();
        var before = loan.OrderedSchedule().Select(x => (x.Position, x.DueDate)).ToList();

        var plan = loan.ChangeScheduleAmount(4, 300m, LoanScheduleAmountScope.ThisAndFollowing, 2000m, Today, false);

        loan.OrderedSchedule().Select(x => x.Amount).Should().Equal(
            [500m, 500m, 500m, 500m, 300m, 300m, 300m, 300m, 300m, 300m, 300m, 300m]);
        loan.OrderedSchedule().Select(x => (x.Position, x.DueDate)).Should().Equal(before);
        loan.AmountToRepay.Amount.Should().Be(4400m);
        Remaining(loan, 2000m).Should().Be(2400m);
        plan.AffectedCount.Should().Be(8);
        plan.ExcludedPaidCount.Should().Be(0);
        plan.Before.Should().Be(new LoanScheduleTotals(6000m, 6000m, 2000m, 4000m));
        plan.After.Should().Be(new LoanScheduleTotals(4400m, 4400m, 2000m, 2400m));
        loan.IsLegacy.Should().BeFalse();
        loan.DomainEvents.OfType<LoanScheduleChanged>().Should().ContainSingle();
    }

    [Fact]
    public void Individual350_IsOverwrittenByBulk300_Then7thSingle320_Gives4420_2420_ThenBulkOverwritesAgain()
    {
        var loan = TwelveBy500();
        loan.ChangeScheduleAmount(5, 350m, LoanScheduleAmountScope.Single, 2000m, Today, false);
        loan.OrderedSchedule()[5].Amount.Should().Be(350m);

        loan.ChangeScheduleAmount(4, 300m, LoanScheduleAmountScope.ThisAndFollowing, 2000m, Today, false);
        loan.OrderedSchedule()[5].Amount.Should().Be(300m, "bulk replacement overwrites the individual amount");

        loan.ChangeScheduleAmount(6, 320m, LoanScheduleAmountScope.Single, 2000m, Today, false);
        loan.AmountToRepay.Amount.Should().Be(4420m);
        Remaining(loan, 2000m).Should().Be(2420m);
        loan.OrderedSchedule().Where(x => x.Position >= 4 && x.Position != 6).Should().OnlyContain(x => x.Amount == 300m);

        loan.ChangeScheduleAmount(5, 310m, LoanScheduleAmountScope.ThisAndFollowing, 2000m, Today, false);
        loan.OrderedSchedule()[6].Amount.Should().Be(310m, "no hidden override survives a bulk replacement");
    }

    [Fact]
    public void SameDueDate_TargetsTheItemByPosition()
    {
        var due = new DateOnly(2027, 2, 1);
        var loan = LoanFixtures.WithSchedule(Eur, (due, 100m), (due, 100m), (due, 100m));

        loan.ChangeScheduleAmount(1, 150m, LoanScheduleAmountScope.Single, 0m, Today, false);

        loan.OrderedSchedule().Select(x => (x.Position, x.Amount)).Should().Equal((0, 100m), (1, 150m), (2, 100m));
    }

    [Fact]
    public void OverdueOpenItem_IsEditable_PaidItem_IsNot()
    {
        var loan = LoanFixtures.WithSchedule(Eur, (Today.AddMonths(-2), 100m), (Today.AddMonths(-1), 100m), (Today.AddMonths(1), 100m));

        loan.EvaluateSchedule(100m, Today)[1].Status.Should().Be(LoanScheduleItemStatus.Overdue);
        loan.ChangeScheduleAmount(1, 120m, LoanScheduleAmountScope.Single, 100m, Today, false);
        loan.OrderedSchedule()[1].Amount.Should().Be(120m);

        loan.Invoking(l => l.PlanAmountChange(0, 90m, LoanScheduleAmountScope.Single, 100m, Today))
            .Should().Throw<LoanScheduleItemNotOpenException>();
        loan.AmountChangeUnavailableReason(loan.EvaluateSchedule(100m, Today)[0], 100m).Should().Be(LoanScheduleAmountUnavailableReason.ItemPaid);
    }

    [Fact]
    public void PartialPayment150Of500_NewAmount300_LeavesExactly150_And100IsRejected()
    {
        var loan = LoanFixtures.WithSchedule(Eur, (Today.AddMonths(1), 500m), (Today.AddMonths(2), 500m));

        loan.Invoking(l => l.PlanAmountChange(0, 100m, LoanScheduleAmountScope.Single, 150m, Today))
            .Should().Throw<LoanScheduleAmountBelowPaidException>();

        loan.ChangeScheduleAmount(0, 300m, LoanScheduleAmountScope.Single, 150m, Today, false);
        loan.EvaluateSchedule(150m, Today)[0].OutstandingAmount.Should().Be(150m);
    }

    [Fact]
    public void Bulk_WithOneInvalidItem_IsRejectedAsAWhole()
    {
        var loan = LoanFixtures.WithSchedule(Eur, (Today.AddMonths(1), 500m), (Today.AddMonths(2), 500m));
        var before = loan.OrderedSchedule().ToList();

        loan.Invoking(l => l.ChangeScheduleAmount(0, 100m, LoanScheduleAmountScope.ThisAndFollowing, 150m, Today, false))
            .Should().Throw<LoanScheduleAmountBelowPaidException>();

        loan.OrderedSchedule().Should().Equal(before);
        loan.AmountToRepay.Amount.Should().Be(1000m);
    }

    [Fact]
    public void UnknownPosition_NonPositive_Cancelled_Repaid_AreRejected()
    {
        var loan = TwelveBy500();
        loan.Invoking(l => l.PlanAmountChange(99, 300m, LoanScheduleAmountScope.Single, 0m, Today)).Should().Throw<LoanSchedulePositionNotFoundException>();
        loan.Invoking(l => l.PlanAmountChange(0, 0m, LoanScheduleAmountScope.Single, 0m, Today)).Should().Throw<LoanScheduleItemAmountMustBePositiveException>();
        loan.Invoking(l => l.PlanAmountChange(0, 300m, LoanScheduleAmountScope.Single, 6000m, Today)).Should().Throw<LoanRepaidException>();

        loan.Cancel();
        loan.Invoking(l => l.PlanAmountChange(0, 300m, LoanScheduleAmountScope.Single, 0m, Today)).Should().Throw<LoanNotActiveException>();
    }

    // ---- Explicit structure edit: the paid part is protected on every route ----

    private static Loan ThreeBy100_Paid150() =>
        LoanFixtures.WithSchedule(Eur, (Today.AddMonths(-1), 100m), (Today.AddMonths(1), 100m), (Today.AddMonths(2), 100m));

    [Fact]
    public void Replace_RemovingOrMovingAPaidItem_OrInsertingBeforeIt_IsRejected()
    {
        var loan = ThreeBy100_Paid150();
        var d0 = Today.AddMonths(-1);
        var d1 = Today.AddMonths(1);
        var d2 = Today.AddMonths(2);

        IReadOnlyList<LoanScheduleItemInput>[] bypasses =
        [
            [new(1, d1, 100m), new(2, d2, 100m), new(null, d2.AddMonths(1), 100m)],              // delete the paid item
            [new(0, d0.AddDays(1), 100m), new(1, d1, 100m), new(2, d2, 100m)],                   // move the paid item
            [new(0, d0, 120m), new(1, d1, 100m), new(2, d2, 100m)],                              // change a fully paid amount
            [new(null, d0, 100m), new(1, d1, 100m), new(2, d2, 100m)],                           // recreate (renumber) the paid item
            [new(null, d0.AddDays(-10), 50m), new(0, d0, 100m), new(1, d1, 100m), new(2, d2, 100m)], // insert before it
        ];
        foreach (var items in bypasses)
        {
            loan.Invoking(l => l.ReplaceSchedule(items, 150m, Today, false)).Should().Throw<DebtsConflictException>();
        }

        loan.Invoking(l => l.ReplaceSchedule([new(0, d0, 100m), new(1, d1, 40m), new(2, d2, 100m)], 150m, Today, false))
            .Should().Throw<LoanScheduleAmountBelowPaidException>("the partly paid item is not below its paid part");
        loan.AmountToRepay.Amount.Should().Be(300m);
    }

    [Fact]
    public void Replace_OpenItemsChange_PositionsOfKeptItemsStay_TotalFollows()
    {
        var loan = ThreeBy100_Paid150();
        var d2 = Today.AddMonths(2);

        var plan = loan.ReplaceSchedule(
            [new(0, Today.AddMonths(-1), 100m), new(1, Today.AddMonths(1), 60m), new(null, d2.AddMonths(1), 80m)], 150m, Today, false);

        loan.OrderedSchedule().Select(x => (x.Position, x.Amount)).Should().Equal((0, 100m), (1, 60m), (3, 80m));
        loan.AmountToRepay.Amount.Should().Be(240m);
        plan.Rows.Should().Contain(r => r.Position == 2 && r.NewAmount == null && r.Affected, "the removed item is in the preview");
        plan.After.RemainingAmount.Should().Be(90m);
    }

    [Fact]
    public void Replace_ScheduleBelowCountedPayments_IsAnOverpayment_Rejected()
    {
        var loan = ThreeBy100_Paid150();
        loan.Invoking(l => l.ReplaceSchedule([new(0, Today.AddMonths(-1), 100m), new(1, Today.AddMonths(1), 50m)], 150m, Today, false))
            .Should().NotThrow();
        var other = ThreeBy100_Paid150();
        other.Invoking(l => l.PlanReplace([new(0, Today.AddMonths(-1), 100m)], 150m, Today))
            .Should().Throw<DebtsConflictException>();
        other.Invoking(l => l.PlanReplace([new(7, Today, 100m)], 0m, Today)).Should().Throw<LoanScheduleUnknownPositionException>();
    }

    // ---- Legacy records (ADR-0026 §7) ----

    private static Loan Legacy1000_3x300() =>
        LoanFixtures.Legacy(Eur, 1000m, (Today.AddMonths(-1), 300m), (Today.AddMonths(1), 300m), (Today.AddMonths(2), 300m));

    [Fact]
    public void Legacy_1000_3x300_Paid300_KeepsOldValues_UntilConfirmed_Then700_400()
    {
        var loan = Legacy1000_3x300();
        loan.LegacyKind.Should().Be(LoanLegacyKind.Mismatch);
        loan.AmountToRepay.Amount.Should().Be(1000m);
        Remaining(loan, 300m).Should().Be(700m);

        var preview = loan.PlanAmountChange(1, 200m, LoanScheduleAmountScope.ThisAndFollowing, 300m, Today);
        preview.IsLegacy.Should().BeTrue();
        preview.Before.Should().Be(new LoanScheduleTotals(1000m, 900m, 300m, 700m));
        preview.After.Should().Be(new LoanScheduleTotals(700m, 700m, 300m, 400m));

        loan.Invoking(l => l.ChangeScheduleAmount(1, 200m, LoanScheduleAmountScope.ThisAndFollowing, 300m, Today, false))
            .Should().Throw<LoanLegacyReconciliationRequiredException>();
        loan.AmountToRepay.Amount.Should().Be(1000m, "a refused confirmation changes nothing");
        loan.OrderedSchedule().Select(x => x.Amount).Should().Equal(300m, 300m, 300m);

        loan.ChangeScheduleAmount(1, 200m, LoanScheduleAmountScope.ThisAndFollowing, 300m, Today, true);
        loan.OrderedSchedule().Select(x => x.Amount).Should().Equal(300m, 200m, 200m);
        loan.AmountToRepay.Amount.Should().Be(700m);
        Remaining(loan, 300m).Should().Be(400m);
        loan.IsLegacy.Should().BeFalse("after reconciliation the loan never becomes legacy again");
    }

    [Fact]
    public void Legacy_ScheduleAboveTotal_Reconciliation_ShowsTheRemainingChange_NoFictitiousItem()
    {
        var loan = LoanFixtures.Legacy(Eur, 500m, (Today.AddMonths(-1), 300m), (Today.AddMonths(1), 300m), (Today.AddMonths(2), 300m));

        var plan = loan.PlanAmountChange(2, 250m, LoanScheduleAmountScope.Single, 300m, Today);
        plan.Before.Should().Be(new LoanScheduleTotals(500m, 900m, 300m, 200m));
        plan.After.Should().Be(new LoanScheduleTotals(850m, 850m, 300m, 550m));

        loan.ChangeScheduleAmount(2, 250m, LoanScheduleAmountScope.Single, 300m, Today, true);
        loan.Schedule.Should().HaveCount(3);
        loan.AmountToRepay.Amount.Should().Be(850m);
    }

    [Fact]
    public void Legacy_AllItemsPaid_RemainingAboveZero_ReconciledByStructureEdit_WithConfirmation()
    {
        var loan = LoanFixtures.Legacy(Eur, 1000m, (Today.AddMonths(-2), 300m), (Today.AddMonths(-1), 300m));
        var keep = loan.OrderedSchedule().Select(x => new LoanScheduleItemInput(x.Position, x.DueDate, x.Amount)).ToList();

        var plan = loan.PlanReplace([.. keep, new(null, Today.AddMonths(1), 400m)], 600m, Today);
        plan.Before.Should().Be(new LoanScheduleTotals(1000m, 600m, 600m, 400m));
        plan.After.Should().Be(new LoanScheduleTotals(1000m, 1000m, 600m, 400m));

        loan.Invoking(l => l.ReplaceSchedule([.. keep, new(null, Today.AddMonths(1), 400m)], 600m, Today, false))
            .Should().Throw<LoanLegacyReconciliationRequiredException>();
        loan.ReplaceSchedule([.. keep, new(null, Today.AddMonths(1), 400m)], 600m, Today, true);
        loan.IsLegacy.Should().BeFalse();
    }

    [Fact]
    public void Legacy_EmptySchedule_WithFact200_Fill3x300_Previews900_Fifo200InFirst_Remaining700()
    {
        var loan = LoanFixtures.Legacy(Eur, 1000m);
        loan.LegacyKind.Should().Be(LoanLegacyKind.EmptySchedule);
        var terms = new LoanScheduleTerms(300m, Today.AddMonths(-1), 3, null);

        var plan = loan.PlanFill(terms, 200m, Today);
        plan.After.Should().Be(new LoanScheduleTotals(900m, 900m, 200m, 700m));
        plan.Rows.Select(r => r.PaidAmount).Should().Equal(200m, 0m, 0m);
        loan.AmountToRepay.Amount.Should().Be(1000m, "nothing changes before the confirmation");
        loan.Schedule.Should().BeEmpty();

        loan.FillSchedule(terms, 200m, Today, true);
        loan.AmountToRepay.Amount.Should().Be(900m);
        Remaining(loan, 200m).Should().Be(700m);
        loan.Invoking(l => l.PlanFill(terms, 200m, Today)).Should().Throw<LoanScheduleNotEmptyException>();
    }

    [Fact]
    public void Legacy_FillBelowCountedPayments_Cancelled_Repaid_AreRejected()
    {
        var empty = LoanFixtures.Legacy(Eur, 1000m);
        empty.Invoking(l => l.PlanFill(new LoanScheduleTerms(100m, Today, 1, null), 200m, Today))
            .Should().Throw<LoanScheduleOverpaymentException>();

        var repaid = LoanFixtures.Legacy(Eur, 500m, (Today.AddMonths(1), 300m), (Today.AddMonths(2), 300m));
        repaid.Invoking(l => l.PlanAmountChange(1, 100m, LoanScheduleAmountScope.Single, 500m, Today))
            .Should().Throw<LoanRepaidException>("a repaid legacy record is not reopened");

        var cancelled = Legacy1000_3x300();
        cancelled.Cancel();
        cancelled.Invoking(l => l.ChangeScheduleAmount(1, 200m, LoanScheduleAmountScope.Single, 300m, Today, true))
            .Should().Throw<LoanNotActiveException>();
    }
}
