using FluentAssertions;
using LupexWallet.ReferenceData.Domain;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.ReferenceData;

/// <summary>OperationType (ddd-model.md, §2.2, §5): BehaviorKindId неизменяем после создания (проверяется отсутствием сеттера/метода Update).</summary>
public sealed class OperationTypeTests
{
    [Fact]
    public void Create_WithBlankName_ThrowsReferenceItemNameRequiredException()
    {
        var act = () => OperationType.Create(OperationTypeId.New(), " ", new OperationBehaviorKindId(Guid.NewGuid()));

        act.Should().Throw<ReferenceItemNameRequiredException>();
    }

    [Fact]
    public void Create_SetsBehaviorKindIdAndIsActive()
    {
        var behaviorKindId = new OperationBehaviorKindId(Guid.NewGuid());

        var operationType = OperationType.Create(OperationTypeId.New(), "Зарплата", behaviorKindId);

        operationType.BehaviorKindId.Should().Be(behaviorKindId);
        operationType.IsActive.Should().BeTrue();
    }

    [Fact]
    public void Deactivate_SetsIsActiveFalse()
    {
        var operationType = OperationType.Create(OperationTypeId.New(), "Зарплата", new OperationBehaviorKindId(Guid.NewGuid()));

        operationType.Deactivate();

        operationType.IsActive.Should().BeFalse();
    }

    [Fact]
    public void EnsureCanBeDeleted_WhenUsed_ThrowsReferenceItemInUseException()
    {
        var operationType = OperationType.Create(OperationTypeId.New(), "Зарплата", new OperationBehaviorKindId(Guid.NewGuid()));

        var act = () => operationType.EnsureCanBeDeleted(isUsed: true);

        act.Should().Throw<ReferenceItemInUseException>();
    }

    private static OperationType SystemTransferType() =>
        OperationType.Create(OperationType.SystemTransferId, "Перевод", OperationBehaviorKind.WellKnownIds.Transfer);

    [Fact]
    public void SystemTransferType_IsSystem_OtherTypesAreNot()
    {
        SystemTransferType().IsSystem.Should().BeTrue();
        OperationType.Create(OperationTypeId.New(), "Перевод", OperationBehaviorKind.WellKnownIds.Transfer)
            .IsSystem.Should().BeFalse();
    }

    [Fact]
    public void Deactivate_SystemTransferType_ThrowsAndStaysActive()
    {
        var operationType = SystemTransferType();

        var act = () => operationType.Deactivate();

        act.Should().Throw<SystemOperationTypeProtectedException>();
        operationType.IsActive.Should().BeTrue();
    }

    [Fact]
    public void EnsureCanBeDeleted_SystemTransferType_ThrowsEvenWhenUnused()
    {
        var act = () => SystemTransferType().EnsureCanBeDeleted(isUsed: false);

        act.Should().Throw<SystemOperationTypeProtectedException>();
    }
}
