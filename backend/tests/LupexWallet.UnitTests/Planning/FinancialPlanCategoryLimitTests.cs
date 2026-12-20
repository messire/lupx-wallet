using FluentAssertions;
using LupexWallet.Planning.Domain;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Planning;

/// <summary>
/// Issue #143 (ADR-0030): the amount of a category limit is the plan's own — the override of the month, then the template; an
/// absent amount is not a 0; a change of the template keeps the overrides; a month goes back to the template.
/// Plan: January–December 2027, asOf 2026-12-13 (every month is open).
/// </summary>
public sealed class FinancialPlanCategoryLimitTests
{
    private static readonly CurrencyId Usd = CurrencyId.New();
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly AsOf = new(2026, 12, 13);
    private static readonly Guid Category = Guid.NewGuid();
    private static readonly DateOnly Jan = new(2027, 1, 1);
    private static readonly DateOnly Feb = new(2027, 2, 1);

    private static FinancialPlan Year() =>
        FinancialPlan.Create(FinancialPlanId.New(), "План 2027", Jan, new DateOnly(2027, 12, 31), Usd, FinancialPlanScope.SpendableIncluded, AsOf, Now);

    private static FinancialPlanEntry Limit(decimal? amount, Guid? currency = null) =>
        new(FinancialPlanItemKind.BudgetCategory, Category, Amount: amount, CurrencyId: currency);

    private static decimal? Amount(FinancialPlan plan, DateOnly month) => plan.Resolve(month).Entries.Single().Amount;

    private static decimal Total(FinancialPlan plan) => plan.ResolveAll().Sum(m => m.Entries.Single().Amount ?? 0m);

    [Fact]
    public void Template_100_gives_100_in_each_of_the_12_months_that_is_1200()
    {
        var plan = Year();
        plan.SetTemplate([Limit(100m)], AsOf, Now);

        plan.ResolveAll().Should().HaveCount(12).And.OnlyContain(m => m.Entries.Single().Amount == 100m);
        Total(plan).Should().Be(1200m);
        plan.TemplateEntryCount.Should().Be(1, "one entry, not one per month");
    }

    [Fact]
    public void Override_of_a_month_wins_a_template_change_keeps_it_and_a_reset_returns_the_template()
    {
        var plan = Year();
        plan.SetTemplate([Limit(100m)], AsOf, Now);

        plan.SetMonth(Feb, [Limit(150m)], AsOf, Now);
        Amount(plan, Feb).Should().Be(150m);
        Total(plan).Should().Be(1250m);
        plan.IsOverridden(Feb, (FinancialPlanItemKind.BudgetCategory, Category)).Should().BeTrue();
        plan.IsOverridden(Jan, (FinancialPlanItemKind.BudgetCategory, Category)).Should().BeFalse();

        plan.SetTemplate([Limit(120m)], AsOf, Now);
        Amount(plan, Feb).Should().Be(150m, "the exception of the month survives a change of the template");
        Amount(plan, Jan).Should().Be(120m);
        Total(plan).Should().Be(1470m);

        plan.SetMonth(Feb, [], AsOf, Now);
        Amount(plan, Feb).Should().Be(120m);
        plan.IsOverridden(Feb, (FinancialPlanItemKind.BudgetCategory, Category)).Should().BeFalse();
        Total(plan).Should().Be(1440m);
    }

    [Fact]
    public void Explicit_zero_of_a_month_is_an_override_and_no_amount_is_not_a_zero()
    {
        var plan = Year();
        plan.SetTemplate([Limit(100m)], AsOf, Now);
        plan.SetMonth(Feb, [Limit(0m)], AsOf, Now);

        Amount(plan, Feb).Should().Be(0m);
        plan.IsOverridden(Feb, (FinancialPlanItemKind.BudgetCategory, Category)).Should().BeTrue();

        var legacy = Year();
        legacy.SetTemplate([Limit(null)], AsOf, Now);
        Amount(legacy, Feb).Should().BeNull("a link without an amount has none — not 0");
    }

    [Fact]
    public void Legacy_link_with_january_100_keeps_it_and_a_template_of_100_fills_the_other_months()
    {
        // #143 п. 3: a plan made before it — the link without an amount, January carried over as its own value.
        var plan = Year();
        plan.SetTemplate([Limit(null)], AsOf, Now);
        plan.SetMonth(Jan, [Limit(100m)], AsOf, Now);

        Amount(plan, Jan).Should().Be(100m);
        plan.ResolveAll().Where(m => m.Month != Jan).Should().OnlyContain(m => m.Entries.Single().Amount == null);

        plan.SetTemplate([Limit(100m)], AsOf, Now);
        plan.ResolveAll().Should().OnlyContain(m => m.Entries.Single().Amount == 100m);
        plan.IsOverridden(Jan, (FinancialPlanItemKind.BudgetCategory, Category)).Should().BeTrue();
    }

    [Fact]
    public void Override_without_an_amount_does_not_block_the_template()
    {
        // A link added to one month before #143 (no amount): once the template has an amount, the month inherits it.
        var plan = Year();
        plan.SetMonth(Feb, [Limit(null)], AsOf, Now);
        Amount(plan, Feb).Should().BeNull();
        plan.IsOverridden(Feb, (FinancialPlanItemKind.BudgetCategory, Category)).Should().BeTrue("the month adds the entry");

        plan.SetTemplate([Limit(100m)], AsOf, Now);
        Amount(plan, Feb).Should().Be(100m);
        plan.IsOverridden(Feb, (FinancialPlanItemKind.BudgetCategory, Category)).Should().BeFalse("the amount is the template's");
    }

    [Fact]
    public void Closed_month_keeps_the_amount_it_had()
    {
        var plan = Year();
        plan.SetTemplate([Limit(100m)], AsOf, Now);
        plan.SetTemplate([Limit(120m)], new DateOnly(2027, 3, 10), Now);

        Amount(plan, Jan).Should().Be(100m);
        Amount(plan, Feb).Should().Be(100m);
        Amount(plan, new DateOnly(2027, 3, 1)).Should().Be(120m);
        plan.LatestTemplate().Single().Amount.Should().Be(120m);
    }

    [Fact]
    public void Negative_amount_name_types_or_a_foreign_currency_are_rejected()
    {
        var plan = Year();

        FluentActions.Invoking(() => plan.SetTemplate([Limit(-1m)], AsOf, Now)).Should().Throw<FinancialPlanEntryInvalidException>();
        FluentActions.Invoking(() => plan.SetTemplate([Limit(100m) with { Name = "Еда" }], AsOf, Now)).Should().Throw<FinancialPlanEntryInvalidException>();
        FluentActions.Invoking(() => plan.SetTemplate([Limit(100m) with { OperationTypeIds = [Guid.NewGuid()] }], AsOf, Now))
            .Should().Throw<FinancialPlanEntryInvalidException>();
        FluentActions.Invoking(() => plan.SetTemplate([Limit(100m, Guid.NewGuid())], AsOf, Now)).Should().Throw<FinancialPlanEntryInvalidException>();
        FluentActions.Invoking(() => plan.SetMonth(Feb, [Limit(100m, Guid.NewGuid())], AsOf, Now)).Should().Throw<FinancialPlanEntryInvalidException>();
        FluentActions.Invoking(() => plan.SetMonth(Feb, [Limit(null, Guid.NewGuid())], AsOf, Now)).Should().Throw<FinancialPlanEntryInvalidException>();
    }
}
