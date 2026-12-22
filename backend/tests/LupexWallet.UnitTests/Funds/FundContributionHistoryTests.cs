using FluentAssertions;
using LupexWallet.Funds.Application;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Funds;

/// <summary>
/// #139 (ADR-0027 §4): the part of a legacy execution record executed before the reserve journal of its fund started — the
/// historical fact of the occurrence date. The journal plus that part is the executed total: nothing is counted twice or lost.
/// </summary>
public sealed class FundContributionHistoryTests
{
    private static readonly FundId Fund = FundId.New();
    private static readonly AccountId Cash = AccountId.New();
    private static readonly AccountId Card = AccountId.New();
    private static readonly DateOnly JournalFrom = new(2026, 6, 1);

    private static FundContributionHistory.Record Record(
        DateOnly original, decimal executed, DateOnly updated, decimal reconciled = 0m, AccountId? account = null) =>
        new(Guid.NewGuid(), Fund, account ?? Cash, original, executed, reconciled, updated);

    private static IReadOnlyDictionary<Guid, decimal> Parts(
        IReadOnlyList<FundContributionHistory.Record> records, decimal cashLines = 0m, decimal cardLines = 0m, DateOnly? journalFrom = null) =>
        FundContributionHistory.PreJournalParts(
            records,
            new Dictionary<FundId, DateOnly?> { [Fund] = journalFrom ?? JournalFrom },
            new Dictionary<(FundId, AccountId), decimal> { [(Fund, Cash)] = cashLines, [(Fund, Card)] = cardLines });

    [Fact]
    public void Record_executed_before_the_journal_is_all_history()
    {
        var record = Record(new DateOnly(2026, 5, 10), 100m, new DateOnly(2026, 5, 10));

        Parts([record])[record.Id].Should().Be(100m);
    }

    [Fact]
    public void Partial_execution_completed_after_the_journal_start_keeps_only_the_earlier_part_as_history()
    {
        // 40 executed in May, 60 more in July (a journal line of 60): history 40 + journal 60 = 100, never 160.
        var record = Record(new DateOnly(2026, 5, 10), 100m, new DateOnly(2026, 7, 1));

        Parts([record], cashLines: 60m)[record.Id].Should().Be(40m);
    }

    [Fact]
    public void Remainder_cancelled_later_does_not_take_the_journal_lines_of_another_record()
    {
        // Codex, PR #150: April executed 100 before the journal; May 40 before and 60 more on 10 June (a journal line of that day);
        // April's remainder is cancelled on 5 July — its last update moves no reserve. History is April 100, May 40.
        var april = Record(new DateOnly(2026, 4, 10), 100m, new DateOnly(2026, 7, 5));
        var may = Record(new DateOnly(2026, 5, 10), 100m, new DateOnly(2026, 6, 10));

        var parts = FundContributionHistory.PreJournalParts(
            [april, may],
            new Dictionary<FundId, DateOnly?> { [Fund] = JournalFrom },
            new Dictionary<(FundId, AccountId), decimal> { [(Fund, Cash)] = 60m },
            new Dictionary<(FundId, AccountId), IReadOnlySet<DateOnly>> { [(Fund, Cash)] = new HashSet<DateOnly> { new(2026, 6, 10) } });

        (parts[april.Id], parts[may.Id]).Should().Be((100m, 40m));
    }

    [Fact]
    public void Lines_of_newer_records_are_not_taken_from_the_older_ones()
    {
        var older = Record(new DateOnly(2026, 5, 10), 100m, new DateOnly(2026, 7, 1));
        var newer = Record(new DateOnly(2026, 6, 10), 50m, new DateOnly(2026, 6, 10));

        var parts = Parts([older, newer], cashLines: 110m);

        (parts[older.Id], parts[newer.Id]).Should().Be((40m, 0m), "the newer record is wholly in the journal");
    }

    [Fact]
    public void Reconciled_part_of_a_newer_record_never_reserved_and_is_not_subtracted()
    {
        var older = Record(new DateOnly(2026, 5, 10), 100m, new DateOnly(2026, 7, 1));
        var newer = Record(new DateOnly(2026, 6, 10), 50m, new DateOnly(2026, 6, 12), reconciled: 50m);

        Parts([older, newer], cashLines: 60m)[older.Id].Should().Be(40m);
    }

    [Fact]
    public void Undo_after_the_journal_start_gives_the_history_its_earlier_amount_back()
    {
        // 100 executed in May; 30 undone in July (journal −30): the record says 70, history 100 + journal −30 = 70.
        var record = Record(new DateOnly(2026, 5, 10), 70m, new DateOnly(2026, 7, 1));

        Parts([record], cashLines: -30m)[record.Id].Should().Be(100m);
    }

    [Fact]
    public void Accounts_are_separate_and_a_fund_with_a_complete_journal_has_no_history_part()
    {
        var cash = Record(new DateOnly(2026, 5, 10), 100m, new DateOnly(2026, 5, 10));
        var card = Record(new DateOnly(2026, 5, 10), 100m, new DateOnly(2026, 7, 1), account: Card);

        var parts = Parts([cash, card], cashLines: 0m, cardLines: 100m);
        (parts[cash.Id], parts[card.Id]).Should().Be((100m, 0m));

        var complete = FundContributionHistory.PreJournalParts(
            [cash], new Dictionary<FundId, DateOnly?> { [Fund] = null }, new Dictionary<(FundId, AccountId), decimal>());
        complete[cash.Id].Should().Be(0m, "a fund created after the journal has all of its executions in the journal");
    }

    [Fact]
    public void Records_dated_on_or_after_the_journal_start_are_never_history()
    {
        var record = Record(JournalFrom, 100m, JournalFrom);

        Parts([record], cashLines: 100m)[record.Id].Should().Be(0m);
    }
}
