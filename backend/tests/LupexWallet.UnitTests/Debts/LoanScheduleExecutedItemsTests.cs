using System.Reflection;
using FluentAssertions;
using LupexWallet.Debts.Application;
using LupexWallet.Debts.Domain;
using LupexWallet.Operations.Application;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Debts;

/// <summary>
/// ADR-0026 §10 (owner, 2026-12-16): items of a new loan due strictly before the business date of creation are stored executed —
/// settled without any payment or operation. Example of the owner rule: first date 3 months before today, N = 12, P = 500 →
/// 3 executed items, total 6000, remaining 4500; real payments go FIFO to the 4th item; executed items are not edited.
/// </summary>
public sealed class LoanScheduleExecutedItemsTests
{
    private static readonly CurrencyId Eur = new(Guid.NewGuid());
    private static readonly DateOnly Today = new(2026, 12, 16);
    private static readonly DateOnly First = Today.AddMonths(-3);

    private static Loan Created() => LoanFixtures.New(Eur, 500m, First, 12, today: Today);

    [Fact]
    public void Create_ItemsBeforeTheBusinessDate_AreExecuted_TodayIsOpen_Total6000_Remaining4500()
    {
        var loan = Created();

        loan.OrderedSchedule().Select(x => x.IsExecuted).Should().Equal(
            [true, true, true, false, false, false, false, false, false, false, false, false]);
        loan.OrderedSchedule()[3].DueDate.Should().Be(Today, "a payment due today is open");
        loan.AmountToRepay.Amount.Should().Be(6000m);
        loan.ExecutedAmount.Should().Be(1500m);
        loan.RemainingAmount(0m).Amount.Should().Be(4500m);
        loan.Status(0m).Should().Be(ObligationStatus.Active);
        loan.IsLegacy.Should().BeFalse();
        loan.DomainEvents.OfType<LoanCreated>().Single().Schedule.Count(x => x.IsExecuted).Should().Be(3);
    }

    [Fact]
    public void Terms_GenerateForCreation_MarksOnlyItemsStrictlyBeforeToday()
    {
        var entries = new LoanScheduleTerms(500m, First, 12, null).GenerateForCreation(Today);
        entries.Count(x => x.IsExecuted).Should().Be(3);
        new LoanScheduleTerms(500m, Today, 2, null).GenerateForCreation(Today).Should().OnlyContain(x => !x.IsExecuted);
        new LoanScheduleTerms(500m, First, 12, null).Generate().Should().OnlyContain(x => !x.IsExecuted, "legacy fill keeps the FIFO rule");
    }

    [Fact]
    public void Evaluate_ExecutedArePaidWithoutPayments_RealPaymentGoesFifoToThe4th()
    {
        var loan = Created();

        var states = loan.EvaluateSchedule(200m, Today);

        states.Take(3).Should().OnlyContain(x => x.IsExecuted && x.Status == LoanScheduleItemStatus.Paid && x.PaidAmount == 0m && x.OutstandingAmount == 0m);
        (states[3].PaidAmount, states[3].Status, states[3].OutstandingAmount).Should().Be((200m, LoanScheduleItemStatus.Partial, 300m));
        LoanScheduleCalculator.NextPayment(states)!.Position.Should().Be(3);
        loan.RemainingAmount(200m).Amount.Should().Be(4300m);
    }

    [Fact]
    public void Payments_AreLimitedByTheRemainingAfterExecuted_RepaidAt4500()
    {
        var loan = Created();

        loan.Invoking(l => l.EnsureCanAcceptPayment(new Money(4501m, Eur), 0m)).Should().Throw<PaymentExceedsRemainingException>();
        loan.EnsureCanAcceptPayment(new Money(4500m, Eur), 0m);
        loan.Status(4500m).Should().Be(ObligationStatus.Repaid);
        loan.RemainingAmount(9999m).Amount.Should().Be(0m, "never negative");
    }

    [Fact]
    public void ChangeAmount_OnExecuted_IsRejected_AndReportedAsUnavailable()
    {
        var loan = Created();
        var states = loan.EvaluateSchedule(0m, Today);

        loan.AmountChangeUnavailableReason(states[0], 0m).Should().Be(LoanScheduleAmountUnavailableReason.ItemExecuted);
        loan.AmountChangeUnavailableReason(states[3], 0m).Should().BeNull();
        loan.Invoking(l => l.PlanAmountChange(0, 300m, LoanScheduleAmountScope.Single, 0m, Today)).Should().Throw<LoanScheduleItemExecutedException>();
        loan.Invoking(l => l.PlanAmountChange(1, 300m, LoanScheduleAmountScope.ThisAndFollowing, 0m, Today)).Should().Throw<LoanScheduleItemExecutedException>();
    }

    [Fact]
    public void ThisAndFollowing_From4th_KeepsExecuted_Total4200_Remaining2700()
    {
        var loan = Created();

        var plan = loan.ChangeScheduleAmount(3, 300m, LoanScheduleAmountScope.ThisAndFollowing, 0m, Today, false);

        plan.AffectedCount.Should().Be(9);
        loan.OrderedSchedule().Take(3).Should().OnlyContain(x => x.IsExecuted && x.Amount == 500m);
        loan.AmountToRepay.Amount.Should().Be(4200m);
        loan.RemainingAmount(0m).Amount.Should().Be(2700m);
        plan.After.ExecutedAmount.Should().Be(1500m);
        plan.After.RemainingAmount.Should().Be(2700m);
        plan.Before.RemainingAmount.Should().Be(4500m);
        loan.DomainEvents.OfType<LoanScheduleChanged>().Single().NewSchedule.Count(x => x.IsExecuted).Should().Be(3);
    }

    [Fact]
    public void ThisAndFollowing_ExcludesExecutedAfterTheTarget_LikePaidItems()
    {
        var loan = Created();
        // An open item placed before the executed ones (explicit structure edit): executed follow the target.
        var items = loan.OrderedSchedule().Select(x => new LoanScheduleItemInput(x.Position, x.DueDate, x.Amount))
            .Append(new LoanScheduleItemInput(null, First.AddDays(-5), 100m)).ToList();
        loan.ReplaceSchedule(items, 0m, Today, false);
        var added = loan.OrderedSchedule()[0];
        added.IsExecuted.Should().BeFalse();

        var plan = loan.PlanAmountChange(added.Position, 200m, LoanScheduleAmountScope.ThisAndFollowing, 0m, Today);

        plan.ExcludedPaidCount.Should().Be(3);
        plan.AffectedCount.Should().Be(10);
        plan.NewSchedule.Where(x => x.IsExecuted).Should().OnlyContain(x => x.Amount == 500m).And.HaveCount(3);
    }

    [Fact]
    public void Replace_KeepsExecutedItems_AndProtectsThem()
    {
        var loan = Created();
        var keepAll = loan.OrderedSchedule().Select(x => new LoanScheduleItemInput(x.Position, x.DueDate, x.Amount)).ToList();

        var plan = loan.PlanReplace(keepAll, 0m, Today);
        plan.NewSchedule.Count(x => x.IsExecuted).Should().Be(3);
        plan.AffectedCount.Should().Be(0);

        var removed = keepAll.Skip(1).ToList();
        loan.Invoking(l => l.PlanReplace(removed, 0m, Today)).Should().Throw<LoanSchedulePaidItemProtectedException>();
        var changedAmount = keepAll.Select(x => x.Position == 0 ? x with { Amount = 400m } : x).ToList();
        loan.Invoking(l => l.PlanReplace(changedAmount, 0m, Today)).Should().Throw<LoanSchedulePaidItemProtectedException>();
        var changedDate = keepAll.Select(x => x.Position == 1 ? x with { DueDate = x.DueDate.AddDays(1) } : x).ToList();
        loan.Invoking(l => l.PlanReplace(changedDate, 0m, Today)).Should().Throw<LoanSchedulePaidItemProtectedException>();
    }

    [Fact]
    public void Overpayment_CountsExecutedAsSettled()
    {
        var loan = Created();
        loan.EnsureCanAcceptPayment(new Money(500m, Eur), 0m);

        // Paid 500 (row 4); everything after row 4 set to 0 is not allowed; reduce rows 4..12 so that total − executed < paid.
        var items = loan.OrderedSchedule().Take(4).Select(x => new LoanScheduleItemInput(x.Position, x.DueDate, x.Amount)).ToList();
        loan.PlanReplace(items, 500m, Today).After.RemainingAmount.Should().Be(0m);
        var tooSmall = loan.OrderedSchedule().Take(3).Select(x => new LoanScheduleItemInput(x.Position, x.DueDate, x.Amount)).ToList();
        loan.Invoking(l => l.PlanReplace(tooSmall, 500m, Today)).Should().Throw<LupexWallet.Debts.Domain.DebtsConflictException>();
    }

    [Fact]
    public void Projection_ExecutedSettledWithoutPayments_IdentityHolds_NothingExpected()
    {
        var loan = Created();

        var projection = LoanScheduleCalculator.Project(loan.OrderedSchedule(), loan.AmountToRepay.Amount, 200m, false, Today);

        projection.Items.Take(3).Should().OnlyContain(x => x.IsExecuted && x.ExecutedAmount == 500m && x.PaidAmount == 0m
            && x.RemainingAmount == 0m && x.Status == LoanScheduleItemProjectedStatus.Paid && !x.IsOverdue);
        projection.Items[3].PaidAmount.Should().Be(200m);
        projection.Items.Should().OnlyContain(x => x.PayableAmount == x.PaidAmount + x.ExecutedAmount + x.RemainingAmount + x.CancelledAmount);
        (projection.UnscheduledAmount, projection.UnscheduledRemaining, projection.OverpaidAmount).Should().Be((0m, 0m, 0m));

        var cancelled = LoanScheduleCalculator.Project(loan.OrderedSchedule(), loan.AmountToRepay.Amount, 0m, true, Today);
        cancelled.Items.Take(3).Should().OnlyContain(x => x.CancelledAmount == 0m && x.ExecutedAmount == 500m);
    }

    [Fact]
    public void Revision_IncludesTheExecutedFlag()
    {
        var loan = Created();
        var before = LoanScheduleRevision.Compute(loan, PaymentFacts.Empty);

        var schedule = (List<LoanScheduleEntry>)typeof(Loan).GetField("_schedule", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(loan)!;
        for (var i = 0; i < schedule.Count; i++)
        {
            schedule[i] = schedule[i] with { IsExecuted = false };
        }

        LoanScheduleRevision.Compute(loan, PaymentFacts.Empty).Should().NotBe(before);
    }

    [Fact]
    public void Dto_ShowsExecutedItems_AndTheExecutedAmount()
    {
        var loan = Created();

        var dto = DebtsDtoMapper.ToDto(loan, PaymentFacts.Empty, Today);

        dto.Schedule.Take(3).Should().OnlyContain(x => x.IsExecuted && x.Status == "Paid" && !x.CanChangeAmount && x.ChangeAmountUnavailableReason == "ItemExecuted");
        (dto.AmountToRepay, dto.PaidAmount, dto.ExecutedAmount, dto.RemainingAmount).Should().Be((6000m, 0m, 1500m, 4500m));
        dto.NextPayment!.Position.Should().Be(3);
    }

    [Fact]
    public void ScheduleView_ExecutedItems_TakeNoPartInPaymentsOrForecast()
    {
        var loan = Created();

        var view = LoanScheduleViewBuilder.Build(loan, "Банк", PaymentFacts.Empty, Today);

        view.Items.Take(3).Should().OnlyContain(x => x.IsExecuted && x.ExecutedAmount == 500m && x.RemainingAmount == 0m && x.PaidAmount == 0m && x.Status == "Paid");
        view.Items.Skip(3).Sum(x => x.RemainingAmount).Should().Be(4500m);
        (view.CountedPaid, view.UnscheduledRemaining).Should().Be((0m, 0m));
    }
}
