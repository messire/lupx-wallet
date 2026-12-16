using FluentAssertions;
using LupexWallet.Planning.Domain;
using LupexWallet.Planning.Infrastructure;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Planning;

/// <summary>
/// #115 (ADR-0024 §3): the direction of a deleted planned transaction is read from the history of the plan — the latest record
/// that stored it; without such a record it stays unknown (null), never an expense by default.
/// </summary>
public sealed class FinancialPlanHistoryDirectionsTests
{
    private static readonly FinancialPlanId Plan = new(Guid.NewGuid());

    private static FinancialPlanRevision Change(int number, Guid source, string direction) => FinancialPlanRevision.Change(
        Plan, number, FinancialPlanChangeAction.TemplateChanged, number, DateTimeOffset.UnixEpoch, new DateOnly(2026, 12, 1),
        $$"""{"months":[{"month":"2026-12-01","entries":[{"kind":"PlannedTransaction","sourceId":"{{source}}","direction":"{{direction}}"}]}]}""",
        null);

    [Fact]
    public void Deleted_planned_transaction_takes_the_direction_of_the_latest_history_record()
    {
        var source = Guid.NewGuid();
        var directions = FinancialPlansSource.HistoryDirections([Change(1, source, "Income"), Change(2, source, "Expense")]);

        directions[source].Should().Be("Expense");
    }

    [Fact]
    public void Planned_transaction_without_a_history_record_has_no_direction()
    {
        var directions = FinancialPlansSource.HistoryDirections([Change(1, Guid.NewGuid(), "Income"), FinancialPlanRevision.Change(
            Plan, 2, FinancialPlanChangeAction.Created, 1, DateTimeOffset.UnixEpoch, new DateOnly(2026, 12, 1), "not json", null)]);

        directions.Should().NotContainKey(Guid.NewGuid());
        directions.Should().HaveCount(1);
    }
}
