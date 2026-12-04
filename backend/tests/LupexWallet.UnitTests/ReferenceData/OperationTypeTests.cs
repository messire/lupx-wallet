using FluentAssertions;
using LupexWallet.ReferenceData.Application;
using LupexWallet.ReferenceData.Domain;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.ReferenceData;

/// <summary>
/// OperationType (ddd-model.md, §2.2, §5; ADR-0014 §2): поведение — OperationKind (Income/Expense/DeltaAdjustment),
/// неизменяемо после создания (нет сеттера/метода Update). Системного типа «Перевод» больше нет (issue #46).
/// </summary>
public sealed class OperationTypeTests
{
    [Fact]
    public void Create_WithBlankName_ThrowsReferenceItemNameRequiredException()
    {
        var act = () => OperationType.Create(OperationTypeId.New(), " ", OperationKind.Income);

        act.Should().Throw<ReferenceItemNameRequiredException>();
    }

    [Theory]
    [InlineData(OperationKind.Income)]
    [InlineData(OperationKind.Expense)]
    [InlineData(OperationKind.DeltaAdjustment)]
    public void Create_WithOperationTypeBehavior_SetsBehaviorAndIsActive(OperationKind behavior)
    {
        var operationType = OperationType.Create(OperationTypeId.New(), "Зарплата", behavior);

        operationType.Behavior.Should().Be(behavior);
        operationType.IsActive.Should().BeTrue();
    }

    [Theory]
    [InlineData(OperationKind.Transfer)]
    [InlineData(OperationKind.StatedBalanceCorrection)]
    public void Create_WithKindThatHasNoOperationType_Throws(OperationKind behavior)
    {
        var act = () => OperationType.Create(OperationTypeId.New(), "Перевод", behavior);

        act.Should().Throw<OperationTypeBehaviorNotAllowedException>();
    }

    [Fact]
    public void Deactivate_SetsIsActiveFalse()
    {
        var operationType = OperationType.Create(OperationTypeId.New(), "Зарплата", OperationKind.Income);

        operationType.Deactivate();

        operationType.IsActive.Should().BeFalse();
    }

    [Fact]
    public void Deactivate_TypeNamedTransfer_IsNotProtected()
    {
        var operationType = OperationType.Create(OperationTypeId.New(), "Перевод", OperationKind.Expense);

        operationType.Deactivate();
        var act = () => operationType.EnsureCanBeDeleted(isUsed: false);

        operationType.IsActive.Should().BeFalse();
        act.Should().NotThrow();
    }

    [Fact]
    public void EnsureCanBeDeleted_WhenUsed_ThrowsReferenceItemInUseException()
    {
        var operationType = OperationType.Create(OperationTypeId.New(), "Зарплата", OperationKind.Income);

        var act = () => operationType.EnsureCanBeDeleted(isUsed: true);

        act.Should().Throw<ReferenceItemInUseException>();
    }

    [Fact]
    public void Behaviors_AreComputedFromOperationKind_InContractOrder()
    {
        OperationTypeBehaviors.All.Should().Equal(
            (OperationKind.Income, "Доход"),
            (OperationKind.Expense, "Расход"),
            (OperationKind.DeltaAdjustment, "Ручная корректировка"));
    }

    [Theory]
    [InlineData("Income", true)]
    [InlineData("Expense", true)]
    [InlineData("DeltaAdjustment", true)]
    [InlineData("Transfer", false)]
    [InlineData("StatedBalanceCorrection", false)]
    [InlineData("Adjustment", false)]
    [InlineData("income", false)]
    [InlineData("1", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void TryParse_AcceptsOnlyOperationTypeBehaviorCodes(string? code, bool expected)
    {
        OperationTypeBehaviors.TryParse(code, out _).Should().Be(expected);
    }

    [Fact]
    public async Task ListOperationBehaviorKinds_ReturnsComputedList()
    {
        var handler = new ListOperationBehaviorKindsQueryHandler();

        var kinds = await handler.Handle(new ListOperationBehaviorKindsQuery(), CancellationToken.None);

        kinds.Select(k => k.Code).Should().Equal(OperationKind.Income, OperationKind.Expense, OperationKind.DeltaAdjustment);
    }

#pragma warning disable CS0618 // S0 transition members are covered until the S6 cleanup removes them
    [Theory]
    [InlineData("Income", OperationKind.Income)]
    [InlineData("Expense", OperationKind.Expense)]
    [InlineData("Adjustment", OperationKind.DeltaAdjustment)]
    [InlineData("Transfer", OperationKind.Transfer)]
    public void LookupResult_LegacyConstructor_MapsOldCodes(string code, OperationKind expected)
    {
        var result = new OperationTypeLookupResult(OperationTypeId.New(), "Тип", new OperationBehaviorKindId(Guid.NewGuid()), code, true);

        result.Behavior.Should().Be(expected);
        result.BehaviorKindCode.Should().Be(code);
    }
#pragma warning restore CS0618
}
