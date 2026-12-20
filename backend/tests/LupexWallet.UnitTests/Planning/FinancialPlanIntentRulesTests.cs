using FluentAssertions;
using LupexWallet.Planning.Application;
using LupexWallet.Planning.Domain;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Planning;

/// <summary>
/// ADR-0024 §5 (#114 for #115, S3): the write rules of the capture of planned intents — only open months, full replacement of
/// planned transactions / loans / budget limits (Removed, marker), insert-only of funds without an explicit signal, full
/// replacement with one, NotApplicable for Surplus, an unknown nominal is Unknown (never a silent 0), a reference that left an
/// open month loses its rows dated from asOf, closed months are never touched, a repeated capture changes nothing.
/// </summary>
public sealed class FinancialPlanIntentRulesTests
{
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static readonly FinancialPlanId PlanId = FinancialPlanId.New();
    private static readonly Guid Rent = Guid.NewGuid();
    private static readonly Guid Goal = Guid.NewGuid();
    private static readonly Guid Surplus = Guid.NewGuid();
    private static readonly DateOnly Dec = new(2026, 12, 1);
    private static readonly DateOnly Jan = new(2027, 1, 1);
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 9, 0, 0, TimeSpan.Zero);

    private static IReadOnlyList<FinancialPlanMonth> Months(params FinancialPlanEntry[] entries) =>
        [new FinancialPlanMonth(Dec, entries), new FinancialPlanMonth(Jan, entries)];

    private static FinancialPlanEntry Entry(FinancialPlanItemKind kind, Guid id) => new(kind, id);

    private static FinancialPlanCapturedSource Source(DateOnly month, FinancialPlanItemKind kind, Guid id, params FinancialPlanCapturedOccurrence[] occurrences) =>
        new(month, (FinancialPlanEntryKind)(int)kind, id, false, occurrences);

    private static FinancialPlanCapturedOccurrence Occ(string key, decimal? amount, bool executed = false) =>
        new(key, DateOnly.Parse(key.Split(':')[^1]), amount, amount is null ? null : Usd, executed);

    private static (List<FinancialPlanIntent> Rows, FinancialPlanIntentChanges Changes) Run(
        IReadOnlyList<FinancialPlanMonth> months, List<FinancialPlanIntent> rows, DateOnly asOf, IReadOnlySet<Guid>? explicitFunds = null,
        params FinancialPlanCapturedSource[] sources)
    {
        var changes = FinancialPlanIntentRules.Apply(
            PlanId, months, rows, new FinancialPlanIntentCapture(asOf, sources), explicitFunds ?? new HashSet<Guid>(), asOf, Now);
        var result = rows.Except(changes.Removed).Concat(changes.Added.Where(a => !rows.Contains(a))).Distinct().ToList();
        return (result, changes);
    }

    private static FinancialPlanIntent Row(List<FinancialPlanIntent> rows, DateOnly month, Guid source, string key) =>
        rows.Single(r => r.Month == month && r.SourceId == source && r.OccurrenceKey == key);

    [Fact]
    public void Planned_transaction_full_replacement_with_marker_and_moved_occurrence_removed_in_old_month()
    {
        var months = Months(Entry(FinancialPlanItemKind.PlannedTransaction, Rent));
        var (rows, _) = Run(months, [], new DateOnly(2026, 12, 5), null,
            Source(Dec, FinancialPlanItemKind.PlannedTransaction, Rent, Occ("2026-12-10", 1500m)),
            Source(Jan, FinancialPlanItemKind.PlannedTransaction, Rent, Occ("2027-01-10", 1500m)));

        Row(rows, Dec, Rent, "2026-12-10").State.Should().Be(FinancialPlanIntentState.Known);
        Row(rows, Dec, Rent, "2026-12-10").Amount.Should().Be(1500m);
        Row(rows, Dec, Rent, FinancialPlanIntent.MarkerKey).State.Should().Be(FinancialPlanIntentState.Captured);

        // The December occurrence was moved to January 3: December — Removed, January — Known (both months open).
        var (after, changes) = Run(months, rows, new DateOnly(2026, 12, 6), null,
            Source(Dec, FinancialPlanItemKind.PlannedTransaction, Rent),
            Source(Jan, FinancialPlanItemKind.PlannedTransaction, Rent, new FinancialPlanCapturedOccurrence("2026-12-10", new DateOnly(2027, 1, 3), 1500m, Usd),
                Occ("2027-01-10", 1500m)));
        changes.Count.Should().BeGreaterThan(0);
        Row(after, Dec, Rent, "2026-12-10").State.Should().Be(FinancialPlanIntentState.Removed);
        Row(after, Jan, Rent, "2026-12-10").Amount.Should().Be(1500m);
    }

    [Fact]
    public void Closed_month_is_never_written_and_a_repeated_capture_is_idempotent()
    {
        var months = Months(Entry(FinancialPlanItemKind.PlannedTransaction, Rent));
        var (rows, _) = Run(months, [], new DateOnly(2026, 12, 5), null,
            Source(Dec, FinancialPlanItemKind.PlannedTransaction, Rent, Occ("2026-12-10", 1500m)),
            Source(Jan, FinancialPlanItemKind.PlannedTransaction, Rent, Occ("2027-01-10", 1500m)));

        var (_, again) = Run(months, rows, new DateOnly(2026, 12, 5), null,
            Source(Dec, FinancialPlanItemKind.PlannedTransaction, Rent, Occ("2026-12-10", 1500m)),
            Source(Jan, FinancialPlanItemKind.PlannedTransaction, Rent, Occ("2027-01-10", 1500m)));
        again.Count.Should().Be(0);

        // January 5: December is closed — the source rewrote its past amount to 1 800, December keeps 1 500.
        var (after, _) = Run(months, rows, new DateOnly(2027, 1, 5), null,
            Source(Dec, FinancialPlanItemKind.PlannedTransaction, Rent, Occ("2026-12-10", 1800m)),
            Source(Jan, FinancialPlanItemKind.PlannedTransaction, Rent, Occ("2027-01-10", 1800m)));
        Row(after, Dec, Rent, "2026-12-10").Amount.Should().Be(1500m);
        Row(after, Jan, Rent, "2027-01-10").Amount.Should().Be(1800m);
    }

    [Fact]
    public void Fund_without_explicit_signal_only_inserts_missing_keys_and_with_one_is_replaced()
    {
        var months = Months(Entry(FinancialPlanItemKind.Fund, Goal));
        var key = $"{Goal}:1:2027-01-15";
        var (rows, _) = Run(months, [], new DateOnly(2026, 12, 5), null,
            Source(Jan, FinancialPlanItemKind.Fund, Goal, Occ(key, 100m)));
        Row(rows, Jan, Goal, key).Amount.Should().Be(100m);

        // An unplanned reserve lowered what is left: Funds now forecasts 66.67 — without an explicit change the intent stays 100.
        var (same, changes) = Run(months, rows, new DateOnly(2026, 12, 6), null, Source(Jan, FinancialPlanItemKind.Fund, Goal, Occ(key, 66.67m)));
        changes.Count.Should().Be(0);
        Row(same, Jan, Goal, key).Amount.Should().Be(100m);

        // The user changed the deadline (FundUpdated.PlanningChanged): the open months follow the new schedule, an old key is Removed.
        var newKey = $"{Goal}:2:2027-01-20";
        var (after, _) = Run(months, rows, new DateOnly(2026, 12, 7), new HashSet<Guid> { Goal },
            Source(Jan, FinancialPlanItemKind.Fund, Goal, Occ(newKey, 120m)));
        Row(after, Jan, Goal, key).State.Should().Be(FinancialPlanIntentState.Removed);
        Row(after, Jan, Goal, newKey).Amount.Should().Be(120m);
    }

    [Fact]
    public void Fund_nominal_that_cannot_be_computed_is_unknown_not_a_silent_zero_and_keeps_a_known_amount()
    {
        var months = Months(Entry(FinancialPlanItemKind.Fund, Goal));
        var key = $"{Goal}:1:2027-01-15";
        var (rows, _) = Run(months, [], new DateOnly(2026, 12, 5), null, Source(Jan, FinancialPlanItemKind.Fund, Goal, Occ(key, null)));
        Row(rows, Jan, Goal, key).State.Should().Be(FinancialPlanIntentState.Unknown);
        Row(rows, Jan, Goal, key).Amount.Should().BeNull();

        var (known, _) = Run(months, [], new DateOnly(2026, 12, 5), null, Source(Jan, FinancialPlanItemKind.Fund, Goal, Occ(key, 100m)));
        var (after, _) = Run(months, known, new DateOnly(2026, 12, 6), new HashSet<Guid> { Goal }, Source(Jan, FinancialPlanItemKind.Fund, Goal, Occ(key, null)));
        Row(after, Jan, Goal, key).Amount.Should().Be(100m);
    }

    [Fact]
    public void Category_limit_is_not_captured_its_amount_is_kept_by_the_plan_itself()
    {
        // #143: the amount of a category limit is the plan's own (override, then template) — as an everyday assignment, it has no
        // intent rows; the rows captured before #143 (the source of the migration) stay as stored, a month still ahead included.
        var category = Guid.NewGuid();
        var months = Months(new FinancialPlanEntry(FinancialPlanItemKind.BudgetCategory, category, Amount: 100m));
        var (rows, changes) = Run(months, [], new DateOnly(2026, 12, 5), null, Source(Jan, FinancialPlanItemKind.BudgetCategory, category, Occ("2027-01-01", 400m)));
        rows.Should().BeEmpty();
        changes.Added.Should().BeEmpty();

        var legacy = new List<FinancialPlanIntent>
        {
            FinancialPlanIntent.Create(PlanId, Dec, FinancialPlanItemKind.BudgetCategory, category, "2026-12", Dec, 300m, Usd.Value, FinancialPlanIntentState.Known, Now, Dec),
            FinancialPlanIntent.Create(PlanId, Jan, FinancialPlanItemKind.BudgetCategory, category, "2027-01", Jan, 400m, Usd.Value, FinancialPlanIntentState.Known, Now, Dec),
        };
        var (after, kept) = Run(months, legacy, new DateOnly(2026, 12, 6));
        kept.Count.Should().Be(0);
        after.Select(r => (r.Month, r.Amount, r.State)).Should().BeEquivalentTo(new[]
        {
            (Dec, (decimal?)300m, FinancialPlanIntentState.Known),
            (Jan, (decimal?)400m, FinancialPlanIntentState.Known),
        });
    }

    [Fact]
    public void Executed_occurrence_is_not_removed_by_an_explicit_replacement_and_cancelled_remainder_sets_the_executed_amount()
    {
        var months = Months(Entry(FinancialPlanItemKind.Fund, Goal));
        var key = $"{Goal}:1:2026-12-15";
        var (rows, _) = Run(months, [], new DateOnly(2026, 12, 5), null, Source(Dec, FinancialPlanItemKind.Fund, Goal, Occ(key, 100m)));

        // Executed 40, the rest cancelled (explicit): December planned becomes 40.
        var (after, _) = Run(months, rows, new DateOnly(2026, 12, 20), new HashSet<Guid> { Goal },
            Source(Dec, FinancialPlanItemKind.Fund, Goal, Occ(key, 40m, executed: true)));
        Row(after, Dec, Goal, key).Amount.Should().Be(40m);
    }

    [Fact]
    public void Surplus_fund_is_not_applicable_and_removed_reference_loses_only_its_rows_dated_from_as_of()
    {
        var months = Months(Entry(FinancialPlanItemKind.Fund, Surplus), Entry(FinancialPlanItemKind.Fund, Goal));
        var key = $"{Goal}:1:2027-01-15";
        var (rows, _) = Run(months, [], new DateOnly(2026, 12, 5), null,
            new FinancialPlanCapturedSource(Jan, FinancialPlanEntryKind.Fund, Surplus, true, []),
            Source(Jan, FinancialPlanItemKind.Fund, Goal, Occ(key, 100m)));
        Row(rows, Jan, Surplus, FinancialPlanIntent.MarkerKey).State.Should().Be(FinancialPlanIntentState.NotApplicable);

        // The goal was removed from January (excluded / taken out of the template): its January rows dated from asOf go (review
        // S3/S4, R2: the marker and the rows of passed dates stay), December stays.
        IReadOnlyList<FinancialPlanMonth> without =
        [
            new FinancialPlanMonth(Dec, [Entry(FinancialPlanItemKind.Fund, Surplus), Entry(FinancialPlanItemKind.Fund, Goal)]),
            new FinancialPlanMonth(Jan, [Entry(FinancialPlanItemKind.Fund, Surplus)]),
        ];
        var (after, _) = Run(without, rows, new DateOnly(2026, 12, 6), null,
            new FinancialPlanCapturedSource(Jan, FinancialPlanEntryKind.Fund, Surplus, true, []));
        after.Should().NotContain(r => r.Month == Jan && r.SourceId == Goal && r.OccurrenceKey != FinancialPlanIntent.MarkerKey);

        // Added again — a first capture of the key (the current schedule, an explicit change of the intent).
        var (again, _) = Run(months, after, new DateOnly(2026, 12, 7), null,
            new FinancialPlanCapturedSource(Jan, FinancialPlanEntryKind.Fund, Surplus, true, []),
            Source(Jan, FinancialPlanItemKind.Fund, Goal, Occ(key, 80m)));
        Row(again, Jan, Goal, key).Amount.Should().Be(80m);
    }

    [Fact]
    public void Reference_without_occurrences_gets_only_the_marker()
    {
        var months = Months(Entry(FinancialPlanItemKind.Loan, Rent));
        var (rows, _) = Run(months, [], new DateOnly(2026, 12, 5), null, Source(Jan, FinancialPlanItemKind.Loan, Rent));
        rows.Where(r => r.Month == Jan).Should().ContainSingle(r => r.OccurrenceKey == FinancialPlanIntent.MarkerKey && r.State == FinancialPlanIntentState.Captured);
    }

    [Fact]
    public void Everyday_is_never_captured()
    {
        var months = Months(new FinancialPlanEntry(FinancialPlanItemKind.Everyday, Guid.NewGuid(), "Еда", 500m, [Guid.NewGuid()]));
        var (rows, _) = Run(months, [], new DateOnly(2026, 12, 5));
        rows.Should().BeEmpty();
    }
    // ---- Ревью S3/S4 (#115): R1, R2, R3 ----

    [Fact]
    public void Unknown_fund_nominal_becomes_known_when_it_can_be_computed_and_a_passed_key_stays_unknown()
    {
        // P3 of the review: 16.12 the January key is captured without a rate (Unknown); 17.12 the daily pass gets 100.
        var months = Months(Entry(FinancialPlanItemKind.Fund, Goal));
        var january = $"{Goal}:1:2027-01-20";
        var passed = $"{Goal}:1:2026-12-05";
        var (rows, _) = Run(months, [], new DateOnly(2026, 12, 16), null,
            Source(Dec, FinancialPlanItemKind.Fund, Goal, Occ(passed, null)),
            Source(Jan, FinancialPlanItemKind.Fund, Goal, Occ(january, null)));
        Row(rows, Jan, Goal, january).State.Should().Be(FinancialPlanIntentState.Unknown);

        var (after, changes) = Run(months, rows, new DateOnly(2026, 12, 17), null,
            Source(Dec, FinancialPlanItemKind.Fund, Goal, Occ(passed, 100m)),
            Source(Jan, FinancialPlanItemKind.Fund, Goal, Occ(january, 100m)));
        changes.Updated.Should().Be(1);
        Row(after, Jan, Goal, january).State.Should().Be(FinancialPlanIntentState.Known);
        Row(after, Jan, Goal, january).Amount.Should().Be(100m);
        Row(after, Dec, Goal, passed).State.Should().Be(FinancialPlanIntentState.Unknown, "a passed date before the capture is not restored");

        // A known key is still never rewritten without an explicit signal.
        var (same, none) = Run(months, after, new DateOnly(2026, 12, 18), null, Source(Jan, FinancialPlanItemKind.Fund, Goal, Occ(january, 66.67m)));
        none.Count.Should().Be(0);
        Row(same, Jan, Goal, january).Amount.Should().Be(100m);
    }

    [Fact]
    public void Fund_excluded_and_included_again_in_the_current_month_keeps_the_known_intent_of_a_passed_date()
    {
        // Fixed 100 on the 5th; 05.12 missed — Known 100 (captured 01.12). 16.12 the fund is excluded in December and included again.
        var months = Months(Entry(FinancialPlanItemKind.Fund, Goal));
        var missed = $"{Goal}:1:2026-12-05";
        var (rows, _) = Run(months, [], new DateOnly(2026, 12, 1), null, Source(Dec, FinancialPlanItemKind.Fund, Goal, Occ(missed, 100m)));

        IReadOnlyList<FinancialPlanMonth> excluded = [new FinancialPlanMonth(Dec, []), new FinancialPlanMonth(Jan, [Entry(FinancialPlanItemKind.Fund, Goal)])];
        var (without, _) = Run(excluded, rows, new DateOnly(2026, 12, 16));
        Row(without, Dec, Goal, missed).Amount.Should().Be(100m, "a row of a passed date is not deleted");

        // Included again: Funds now gives the passed date only as unknown — the known 100 stays.
        var (again, _) = Run(months, without, new DateOnly(2026, 12, 16), null, Source(Dec, FinancialPlanItemKind.Fund, Goal, Occ(missed, null)));
        Row(again, Dec, Goal, missed).State.Should().Be(FinancialPlanIntentState.Known);
        Row(again, Dec, Goal, missed).Amount.Should().Be(100m);
        Row(again, Dec, Goal, FinancialPlanIntent.MarkerKey).CapturedAsOf.Should().Be(new DateOnly(2026, 12, 1), "the marker of the first capture stays");
    }

    [Fact]
    public void Closed_fund_removes_its_keys_from_as_of_and_keeps_the_passed_and_the_executed_keys()
    {
        // Fixed 100 on the 5th and the 20th, captured on 01.12; 05.12 missed (Known 100); 16.12 the fund is closed
        // (explicit signal, Funds gives no schedule any more).
        var months = Months(Entry(FinancialPlanItemKind.Fund, Goal));
        var d05 = $"{Goal}:1:2026-12-05";
        var d20 = $"{Goal}:1:2026-12-20";
        var j05 = $"{Goal}:1:2027-01-05";
        var j20 = $"{Goal}:1:2027-01-20";
        var (rows, _) = Run(months, [], new DateOnly(2026, 12, 1), null,
            Source(Dec, FinancialPlanItemKind.Fund, Goal, Occ(d05, 100m), Occ(d20, 100m)),
            Source(Jan, FinancialPlanItemKind.Fund, Goal, Occ(j05, 100m), Occ(j20, 100m)));

        var (closed, _) = Run(months, rows, new DateOnly(2026, 12, 16), new HashSet<Guid> { Goal },
            Source(Dec, FinancialPlanItemKind.Fund, Goal), Source(Jan, FinancialPlanItemKind.Fund, Goal));
        Row(closed, Dec, Goal, d05).State.Should().Be(FinancialPlanIntentState.Known, "the past obligation is not cancelled by the closure");
        Row(closed, Dec, Goal, d05).Amount.Should().Be(100m);
        Row(closed, Dec, Goal, d20).State.Should().Be(FinancialPlanIntentState.Removed);
        Row(closed, Jan, Goal, j05).State.Should().Be(FinancialPlanIntentState.Removed);
        Row(closed, Jan, Goal, j20).State.Should().Be(FinancialPlanIntentState.Removed);
    }

    /// <summary>
    /// #139: a fund has no contribution schedule any more — the capture says NotApplicable for every «Fund» link: the keys from asOf are
    /// deleted, a passed key of the open month stays its intent (marker Captured), a month without one gets only NotApplicable.
    /// </summary>
    [Fact]
    public void Fund_link_ends_its_old_schedule_keeps_the_passed_keys_and_is_not_applicable_from_as_of()
    {
        var months = Months(Entry(FinancialPlanItemKind.Fund, Goal));
        const string d05 = "s:1:2026-12-05", d20 = "s:1:2026-12-20", j05 = "s:1:2027-01-05";
        var (rows, _) = Run(months, [], new DateOnly(2026, 12, 1), null,
            Source(Dec, FinancialPlanItemKind.Fund, Goal, Occ(d05, 100m), Occ(d20, 100m)),
            Source(Jan, FinancialPlanItemKind.Fund, Goal, Occ(j05, 100m)));

        var asOf = new DateOnly(2026, 12, 16);
        var (after, _) = Run(months, rows, asOf, null,
            new FinancialPlanCapturedSource(Dec, FinancialPlanEntryKind.Fund, Goal, true, []),
            new FinancialPlanCapturedSource(Jan, FinancialPlanEntryKind.Fund, Goal, true, []));

        Row(after, Dec, Goal, d05).Should().Match<FinancialPlanIntent>(r => r.State == FinancialPlanIntentState.Known && r.Amount == 100m);
        after.Should().NotContain(r => r.OccurrenceKey == d20 || r.OccurrenceKey == j05, "nothing is planned from an old schedule");
        Row(after, Dec, Goal, FinancialPlanIntent.MarkerKey).State.Should().Be(FinancialPlanIntentState.Captured);
        Row(after, Jan, Goal, FinancialPlanIntent.MarkerKey).State.Should().Be(FinancialPlanIntentState.NotApplicable);

        var (_, again) = Run(months, after, asOf, null,
            new FinancialPlanCapturedSource(Dec, FinancialPlanEntryKind.Fund, Goal, true, []),
            new FinancialPlanCapturedSource(Jan, FinancialPlanEntryKind.Fund, Goal, true, []));
        again.Count.Should().Be(0, "a repeated capture changes nothing");
    }
}
