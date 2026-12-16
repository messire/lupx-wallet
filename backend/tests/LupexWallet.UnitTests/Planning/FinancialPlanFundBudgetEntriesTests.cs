using FluentAssertions;
using LupexWallet.Planning.Domain;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Planning;

/// <summary>
/// #126/#127 (ADR-0027): the plan items DebtRepayment (one shared debt budget a month) and GoalSaving (a goal fund) — amount ≥ 0
/// (0 — the month is skipped) in their own currency, a month override over the template, one debt repayment item a month, a goal
/// never together with its legacy fund reference.
/// </summary>
public sealed class FinancialPlanFundBudgetEntriesTests
{
    private static readonly CurrencyId Usd = CurrencyId.New();
    private static readonly Guid Eur = Guid.NewGuid();
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly AsOf = new(2026, 12, 13);
    private static readonly Guid DebtKey = Guid.NewGuid();
    private static readonly Guid GoalFund = Guid.NewGuid();

    private static FinancialPlan Plan() => FinancialPlan.Create(
        FinancialPlanId.New(), "План", new DateOnly(2026, 12, 1), new DateOnly(2027, 5, 31), Usd, FinancialPlanScope.SpendableIncluded, AsOf, Now);

    private static FinancialPlanEntry Debts(decimal? amount, Guid? key = null, Guid? currency = null) =>
        new(FinancialPlanItemKind.DebtRepayment, key ?? DebtKey, Amount: amount, CurrencyId: currency ?? Usd.Value);

    private static FinancialPlanEntry Saving(decimal amount) =>
        new(FinancialPlanItemKind.GoalSaving, GoalFund, Amount: amount, CurrencyId: Usd.Value);

    [Fact]
    public void Template_debt_repayment_applies_to_every_open_month_and_a_month_override_wins()
    {
        var plan = Plan();
        plan.SetTemplate([Debts(100m)], AsOf, Now);
        plan.SetMonth(new DateOnly(2027, 2, 1), [Debts(300m, currency: Eur)], AsOf, Now);

        plan.Resolve(new DateOnly(2027, 1, 1)).Entries.Single().Amount.Should().Be(100m);
        plan.Resolve(new DateOnly(2027, 2, 1)).Entries.Single().Should().Match<FinancialPlanEntry>(e => e.Amount == 300m && e.CurrencyId == Eur);
        plan.Resolve(new DateOnly(2027, 3, 1)).Entries.Single().Amount.Should().Be(100m);
    }

    [Fact]
    public void Zero_is_a_skipped_month_not_an_error()
    {
        var plan = Plan();

        plan.SetTemplate([Debts(100m)], AsOf, Now);
        plan.SetMonth(new DateOnly(2027, 1, 1), [Debts(0m)], AsOf, Now).Should().BeTrue();

        plan.Resolve(new DateOnly(2027, 1, 1)).Entries.Single().Amount.Should().Be(0m);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(-1)]
    public void Missing_or_negative_amount_is_rejected(int? amount)
    {
        var act = () => Plan().SetTemplate([Debts(amount)], AsOf, Now);

        act.Should().Throw<FinancialPlanEntryInvalidException>();
    }

    [Fact]
    public void Currency_is_required_and_a_name_or_types_are_not_taken()
    {
        var plan = Plan();

        ((Action)(() => plan.SetTemplate([new FinancialPlanEntry(FinancialPlanItemKind.GoalSaving, GoalFund, Amount: 10m)], AsOf, Now)))
            .Should().Throw<FinancialPlanEntryInvalidException>();
        ((Action)(() => plan.SetTemplate([Debts(10m) with { Name = "x" }], AsOf, Now)))
            .Should().Throw<FinancialPlanEntryInvalidException>();
        ((Action)(() => plan.SetTemplate([new FinancialPlanEntry(FinancialPlanItemKind.Fund, GoalFund, CurrencyId: Usd.Value)], AsOf, Now)))
            .Should().Throw<FinancialPlanEntryInvalidException>("a link never carries a currency");
    }

    [Fact]
    public void Two_debt_repayment_items_in_one_month_are_rejected_and_nothing_changes()
    {
        var plan = Plan();
        plan.SetTemplate([Debts(100m)], AsOf, Now);
        var version = plan.Version;

        var act = () => plan.SetMonth(new DateOnly(2027, 1, 1), [Debts(50m, key: Guid.NewGuid())], AsOf, Now);

        act.Should().Throw<FinancialPlanEntryInvalidException>().WithMessage("*Погашение долгов*");
        plan.Version.Should().Be(version);
    }

    [Fact]
    public void A_goal_saving_and_the_legacy_fund_reference_of_the_same_goal_are_rejected()
    {
        var act = () => Plan().SetTemplate([Saving(100m), new FinancialPlanEntry(FinancialPlanItemKind.Fund, GoalFund)], AsOf, Now);

        act.Should().Throw<FinancialPlanEntryInvalidException>();
    }

    [Fact]
    public void Same_amount_and_currency_is_a_no_op_another_currency_is_a_change()
    {
        var plan = Plan();
        plan.SetTemplate([Debts(100m)], AsOf, Now);

        plan.SetTemplate([Debts(100m)], AsOf, Now).Should().BeFalse();
        plan.SetTemplate([Debts(100m, currency: Eur)], AsOf, Now).Should().BeTrue();
    }
}
