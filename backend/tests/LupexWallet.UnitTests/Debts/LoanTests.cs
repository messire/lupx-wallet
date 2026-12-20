using FluentAssertions;
using LupexWallet.Debts.Domain;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Debts;

/// <summary>Loan aggregate and its schedule rules (ADR-0010 §3, issue #8).</summary>
public sealed class LoanTests
{
    private static readonly CurrencyId Eur = new(Guid.NewGuid());
    private static readonly DateOnly Today = new(2026, 11, 14);

    private static Loan NewLoan(decimal monthly = 100m, int count = 12) =>
        LoanFixtures.New(Eur, monthly, new DateOnly(2026, 1, 1), count, "Автокредит");

    private static LoanScheduleEntry Item(int month, int day, decimal amount) => new(new DateOnly(2026, month, day), amount);

    [Fact]
    public void Evaluate_PaymentsCoverEarliestItemsFirst_StatusesDerived()
    {
        IReadOnlyList<LoanScheduleEntry> schedule = [Item(10, 1, 100m), Item(11, 1, 100m), Item(11, 14, 100m), Item(12, 1, 100m), Item(12, 15, 100m)];

        var states = LoanScheduleCalculator.Evaluate(schedule, countedPaid: 150m, Today);

        states.Select(s => s.Status).Should().Equal(
            LoanScheduleItemStatus.Paid,
            LoanScheduleItemStatus.Overdue,   // 50 of 100 paid, date in the past: overdue wins over partial
            LoanScheduleItemStatus.Expected,  // due today, nothing paid
            LoanScheduleItemStatus.Expected,
            LoanScheduleItemStatus.Expected);
        states[1].PaidAmount.Should().Be(50m);
        states[1].OutstandingAmount.Should().Be(50m);

        LoanScheduleCalculator.NextPayment(states)!.DueDate.Should().Be(new DateOnly(2026, 11, 1));
    }

    [Fact]
    public void Evaluate_PartialOnFutureItem_IsPartial()
    {
        var states = LoanScheduleCalculator.Evaluate([Item(12, 1, 100m)], countedPaid: 40m, Today);
        states.Single().Status.Should().Be(LoanScheduleItemStatus.Partial);
    }

    [Fact]
    public void Evaluate_AllPaid_NoNextPayment()
    {
        var states = LoanScheduleCalculator.Evaluate([Item(10, 1, 100m), Item(12, 1, 100m)], countedPaid: 250m, Today);
        states.Should().OnlyContain(s => s.Status == LoanScheduleItemStatus.Paid);
        LoanScheduleCalculator.NextPayment(states).Should().BeNull();
    }

    /// <summary>Acceptance #121: 500 × 12 → 12 items of 500, total 6000, remaining 6000; one save, the schedule in the event.</summary>
    [Fact]
    public void Create_FromMonthlyPaymentAndCount_BuildsScheduleAndTotal_Atomically()
    {
        var loan = Loan.Create(
            LoanId.New(), "  Банк  ", "Автокредит", Eur, new LoanScheduleTerms(500m, new DateOnly(2026, 1, 31), 12, null), DateOnly.MinValue);

        loan.Schedule.Should().HaveCount(12).And.OnlyContain(x => x.Amount == 500m);
        loan.Schedule.Select(x => x.Position).Should().Equal(Enumerable.Range(0, 12));
        loan.AmountToRepay.Amount.Should().Be(6000m);
        loan.RemainingAmount(0m).Amount.Should().Be(6000m);
        loan.StartDate.Should().Be(new DateOnly(2026, 1, 31), "без отдельной даты договора — дата первого платежа");
        loan.CreditorName.Should().Be("Банк", "кредитор хранится в кредите без краевых пробелов (#140)");
        loan.IsLegacy.Should().BeFalse();
        loan.DomainEvents.Should().ContainSingle().Which.Should().BeOfType<LoanCreated>().Which.Schedule.Should().HaveCount(12);
    }

    /// <summary>Issue #140: the creditor is a required name of 1–200 characters after trim.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_WithoutCreditorName_Throws(string? creditorName)
    {
        var act = () => Loan.Create(LoanId.New(), creditorName!, "x", Eur, new LoanScheduleTerms(500m, new DateOnly(2026, 1, 1), 1, null), DateOnly.MinValue);
        act.Should().Throw<LoanCreditorNameInvalidException>();
    }

    [Fact]
    public void CreditorName_Of200CharactersIsAccepted_201IsRejected_OnCreateAndUpdate()
    {
        var loan = Loan.Create(
            LoanId.New(), " " + new string('Б', 200) + " ", "x", Eur, new LoanScheduleTerms(500m, new DateOnly(2026, 1, 1), 1, null), DateOnly.MinValue);
        loan.CreditorName.Should().HaveLength(200);

        var create = () => Loan.Create(LoanId.New(), new string('Б', 201), "x", Eur, new LoanScheduleTerms(500m, new DateOnly(2026, 1, 1), 1, null), DateOnly.MinValue);
        create.Should().Throw<LoanCreditorNameInvalidException>();
        var update = () => loan.UpdateDetails(new string('Б', 201), "x", null);
        update.Should().Throw<LoanCreditorNameInvalidException>();
        var empty = () => loan.UpdateDetails(" ", "x", null);
        empty.Should().Throw<LoanCreditorNameInvalidException>();
        loan.CreditorName.Should().HaveLength(200, "отклонённое изменение ничего не меняет");
    }

    [Fact]
    public void Create_And_Update_KeepTheLoanNameRule()
    {
        var create = () => Loan.Create(LoanId.New(), "Банк", "  ", Eur, new LoanScheduleTerms(500m, new DateOnly(2026, 1, 1), 1, null), DateOnly.MinValue);
        create.Should().Throw<DebtsNameRequiredException>();

        var loan = Loan.Create(LoanId.New(), "Банк", "  Ипотека ", Eur, new LoanScheduleTerms(500m, new DateOnly(2026, 1, 1), 1, null), DateOnly.MinValue);
        loan.Name.Should().Be("Ипотека");
        var update = () => loan.UpdateDetails("Банк", "", null);
        update.Should().Throw<DebtsNameRequiredException>();
    }

    [Fact]
    public void Create_InvalidTerms_Throws_NoLoan()
    {
        var act = () => Loan.Create(LoanId.New(), "Банк", "x", Eur, new LoanScheduleTerms(500m, new DateOnly(2026, 1, 1), 0, null), DateOnly.MinValue);
        act.Should().Throw<LoanScheduleGenerationCountOutOfRangeException>();
    }

    [Fact]
    public void UpdateDetails_DoesNotTouchScheduleOrTotal_StartDateOptional()
    {
        var loan = NewLoan(500m, 12);
        var start = loan.StartDate;

        loan.UpdateDetails("Банк", "Новое имя", null);

        loan.StartDate.Should().Be(start);
        loan.AmountToRepay.Amount.Should().Be(6000m);
        loan.Schedule.Should().HaveCount(12);
        loan.DomainEvents.OfType<LoanScheduleChanged>().Should().BeEmpty();
    }

    [Fact]
    public void ReplaceSchedule_KeepsEnteredOrderForSameDate_RaisesScheduleChanged_TotalFollows()
    {
        var loan = NewLoan(100m, 1);
        loan.ClearDomainEvents();
        loan.ReplaceSchedule(
            [new LoanScheduleItemInput(null, new DateOnly(2026, 5, 1), 20m), new LoanScheduleItemInput(null, new DateOnly(2026, 4, 1), 10m),
             new LoanScheduleItemInput(null, new DateOnly(2026, 5, 1), 30m)],
            0m, Today, acceptLegacyReconciliation: false);

        loan.OrderedSchedule().Select(x => x.Amount).Should().Equal(10m, 20m, 30m);
        loan.Schedule.Select(x => x.Position).Should().BeEquivalentTo([1, 2, 3], "new items take positions after the current maximum");
        loan.AmountToRepay.Amount.Should().Be(60m);
        var changed = loan.DomainEvents.Should().ContainSingle().Which.Should().BeOfType<LoanScheduleChanged>().Subject;
        changed.PreviousSchedule.Should().ContainSingle();
        changed.NewSchedule.Should().HaveCount(3);
        loan.Invoking(l => l.ReplaceSchedule([new LoanScheduleItemInput(null, Today, 0m)], 0m, Today, false))
            .Should().Throw<LoanScheduleItemAmountMustBePositiveException>();
        loan.Invoking(l => l.ReplaceSchedule([], 0m, Today, false)).Should().Throw<LoanScheduleEmptyException>();
    }

    [Fact]
    public void RecordPayment_ValidatesRemainingCurrencyAndStatus()
    {
        var loan = NewLoan(500m, 1);
        var walletId = WalletId.New();

        loan.RecordPayment(OperationId.New(), walletId, new Money(200m, Eur), Today, countedPaid: 0m);
        loan.DomainEvents.OfType<LoanPaymentRecorded>().Should().ContainSingle(e => e.WalletId == walletId && e.Amount.Amount == 200m);

        loan.Invoking(l => l.RecordPayment(OperationId.New(), walletId, new Money(301m, Eur), Today, 200m))
            .Should().Throw<PaymentExceedsRemainingException>();
        loan.Invoking(l => l.RecordPayment(OperationId.New(), walletId, new Money(1m, new CurrencyId(Guid.NewGuid())), Today, 200m))
            .Should().Throw<PaymentCurrencyMismatchException>();

        loan.Status(500m).Should().Be(ObligationStatus.Repaid);
        loan.Invoking(l => l.EnsureCanBeDeleted()).Should().Throw<LoanHasPaymentsException>();

        loan.Cancel();
        loan.Invoking(l => l.ReplaceSchedule([new LoanScheduleItemInput(0, Today, 500m)], 0m, Today, false)).Should().Throw<LoanNotActiveException>();
        loan.Invoking(l => l.RecordPayment(OperationId.New(), walletId, new Money(1m, Eur), Today, 0m)).Should().Throw<LoanNotActiveException>();
        loan.Status(0m).Should().Be(ObligationStatus.Cancelled);
    }

    // ---- R1b (ADR-0020 §2): the default payment wallet and the expense type of a loan ----

    [Fact]
    public void Create_and_UpdateDetails_store_the_default_wallet_and_the_expense_type_full_replacement()
    {
        var wallet = WalletId.New();
        var type = OperationTypeId.New();
        var loan = Loan.Create(LoanId.New(), "Банк", "Ипотека", Eur, new LoanScheduleTerms(1000m, new DateOnly(2026, 1, 1), 1, null), DateOnly.MinValue, wallet, type);
        (loan.DefaultWalletId, loan.ExpenseOperationTypeId).Should().Be(((WalletId?)wallet, (OperationTypeId?)type));

        loan.UpdateDetails(loan.CreditorName, loan.Name, loan.StartDate);

        (loan.DefaultWalletId, loan.ExpenseOperationTypeId).Should().Be(((WalletId?)null, (OperationTypeId?)null), "PATCH кредита — полная замена");
    }

    [Fact]
    public void UnlinkDefaultWallet_clears_it_once()
    {
        var loan = Loan.Create(LoanId.New(), "Банк", "Ипотека", Eur, new LoanScheduleTerms(1000m, new DateOnly(2026, 1, 1), 1, null), DateOnly.MinValue, WalletId.New());
        loan.ClearDomainEvents();

        loan.UnlinkDefaultWallet();
        loan.UnlinkDefaultWallet();

        loan.DefaultWalletId.Should().BeNull();
        loan.DomainEvents.Should().ContainSingle().Which.Should().BeOfType<LoanUpdated>();
    }
}
