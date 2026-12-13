using FluentAssertions;
using LupexWallet.Planning.Domain;
using LupexWallet.SharedKernel;
using Xunit;
using static LupexWallet.UnitTests.Planning.PlanningTestData;

namespace LupexWallet.UnitTests.Planning;

/// <summary>R1b (ADR-0020 §2): explicit links of a planned expense to a loan (with a state) and to a fund goal.</summary>
public sealed class PlannedTransactionLinksTests
{
    [Fact]
    public void SetLoanLink_StoresTheStateAndRaisesTheEvent_NoOpRaisesNothing()
    {
        var plan = Monthly(D(2026, 12, 20));
        plan.ClearDomainEvents();
        var loan = LoanId.New();

        plan.SetLoanLink(loan, LoanLinkState.Pending);
        plan.SetLoanLink(loan, LoanLinkState.Pending);

        (plan.LoanId, plan.LoanLinkState, plan.RepresentsLoan).Should().Be((loan, LoanLinkState.Pending, false));
        plan.DomainEvents.Should().ContainSingle().Which.Should().BeOfType<PlannedTransactionLoanLinkChanged>();

        plan.SetLoanLink(loan, LoanLinkState.Confirmed);
        plan.RepresentsLoan.Should().BeTrue();
    }

    [Fact]
    public void Income_plan_cannot_be_linked()
    {
        var plan = Monthly(D(2026, 12, 20), direction: PlannedDirection.Income);

        FluentActions.Invoking(() => plan.SetLoanLink(LoanId.New(), LoanLinkState.Pending)).Should().Throw<PlannedLinkRequiresExpenseException>();
        FluentActions.Invoking(() => plan.SetFundLink(FundId.New())).Should().Throw<PlannedLinkRequiresExpenseException>();
    }

    [Fact]
    public void Linked_plan_cannot_become_an_income()
    {
        var plan = Monthly(D(2026, 12, 20));
        plan.SetFundLink(FundId.New());

        FluentActions.Invoking(() => plan.Update(
                plan.OperationTypeId, PlannedDirection.Income, 100m, plan.CurrencyId, null, null, plan.StartDate, plan.Recurrence))
            .Should().Throw<PlannedLinkRequiresExpenseException>();
    }

    [Theory]
    [InlineData(LoanLinkState.Pending)]
    [InlineData(LoanLinkState.Confirmed)]
    public void Fund_link_and_an_active_loan_link_exclude_each_other(LoanLinkState state)
    {
        var withFund = Monthly(D(2026, 12, 20));
        withFund.SetFundLink(FundId.New());
        FluentActions.Invoking(() => withFund.SetLoanLink(LoanId.New(), state)).Should().Throw<PlannedLinkConflictException>();

        var withLoan = Monthly(D(2026, 12, 20));
        withLoan.SetLoanLink(LoanId.New(), state);
        FluentActions.Invoking(() => withLoan.SetFundLink(FundId.New())).Should().Throw<PlannedLinkConflictException>();
    }

    [Theory]
    [InlineData(LoanLinkState.Rejected)]
    [InlineData(LoanLinkState.Independent)]
    public void Rejected_or_independent_loan_link_allows_a_fund_link(LoanLinkState state)
    {
        var plan = Monthly(D(2026, 12, 20));
        plan.SetLoanLink(LoanId.New(), state);

        plan.SetFundLink(FundId.New());

        plan.FundId.Should().NotBeNull();
    }

    [Fact]
    public void Confirmed_plan_cannot_be_executed_on_its_own_and_other_states_can()
    {
        var plan = Monthly(D(2026, 12, 20));
        plan.SetLoanLink(LoanId.New(), LoanLinkState.Confirmed);
        FluentActions.Invoking(() => plan.EnsureCanExecute(Current(plan, D(2026, 12, 20))))
            .Should().Throw<PlannedLinkedToLoanExecutionException>();

        plan.SetLoanLink(plan.LoanId!.Value, LoanLinkState.Rejected);
        FluentActions.Invoking(() => plan.EnsureCanExecute(Current(plan, D(2026, 12, 20)))).Should().NotThrow();
    }

    [Fact]
    public void RemoveLinks_ClearTheLinksAndAreIdempotent()
    {
        var plan = Monthly(D(2026, 12, 20));
        plan.SetLoanLink(LoanId.New(), LoanLinkState.Independent);
        plan.SetFundLink(FundId.New());
        plan.ClearDomainEvents();

        plan.RemoveLoanLink();
        plan.RemoveFundLink();
        plan.RemoveLoanLink();
        plan.RemoveFundLink();

        (plan.LoanId, plan.LoanLinkState, plan.FundId).Should().Be(((LoanId?)null, (LoanLinkState?)null, (FundId?)null));
        plan.DomainEvents.Should().HaveCount(2);
    }

    [Fact]
    public void Finished_plan_cannot_get_a_new_link()
    {
        var plan = Monthly(D(2026, 12, 20));
        plan.Finish();

        FluentActions.Invoking(() => plan.SetLoanLink(LoanId.New(), LoanLinkState.Pending)).Should().Throw<Exception>();
        FluentActions.Invoking(() => plan.SetFundLink(FundId.New())).Should().Throw<Exception>();
    }
}
