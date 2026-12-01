using FluentAssertions;
using LupexWallet.Planning.Domain;
using Xunit;
using static LupexWallet.UnitTests.Planning.PlanningTestData;

namespace LupexWallet.UnitTests.Planning;

/// <summary>Сумма для этого и всех следующих платежей (ADR-0010 §6, В12).</summary>
public sealed class PlannedAmountChangeTests
{
    [Fact]
    public void ChangeAmountFrom_ChangesThisAndFollowing_KeepsEarlier()
    {
        var plan = Monthly(D(2026, 1, 10), amount: 100m);

        plan.ChangeAmountFrom(Current(plan, D(2026, 3, 10)), 120m);

        Current(plan, D(2026, 2, 10)).PlannedAmount.Should().Be(100m);
        Current(plan, D(2026, 3, 10)).PlannedAmount.Should().Be(120m);
        Current(plan, D(2027, 1, 10)).PlannedAmount.Should().Be(120m);
        Current(plan, D(2026, 3, 10)).IsAmountChanged.Should().BeFalse();
        plan.Amount.Should().Be(100m);
        plan.AmountChanges.Should().ContainSingle().Which.EffectiveFrom.Should().Be(D(2026, 3, 10));
    }

    [Fact]
    public void ChangeAmountFrom_ReplacesLaterChanges_AndResetsLaterAmountOverrides()
    {
        var plan = Monthly(D(2026, 1, 10), amount: 100m);
        plan.ChangeAmountFrom(Current(plan, D(2026, 6, 10)), 150m);
        plan.ChangeOccurrenceAmount(Current(plan, D(2026, 4, 10)), 90m);
        plan.ChangeOccurrenceAmount(Current(plan, D(2026, 2, 10)), 80m);
        plan.MoveOccurrence(Current(plan, D(2026, 4, 10)), D(2026, 4, 12));
        plan.ClearDomainEvents();

        plan.ChangeAmountFrom(Current(plan, D(2026, 3, 10)), 120m);

        Current(plan, D(2026, 2, 10)).PlannedAmount.Should().Be(80m);
        var april = Current(plan, D(2026, 4, 10));
        april.PlannedAmount.Should().Be(120m);
        april.IsAmountChanged.Should().BeFalse();
        april.EffectiveDate.Should().Be(D(2026, 4, 12));
        Current(plan, D(2026, 7, 10)).PlannedAmount.Should().Be(120m);
        plan.AmountChanges.Should().ContainSingle().Which.EffectiveFrom.Should().Be(D(2026, 3, 10));

        var e = plan.DomainEvents.Should().ContainSingle().Which.Should().BeOfType<PlannedAmountChangedFrom>().Subject;
        e.EffectiveFrom.Should().Be(D(2026, 3, 10));
        e.OldAmount.Should().Be(100m);
        e.NewAmount.Should().Be(120m);
        e.RemovedChanges.Should().Equal(new PlannedAmountChangeSnapshot(D(2026, 6, 10), 150m));
        e.ResetOverrides.Should().Equal(new OccurrenceOverrideSnapshot(D(2026, 4, 10), false, D(2026, 4, 12), 90m));
    }

    [Fact]
    public void ChangeAmountFrom_FirstOccurrence_ChangesPlanAmount()
    {
        var plan = Monthly(D(2026, 1, 10), amount: 100m);
        plan.ChangeAmountFrom(Current(plan, D(2026, 5, 10)), 150m);

        plan.ChangeAmountFrom(Current(plan, D(2026, 1, 10)), 110m);

        plan.Amount.Should().Be(110m);
        plan.AmountChanges.Should().BeEmpty();
        Current(plan, D(2026, 8, 10)).PlannedAmount.Should().Be(110m);
    }

    [Fact]
    public void ChangeAmountFrom_SameAsPreviousLevel_StoresNoChange()
    {
        var plan = Monthly(D(2026, 1, 10), amount: 100m);
        plan.ChangeAmountFrom(Current(plan, D(2026, 5, 10)), 150m);

        plan.ChangeAmountFrom(Current(plan, D(2026, 3, 10)), 100m);

        plan.AmountChanges.Should().BeEmpty();
        Current(plan, D(2026, 8, 10)).PlannedAmount.Should().Be(100m);
    }

    [Fact]
    public void ChangeAmountFrom_NothingChanges_RaisesNoEvent_NonPositiveThrows()
    {
        var plan = Monthly(D(2026, 1, 10), amount: 100m);
        plan.ClearDomainEvents();

        plan.ChangeAmountFrom(Current(plan, D(2026, 3, 10)), 100m);
        plan.DomainEvents.Should().BeEmpty();

        var act = () => plan.ChangeAmountFrom(Current(plan, D(2026, 3, 10)), 0m);
        act.Should().Throw<PlannedAmountMustBePositiveException>();
    }

    [Fact]
    public void ChangeOccurrenceAmount_ToLevelAfterChange_ClearsOverride()
    {
        var plan = Monthly(D(2026, 1, 10), amount: 100m);
        plan.ChangeAmountFrom(Current(plan, D(2026, 3, 10)), 120m);

        plan.ChangeOccurrenceAmount(Current(plan, D(2026, 4, 10)), 120m);

        plan.Overrides.Should().BeEmpty();
    }
}
