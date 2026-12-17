using FluentAssertions;
using LupexWallet.Funds.Domain;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Funds;

/// <summary>#125 (ADR-0027): the explicit fund type — Goal (no creditor), Debt (no loan link), Unclassified only for the old funds.</summary>
public sealed class FundKindTests
{
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly DateOnly Today = new(2026, 12, 16);

    private static Fund Create(FundKind kind, string? creditor = null, Guid? loanId = null) =>
        Fund.Create(FundId.New(), "Фонд", 100m, Usd, creditor, Today, loanId, today: Today, kind: kind);

    [Fact]
    public void A_fund_without_a_type_is_unclassified_and_its_journal_is_complete_from_its_start()
    {
        var fund = Fund.Create(FundId.New(), "Старый", 100m, Usd, null, null, null, today: Today);

        fund.Kind.Should().Be(FundKind.Unclassified);
        fund.ReserveJournalFrom.Should().BeNull("a new fund is journaled from its start");
        fund.IsQueuedDebt.Should().BeFalse();
    }

    [Fact]
    public void A_debt_with_a_creditor_is_a_queued_debt()
    {
        var fund = Create(FundKind.Debt, creditor: "Иван");

        (fund.Kind, fund.CreditorName, fund.IsQueuedDebt).Should().Be((FundKind.Debt, "Иван", true));
    }

    [Fact]
    public void A_goal_with_a_creditor_is_rejected()
    {
        var act = () => Create(FundKind.Goal, creditor: "Иван");

        act.Should().Throw<FundKindInvalidException>();
    }

    [Fact]
    public void A_debt_linked_to_a_loan_is_rejected()
    {
        var act = () => Create(FundKind.Debt, loanId: Guid.NewGuid());

        act.Should().Throw<FundKindInvalidException>();
    }

    [Fact]
    public void An_undefined_type_is_rejected()
    {
        var act = () => Create((FundKind)42);

        act.Should().Throw<FundKindInvalidException>();
    }

    [Fact]
    public void An_unclassified_fund_gets_a_type_and_never_goes_back()
    {
        var fund = Fund.Create(FundId.New(), "Старый", 100m, Usd, "Иван", null, null, today: Today);

        fund.Update("Старый", 100m, Usd, "Иван", null, null, today: Today, kind: FundKind.Debt);
        fund.Kind.Should().Be(FundKind.Debt);

        var back = () => fund.Update("Старый", 100m, Usd, "Иван", null, null, today: Today, kind: FundKind.Unclassified);
        back.Should().Throw<FundKindInvalidException>();
        fund.Kind.Should().Be(FundKind.Debt);
    }

    [Fact]
    public void An_omitted_type_keeps_the_current_one()
    {
        var fund = Create(FundKind.Goal);

        fund.Update("Новое имя", 200m, Usd, null, Today, null, today: Today);

        fund.Kind.Should().Be(FundKind.Goal);
    }

    [Fact]
    public void A_legacy_loan_linked_fund_cannot_become_a_debt()
    {
        var loanId = Guid.NewGuid();
        var fund = Fund.Create(FundId.New(), "На кредит", 100m, Usd, null, null, loanId, today: Today);

        var act = () => fund.Update("На кредит", 100m, Usd, null, null, loanId, today: Today, kind: FundKind.Debt);

        act.Should().Throw<FundKindInvalidException>();
        fund.Update("На кредит", 100m, Usd, null, null, loanId, today: Today, kind: FundKind.Goal);
        (fund.Kind, fund.LinkedLoanId, fund.IsQueuedDebt).Should().Be((FundKind.Goal, (Guid?)loanId, false));
    }

    [Fact]
    public void A_closed_debt_is_not_in_the_queue()
    {
        var fund = Create(FundKind.Debt);

        fund.Close();

        fund.IsQueuedDebt.Should().BeFalse();
    }
}
