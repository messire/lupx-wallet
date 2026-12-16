using FluentAssertions;
using LupexWallet.Planning.Domain;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Planning;

/// <summary>
/// R4 (issue #80, ADR-0020 §5): numeric oracles of the FinancialPlan aggregate — period of 1–12 full months (366 days with a leap
/// year), template versioned by month with closed months unchanged, override over template, one entry per regular source,
/// overlapping assignments, lifecycle and optimistic concurrency.
/// </summary>
public sealed class FinancialPlanTests
{
    private static readonly CurrencyId Usd = CurrencyId.New();
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly AsOf = new(2026, 12, 13);
    private static readonly Guid Food = Guid.NewGuid();
    private static readonly Guid Cafe = Guid.NewGuid();
    private static readonly Guid Rent = Guid.NewGuid();

    private static DateOnly D(int year, int month, int day) => new(year, month, day);

    private static FinancialPlan Create(DateOnly from, DateOnly to, DateOnly? asOf = null) =>
        FinancialPlan.Create(FinancialPlanId.New(), "План 2027", from, to, Usd, FinancialPlanScope.SpendableIncluded, asOf ?? AsOf, Now);

    private static FinancialPlan Year() => Create(D(2026, 12, 1), D(2027, 11, 30));

    private static FinancialPlanEntry Everyday(Guid key, decimal amount, params Guid[] types) =>
        new(FinancialPlanItemKind.Everyday, key, "Еда", amount, types);

    // ---- Period: 1–12 full calendar months, ≤ 366 days ----

    [Fact]
    public void Leap_year_of_twelve_months_is_366_days_inclusive_and_accepted()
    {
        var plan = Create(D(2028, 1, 1), D(2028, 12, 31), asOf: D(2027, 6, 1));

        (plan.PeriodTo.DayNumber - plan.PeriodFrom.DayNumber + 1).Should().Be(366);
        plan.Months().Should().HaveCount(12);
    }

    [Fact]
    public void Twelve_months_across_a_leap_february_are_366_days_and_accepted()
    {
        var plan = Create(D(2028, 2, 1), D(2029, 1, 31), asOf: D(2027, 6, 1));

        (plan.PeriodTo.DayNumber - plan.PeriodFrom.DayNumber + 1).Should().Be(366);
    }

    [Fact]
    public void One_month_leap_february_is_29_days()
    {
        var plan = Create(D(2028, 2, 1), D(2028, 2, 29), asOf: D(2027, 6, 1));

        plan.Months().Should().Equal(D(2028, 2, 1));
    }

    [Theory]
    [InlineData("2027-01-01", "2028-01-31")] // 13 months
    [InlineData("2027-03-01", "2027-02-28")] // from after to
    [InlineData("2027-01-02", "2027-01-31")] // not the first day of a month
    [InlineData("2027-01-01", "2027-01-30")] // not the last day of a month
    public void Invalid_periods_are_rejected(string from, string to)
    {
        var act = () => Create(DateOnly.Parse(from), DateOnly.Parse(to));

        act.Should().Throw<FinancialPlanPeriodInvalidException>();
    }

    [Fact]
    public void End_beyond_asOf_plus_731_days_is_rejected()
    {
        var act = () => Create(D(2028, 12, 1), D(2028, 12, 31));

        act.Should().Throw<FinancialPlanPeriodInvalidException>().WithMessage("*731*");
    }

    // ---- Template / override ----

    [Fact]
    public void A_regular_source_is_one_template_entry_for_all_twelve_months()
    {
        var plan = Year();
        plan.SetTemplate([new FinancialPlanEntry(FinancialPlanItemKind.PlannedTransaction, Rent)], AsOf, Now);

        plan.TemplateEntryCount.Should().Be(1);
        plan.ResolveAll().Should().HaveCount(12).And.OnlyContain(m => m.Entries.Count == 1 && m.Entries[0].SourceId == Rent);
    }

    [Fact]
    public void Override_wins_over_template_only_in_its_month()
    {
        var key = Guid.NewGuid();
        var plan = Year();
        plan.SetTemplate([Everyday(key, 600m, Food)], AsOf, Now);
        plan.SetMonth(D(2027, 1, 1), [Everyday(key, 800m, Food)], AsOf, Now);

        plan.Resolve(D(2027, 1, 1)).Entries.Single().Amount.Should().Be(800m);
        plan.Resolve(D(2027, 2, 1)).Entries.Single().Amount.Should().Be(600m);
        plan.Resolve(D(2026, 12, 1)).Entries.Single().Amount.Should().Be(600m);
        plan.TemplateEntryCount.Should().Be(1);
    }

    [Fact]
    public void Excluded_override_removes_the_source_from_that_month_only()
    {
        var plan = Year();
        plan.SetTemplate([new FinancialPlanEntry(FinancialPlanItemKind.PlannedTransaction, Rent)], AsOf, Now);
        plan.SetMonth(D(2027, 3, 1), [new FinancialPlanEntry(FinancialPlanItemKind.PlannedTransaction, Rent, Excluded: true)], AsOf, Now);

        plan.Resolve(D(2027, 3, 1)).Entries.Should().BeEmpty();
        plan.Resolve(D(2027, 4, 1)).Entries.Should().ContainSingle();
    }

    [Fact]
    public void Template_change_in_february_changes_february_on_and_keeps_closed_months()
    {
        var key = Guid.NewGuid();
        var plan = Year();
        plan.SetTemplate([Everyday(key, 600m, Food)], AsOf, Now);

        // 10 February 2027: December and January are closed.
        var february = D(2027, 2, 10);
        plan.SetTemplate([Everyday(key, 700m, Food)], february, Now);

        plan.Resolve(D(2026, 12, 1)).Entries.Single().Amount.Should().Be(600m);
        plan.Resolve(D(2027, 1, 1)).Entries.Single().Amount.Should().Be(600m);
        plan.Resolve(D(2027, 2, 1)).Entries.Single().Amount.Should().Be(700m);
        plan.Resolve(D(2027, 11, 1)).Entries.Single().Amount.Should().Be(700m);
        plan.TemplateEntryCount.Should().Be(2);
        plan.WorkingTemplate(february).Single().Amount.Should().Be(700m);
    }

    [Fact]
    public void Removing_a_template_entry_keeps_it_in_closed_months()
    {
        var plan = Year();
        plan.SetTemplate([new FinancialPlanEntry(FinancialPlanItemKind.Loan, Rent)], AsOf, Now);

        plan.SetTemplate([], D(2027, 3, 5), Now);

        plan.Resolve(D(2027, 2, 1)).Entries.Should().ContainSingle();
        plan.Resolve(D(2027, 3, 1)).Entries.Should().BeEmpty();
    }

    [Fact]
    public void Unchanged_template_changes_nothing_and_keeps_the_version()
    {
        var key = Guid.NewGuid();
        var plan = Year();
        plan.SetTemplate([Everyday(key, 600m, Food, Cafe)], AsOf, Now);
        var version = plan.Version;
        plan.ClearDomainEvents();

        plan.SetTemplate([Everyday(key, 600m, Cafe, Food)], AsOf, Now);

        plan.Version.Should().Be(version);
        plan.DomainEvents.Should().BeEmpty();
    }

    [Fact]
    public void A_closed_month_cannot_be_overridden()
    {
        var plan = Year();

        var act = () => plan.SetMonth(D(2026, 12, 1), [], D(2027, 1, 5), Now);

        act.Should().Throw<FinancialPlanMonthClosedException>();
    }

    [Fact]
    public void Template_of_a_fully_closed_plan_cannot_change()
    {
        var plan = Create(D(2026, 12, 1), D(2026, 12, 31));

        var act = () => plan.SetTemplate([], D(2027, 1, 2), Now);

        act.Should().Throw<FinancialPlanMonthClosedException>();
    }

    [Theory]
    [InlineData(FinancialPlanItemKind.Everyday, null, "Еда", 0)]
    [InlineData(FinancialPlanItemKind.Everyday, 100, "", 1)]
    [InlineData(FinancialPlanItemKind.Everyday, 100, "Еда", 0)]
    [InlineData(FinancialPlanItemKind.Loan, 100, null, 0)]
    public void Invalid_entries_are_rejected(FinancialPlanItemKind kind, int? amount, string? name, int types)
    {
        var plan = Year();
        var entry = new FinancialPlanEntry(kind, Guid.NewGuid(), name, amount, types > 0 ? [Food] : []);

        var act = () => plan.SetTemplate([entry], AsOf, Now);

        act.Should().Throw<FinancialPlanEntryInvalidException>();
    }

    [Fact]
    public void A_source_twice_and_excluded_in_the_template_are_rejected()
    {
        var plan = Year();
        var twice = () => plan.SetTemplate(
            [new FinancialPlanEntry(FinancialPlanItemKind.Fund, Rent), new FinancialPlanEntry(FinancialPlanItemKind.Fund, Rent)], AsOf, Now);
        var excluded = () => plan.SetTemplate([new FinancialPlanEntry(FinancialPlanItemKind.Fund, Rent, Excluded: true)], AsOf, Now);

        twice.Should().Throw<FinancialPlanEntryInvalidException>();
        excluded.Should().Throw<FinancialPlanEntryInvalidException>();
    }

    // ---- Overlapping assignments (one limit once) ----

    [Fact]
    public void Two_everyday_assignments_with_a_common_type_overlap()
    {
        var month = new FinancialPlanMonth(D(2027, 1, 1),
        [
            Everyday(Guid.NewGuid(), 600m, Food, Cafe),
            new FinancialPlanEntry(FinancialPlanItemKind.Everyday, Guid.NewGuid(), "Кафе", 200m, [Cafe]),
        ]);

        FinancialPlan.FindOverlap(month, new Dictionary<Guid, IReadOnlyCollection<Guid>>()).Should().Contain("2027-01");
    }

    [Fact]
    public void Everyday_assignment_overlapping_a_linked_budget_category_overlaps_disjoint_does_not()
    {
        var category = Guid.NewGuid();
        var categories = new Dictionary<Guid, IReadOnlyCollection<Guid>> { [category] = [Food] };
        var overlapping = new FinancialPlanMonth(D(2027, 1, 1),
            [Everyday(Guid.NewGuid(), 600m, Food), new FinancialPlanEntry(FinancialPlanItemKind.BudgetCategory, category)]);
        var disjoint = new FinancialPlanMonth(D(2027, 1, 1),
            [Everyday(Guid.NewGuid(), 600m, Cafe), new FinancialPlanEntry(FinancialPlanItemKind.BudgetCategory, category)]);

        FinancialPlan.FindOverlap(overlapping, categories).Should().NotBeNull();
        FinancialPlan.FindOverlap(disjoint, categories).Should().BeNull();
    }

    // ---- Lifecycle and concurrency (#114: Open/Archived, no activation or approval) ----

    [Fact]
    public void Created_plan_is_open_at_once_archives_once_and_only_an_archived_plan_is_deleted()
    {
        var plan = Year();
        plan.Version.Should().Be(1);
        plan.Status.Should().Be(FinancialPlanStatus.Open);
        plan.OccupiesPeriod.Should().BeTrue();
        plan.LatestRevision.Should().Be(1, "the Created record of the history has number 1");

        var deleteOpen = () => plan.MarkAsDeleted(Now);
        deleteOpen.Should().Throw<FinancialPlanStatusConflictException>().WithMessage("*архив*");
        plan.IsDeleted.Should().BeFalse();

        plan.Archive(Now);
        plan.Status.Should().Be(FinancialPlanStatus.Archived);
        plan.OccupiesPeriod.Should().BeFalse("an archived plan frees its period");
        plan.ArchivedAt.Should().Be(Now);
        plan.Version.Should().Be(2);

        var archiveAgain = () => plan.Archive(Now);
        var edit = () => plan.SetTemplate([], AsOf, Now);
        archiveAgain.Should().Throw<FinancialPlanStatusConflictException>();
        edit.Should().Throw<FinancialPlanStatusConflictException>();
        plan.Version.Should().Be(2);

        plan.MarkAsDeleted(Now);
        plan.IsDeleted.Should().BeTrue();
        plan.OccupiesPeriod.Should().BeFalse();
    }

    [Fact]
    public void Stale_version_is_a_conflict_and_a_no_op_keeps_the_version()
    {
        var plan = Year();
        plan.SetTemplate([Everyday(Food, 600m, Food)], AsOf, Now).Should().BeTrue();

        var act = () => plan.EnsureVersion(1);

        act.Should().Throw<FinancialPlanVersionConflictException>().Which.CurrentVersion.Should().Be(2);
        plan.SetTemplate([Everyday(Food, 600m, Food)], AsOf, Now).Should().BeFalse("the same template is a no-op");
        plan.ChangeParameters(null, plan.PeriodFrom, plan.PeriodTo, Usd, plan.Scope, AsOf, Now, hadContent: true).Should().BeFalse();
        plan.Version.Should().Be(2);
        plan.DomainEvents.OfType<FinancialPlanTemplateChanged>().Should().ContainSingle();
    }

    [Fact]
    public void History_number_advances_only_when_asked_for_a_successful_change()
    {
        var plan = Year();

        plan.NextHistoryNumber().Should().Be(2);
        plan.NextHistoryNumber().Should().Be(3);
        plan.LatestRevision.Should().Be(3);
        plan.Version.Should().Be(1, "the history counter is not the concurrency token");
    }

    [Fact]
    public void Empty_plan_without_closed_months_corrects_period_currency_and_scope_without_a_draft_status()
    {
        var plan = Year();
        plan.ParametersEditable(AsOf, hadContent: false).Should().BeTrue();

        plan.ChangeParameters("Новое", D(2027, 1, 1), D(2027, 6, 30), Usd, FinancialPlanScope.IncludedInTotal, AsOf, Now, false)
            .Should().BeTrue();

        plan.Months().Should().HaveCount(6);
        plan.Scope.Should().Be(FinancialPlanScope.IncludedInTotal);
        plan.Status.Should().Be(FinancialPlanStatus.Open);
    }

    [Fact]
    public void Filled_plan_keeps_period_currency_scope_versions_and_overrides_and_still_renames()
    {
        var plan = Create(D(2027, 1, 1), D(2027, 6, 30));
        plan.SetTemplate([Everyday(Food, 600m, Food)], AsOf, Now);
        plan.SetMonth(D(2027, 3, 1), [Everyday(Food, 900m, Food)], AsOf, Now);
        var template = plan.TemplateJson;
        var overrides = plan.OverridesJson;
        var other = CurrencyId.New();

        plan.ParametersEditable(AsOf, hadContent: true).Should().BeFalse();
        var period = () => plan.ChangeParameters(null, D(2027, 2, 1), D(2027, 6, 30), Usd, plan.Scope, AsOf, Now, true);
        var currency = () => plan.ChangeParameters(null, plan.PeriodFrom, plan.PeriodTo, other, plan.Scope, AsOf, Now, true);
        var scope = () => plan.ChangeParameters(null, plan.PeriodFrom, plan.PeriodTo, Usd, FinancialPlanScope.IncludedInTotal, AsOf, Now, true);
        period.Should().Throw<FinancialPlanParametersLockedException>().WithMessage("План уже заполнен*");
        currency.Should().Throw<FinancialPlanParametersLockedException>();
        scope.Should().Throw<FinancialPlanParametersLockedException>();

        plan.TemplateJson.Should().Be(template);
        plan.OverridesJson.Should().Be(overrides);
        plan.CurrencyId.Should().Be(Usd);
        plan.PeriodFrom.Should().Be(D(2027, 1, 1));

        plan.ChangeParameters("Ещё", plan.PeriodFrom, plan.PeriodTo, Usd, plan.Scope, AsOf, Now, true).Should().BeTrue();
        plan.Name.Should().Be("Ещё");
    }

    [Fact]
    public void Plan_emptied_after_it_had_entries_and_plan_with_a_closed_first_month_are_locked()
    {
        var emptied = Create(D(2027, 1, 1), D(2027, 6, 30));
        emptied.IsEmpty.Should().BeTrue();
        emptied.ParametersEditable(AsOf, hadContent: true).Should().BeFalse("its history has a template or month change");

        var past = Create(D(2026, 11, 1), D(2027, 4, 30));
        past.ParametersEditable(AsOf, hadContent: false).Should().BeFalse("November 2026 is closed on 2026-12-13");
        var act = () => past.ChangeParameters(null, D(2026, 12, 1), D(2027, 4, 30), Usd, past.Scope, AsOf, Now, false);
        act.Should().Throw<FinancialPlanParametersLockedException>().WithMessage("Первый месяц плана уже закрыт*");

        var archived = Year();
        archived.Archive(Now);
        archived.ParametersEditable(AsOf, false).Should().BeFalse();
    }

    [Fact]
    public void Overlap_months_are_inclusive_calendar_months()
    {
        FinancialPlanPeriods.OverlapMonths(D(2027, 1, 1), D(2027, 12, 31), D(2027, 2, 1), D(2027, 2, 28))
            .Should().Equal(D(2027, 2, 1));
        FinancialPlanPeriods.OverlapMonths(D(2027, 1, 1), D(2027, 1, 31), D(2027, 2, 1), D(2027, 2, 28)).Should().BeEmpty();
        FinancialPlanPeriods.OverlapMonths(D(2027, 1, 1), D(2027, 6, 30), D(2027, 5, 1), D(2027, 9, 30))
            .Should().Equal(D(2027, 5, 1), D(2027, 6, 1));
    }
}
