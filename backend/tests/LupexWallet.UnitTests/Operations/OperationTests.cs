using FluentAssertions;
using LupexWallet.Operations.Domain;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Operations;

/// <summary>
/// Агрегат Operation (ddd-model.md, §2.4, §5): создание Income/Expense/Adjustment, защита операций — частей
/// перевода, правка с переносом на другой кошелёк/счёт и сменой валюты (ADR-0012 §2), части списания расхода
/// (ADR-0013 §5) и счета в событиях.
/// </summary>
public sealed class OperationTests
{
    private static readonly CurrencyId Currency = new(Guid.NewGuid());
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static Money Money(decimal amount) => new(amount, Currency);
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    private static Operation Create(
        OperationEffectKind kind, Money amount, Money appliedDelta, AdjustmentMode? mode = null,
        IReadOnlyList<SpillPartSpec>? parts = null, AccountId? accountId = null, DateOnly? date = null) => Operation.Create(
        OperationId.New(), WalletId.New(), accountId ?? AccountId.New(), OperationTypeId.New(), kind, amount,
        date ?? Today, mode, appliedDelta, parts);

    private static Operation CreateIncome(decimal amount = 100m, DateOnly? date = null) =>
        Create(OperationEffectKind.Income, Money(amount), Money(amount), date: date);

    private static void Update(
        Operation operation, Money amount, Money appliedDelta, DateOnly? date = null, WalletId? walletId = null,
        AccountId? accountId = null, OperationEffectKind kind = OperationEffectKind.Income, IReadOnlyList<SpillPartSpec>? parts = null) =>
        operation.Update(
            walletId ?? operation.WalletId, accountId ?? operation.AccountId, operation.OperationTypeId ?? OperationTypeId.New(), kind,
            amount, date ?? operation.OperationDate, adjustmentMode: null, appliedDelta, parts);

    private static (Transfer Transfer, Operation Source, Operation Target) CreateTransfer() =>
        Transfer.Create(
            TransferId.New(), WalletId.New(), AccountId.New(), WalletId.New(), AccountId.New(), OperationTypeId.New(),
            Money(10m), Money(10m), Today);

    [Fact]
    public void Create_Income_WithPositiveAmount_Succeeds()
    {
        var accountId = AccountId.New();
        var operation = Create(OperationEffectKind.Income, Money(100m), Money(100m), accountId: accountId);

        operation.Amount.Amount.Should().Be(100m);
        operation.AppliedDelta.Amount.Should().Be(100m);
        operation.AccountId.Should().Be(accountId);
        operation.SpillParts.Should().BeEmpty();
        operation.AdjustmentMode.Should().BeNull();
        operation.TransferId.Should().BeNull();
        operation.DomainEvents.OfType<OperationCreated>().Single().AffectedAccountIds.Should().Equal(accountId);
    }

    [Theory]
    [InlineData(OperationEffectKind.Income)]
    [InlineData(OperationEffectKind.Expense)]
    public void Create_IncomeOrExpense_WithNonPositiveAmount_ThrowsOperationAmountMustBePositiveException(OperationEffectKind kind)
    {
        var act = () => Create(kind, Money(0m), Money(0m));

        act.Should().Throw<OperationAmountMustBePositiveException>();
    }

    [Fact]
    public void Create_Adjustment_WithoutMode_ThrowsAdjustmentModeRequiredException()
    {
        var act = () => Create(OperationEffectKind.Adjustment, Money(10m), Money(10m));

        act.Should().Throw<AdjustmentModeRequiredException>();
    }

    [Theory]
    [InlineData(OperationEffectKind.Income)]
    [InlineData(OperationEffectKind.Expense)]
    public void Create_NonAdjustment_WithModeSupplied_ThrowsAdjustmentModeNotAllowedException(OperationEffectKind kind)
    {
        var act = () => Create(kind, Money(10m), Money(10m), AdjustmentMode.Delta);

        act.Should().Throw<AdjustmentModeNotAllowedException>();
    }

    [Fact]
    public void Create_AdjustmentWithMode_DoesNotRequirePositiveAmount()
    {
        var act = () => Create(OperationEffectKind.Adjustment, Money(-50m), Money(-50m), AdjustmentMode.Delta);

        act.Should().NotThrow();
    }

    [Fact]
    public void Create_TransferBehavior_ThrowsDirectOperationCreationNotAllowedForBehaviorException()
    {
        var act = () => Create(OperationEffectKind.Transfer, Money(10m), Money(10m));

        act.Should().Throw<DirectOperationCreationNotAllowedForBehaviorException>();
    }

    // ---- Spill parts (ADR-0012 §2, ADR-0013 §5) ----

    [Fact]
    public void Create_ExpenseWithSpillPart_StoresPartsAndReportsAllAffectedAccounts()
    {
        // Пример владельца: 100 EUR + 100 USD, расход −150 EUR → −100 EUR со счёта EUR, 50 EUR покрыто со счёта USD.
        var eurAccount = AccountId.New();
        var usdAccount = AccountId.New();
        var part = new SpillPartSpec(usdAccount, Usd, TakenAmount: 54m, CoveredAmount: 50m, Rate: 1.08m, IsManualRate: false);

        var operation = Create(OperationEffectKind.Expense, Money(150m), Money(-100m), parts: [part], accountId: eurAccount);

        operation.AppliedDelta.Amount.Should().Be(-100m);
        var stored = operation.SpillParts.Single();
        stored.AccountId.Should().Be(usdAccount);
        stored.CurrencyId.Should().Be(Usd);
        stored.Amount.Should().Be(-54m, "a part is stored signed — taken from the account");
        stored.CoveredAmount.Should().Be(50m);
        stored.Rate.Should().Be(1.08m);
        operation.AffectedAccountIds.Should().Equal(eurAccount, usdAccount);
        operation.DomainEvents.OfType<OperationCreated>().Single().AffectedAccountIds.Should().Equal(eurAccount, usdAccount);
    }

    [Fact]
    public void Create_IncomeWithSpillPart_ThrowsInvalidSpillParts()
    {
        var part = new SpillPartSpec(AccountId.New(), Usd, 10m, 10m, 1m, false);

        var act = () => Create(OperationEffectKind.Income, Money(100m), Money(90m), parts: [part]);

        act.Should().Throw<InvalidSpillPartsException>();
    }

    [Fact]
    public void Create_SpillPartOnAccountC_ThrowsInvalidSpillParts()
    {
        var accountId = AccountId.New();
        var part = new SpillPartSpec(accountId, Currency, 10m, 10m, 1m, false);

        var act = () => Create(OperationEffectKind.Expense, Money(100m), Money(-90m), parts: [part], accountId: accountId);

        act.Should().Throw<InvalidSpillPartsException>();
    }

    [Fact]
    public void Create_TwoPartsOnOneAccount_ThrowsInvalidSpillParts()
    {
        var other = AccountId.New();
        SpillPartSpec[] parts = [new(other, Usd, 10m, 10m, 1m, false), new(other, Usd, 10m, 10m, 1m, false)];

        var act = () => Create(OperationEffectKind.Expense, Money(100m), Money(-80m), parts: parts);

        act.Should().Throw<InvalidSpillPartsException>();
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(10, 0)]
    [InlineData(-5, 10)]
    public void Create_NonPositivePartAmounts_ThrowsInvalidSpillParts(decimal taken, decimal covered)
    {
        var part = new SpillPartSpec(AccountId.New(), Usd, taken, covered, 1m, false);

        var act = () => Create(OperationEffectKind.Expense, Money(100m), Money(-100m + covered), parts: [part]);

        act.Should().Throw<InvalidSpillPartsException>();
    }

    [Fact]
    public void Create_PartsCoveringMoreThanAmount_ThrowsInvalidSpillParts()
    {
        var part = new SpillPartSpec(AccountId.New(), Usd, 200m, 120m, 1.6m, true);

        var act = () => Create(OperationEffectKind.Expense, Money(100m), Money(20m), parts: [part]);

        act.Should().Throw<InvalidSpillPartsException>();
    }

    [Fact]
    public void Create_ShareOfAccountCNotMatchingParts_IsAProgrammingError()
    {
        var part = new SpillPartSpec(AccountId.New(), Usd, 54m, 50m, 1.08m, false);

        var act = () => Create(OperationEffectKind.Expense, Money(150m), Money(-150m), parts: [part]);

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Update_WithoutParts_KeepsTheCurrentParts()
    {
        var usdAccount = AccountId.New();
        var operation = Create(
            OperationEffectKind.Expense, Money(150m), Money(-100m), parts: [new SpillPartSpec(usdAccount, Usd, 54m, 50m, 1.08m, false)]);
        var newTypeId = OperationTypeId.New();

        operation.Update(
            operation.WalletId, operation.AccountId, newTypeId, OperationEffectKind.Expense, Money(150m), operation.OperationDate,
            adjustmentMode: null, Money(-100m), spillParts: null);

        operation.SpillParts.Should().ContainSingle(p => p.AccountId == usdAccount && p.Amount == -54m);
        operation.OperationTypeId.Should().Be(newTypeId);
    }

    [Fact]
    public void Update_WithEmptyParts_RemovesThemAndReportsPreviousAccounts()
    {
        var usdAccount = AccountId.New();
        var operation = Create(
            OperationEffectKind.Expense, Money(150m), Money(-100m), parts: [new SpillPartSpec(usdAccount, Usd, 54m, 50m, 1.08m, false)]);
        operation.ClearDomainEvents();

        Update(operation, Money(150m), Money(-150m), kind: OperationEffectKind.Expense, parts: []);

        operation.SpillParts.Should().BeEmpty();
        var updated = operation.DomainEvents.OfType<OperationUpdated>().Single();
        updated.AffectedAccountIds.Should().Equal(operation.AccountId);
        updated.PreviousAffectedAccountIds.Should().Equal(operation.AccountId, usdAccount);
    }

    // ---- Update / move (UC-13) ----

    [Fact]
    public void Update_OperationPartOfTransfer_ThrowsOperationPartOfTransferException()
    {
        var (_, sourceOperation, _) = CreateTransfer();

        var act = () => Update(sourceOperation, Money(20m), Money(20m));

        act.Should().Throw<OperationPartOfTransferException>();
    }

    [Fact]
    public void Update_ToAnotherCurrencyAndAccount_AdoptsThem()
    {
        // ADR-0012 §2: валюта операции меняется вместе со счётом (раньше — OperationCurrencyImmutableException).
        var operation = CreateIncome(100m);
        var usdAccount = AccountId.New();
        var newAmount = new Money(100m, Usd);

        Update(operation, newAmount, newAmount, accountId: usdAccount);

        operation.CurrencyId.Should().Be(Usd);
        operation.AccountId.Should().Be(usdAccount);
    }

    [Fact]
    public void Update_ValidChange_UpdatesFieldsAndRaisesOperationUpdatedWithPreviousDate()
    {
        var operation = CreateIncome(100m, new DateOnly(2026, 1, 10));
        var newDate = new DateOnly(2026, 1, 5);
        var newTypeId = OperationTypeId.New();

        operation.Update(
            operation.WalletId, operation.AccountId, newTypeId, OperationEffectKind.Income, Money(150m), newDate,
            adjustmentMode: null, Money(150m), spillParts: null);

        operation.Amount.Amount.Should().Be(150m);
        operation.OperationDate.Should().Be(newDate);
        operation.OperationTypeId.Should().Be(newTypeId);
        var updatedEvent = operation.DomainEvents.OfType<OperationUpdated>().Single();
        updatedEvent.OperationDate.Should().Be(newDate);
        updatedEvent.PreviousOperationDate.Should().Be(new DateOnly(2026, 1, 10));
    }

    [Fact]
    public void Update_ToAnotherWallet_UpdatesWalletAndAccountAndRaisesOperationUpdatedWithPrevious()
    {
        var operation = CreateIncome(100m, new DateOnly(2026, 1, 10));
        var previousWalletId = operation.WalletId;
        var previousAccountId = operation.AccountId;
        var newWalletId = WalletId.New();
        var newAccountId = AccountId.New();
        var newDate = new DateOnly(2026, 1, 5);

        Update(operation, Money(150m), Money(150m), newDate, newWalletId, newAccountId);

        operation.WalletId.Should().Be(newWalletId);
        operation.AccountId.Should().Be(newAccountId);
        operation.AppliedDelta.Amount.Should().Be(150m);

        var updatedEvent = operation.DomainEvents.OfType<OperationUpdated>().Single();
        updatedEvent.WalletId.Should().Be(newWalletId);
        updatedEvent.PreviousWalletId.Should().Be(previousWalletId);
        updatedEvent.OperationDate.Should().Be(newDate);
        updatedEvent.PreviousOperationDate.Should().Be(new DateOnly(2026, 1, 10));
        updatedEvent.AffectedAccountIds.Should().Equal(newAccountId);
        updatedEvent.PreviousAffectedAccountIds.Should().Equal(previousAccountId);
    }

    [Fact]
    public void Update_SameWallet_RaisesOperationUpdatedWithPreviousWalletIdEqualToCurrent()
    {
        var operation = CreateIncome(100m, new DateOnly(2026, 1, 10));

        Update(operation, Money(120m), Money(120m));

        var updatedEvent = operation.DomainEvents.OfType<OperationUpdated>().Single();
        updatedEvent.PreviousWalletId.Should().Be(operation.WalletId);
        updatedEvent.WalletId.Should().Be(operation.WalletId);
    }

    [Fact]
    public void Update_DeletedOperation_ThrowsOperationIsDeletedExceptionAndKeepsState()
    {
        var operation = CreateIncome(100m, new DateOnly(2026, 1, 10));
        operation.SoftDelete();
        var updatedAt = operation.UpdatedAt;
        var walletId = operation.WalletId;

        var act = () => Update(operation, Money(999m), Money(999m), new DateOnly(2026, 1, 5), WalletId.New());

        act.Should().Throw<OperationIsDeletedException>();
        operation.Amount.Amount.Should().Be(100m);
        operation.WalletId.Should().Be(walletId);
        operation.OperationDate.Should().Be(new DateOnly(2026, 1, 10));
        operation.UpdatedAt.Should().Be(updatedAt);
        operation.DomainEvents.OfType<OperationUpdated>().Should().BeEmpty();
    }

    [Fact]
    public void Update_AfterRestore_IsAllowedAgain()
    {
        var operation = CreateIncome(100m);
        operation.SoftDelete();
        operation.Restore();

        var act = () => Update(operation, Money(150m), Money(150m));

        act.Should().NotThrow();
        operation.Amount.Amount.Should().Be(150m);
    }

    // ---- Soft delete / restore (ADR-0002, §3) ----

    [Fact]
    public void SoftDelete_OperationPartOfTransfer_ThrowsOperationPartOfTransferException()
    {
        var (_, sourceOperation, _) = CreateTransfer();

        var act = () => sourceOperation.SoftDelete();

        act.Should().Throw<OperationPartOfTransferException>();
    }

    [Fact]
    public void SoftDelete_StandaloneOperation_SetsDeletedAtWithoutTouchingUpdatedAt()
    {
        var operation = CreateIncome();
        var updatedAt = operation.UpdatedAt;

        operation.SoftDelete();

        operation.IsDeleted.Should().BeTrue();
        operation.UpdatedAt.Should().Be(updatedAt);
    }

    [Fact]
    public void SoftDelete_RaisesOperationDeletedEventWithAffectedAccounts()
    {
        var usdAccount = AccountId.New();
        var operation = Create(
            OperationEffectKind.Expense, Money(150m), Money(-100m), parts: [new SpillPartSpec(usdAccount, Usd, 54m, 50m, 1.08m, false)],
            date: new DateOnly(2026, 3, 1));

        operation.SoftDelete();

        var deletedEvent = operation.DomainEvents.OfType<OperationDeleted>().Single();
        deletedEvent.WalletId.Should().Be(operation.WalletId);
        deletedEvent.OperationDate.Should().Be(new DateOnly(2026, 3, 1));
        deletedEvent.AffectedAccountIds.Should().Equal(operation.AccountId, usdAccount);
        operation.SpillParts.Should().ContainSingle("the parts stay with the deleted operation");
    }

    [Fact]
    public void SoftDelete_StandaloneOperation_SetsDeletedAtAndRaisesEventWithOperationId()
    {
        var operation = CreateIncome(100m, new DateOnly(2026, 3, 1));
        var before = DateTimeOffset.UtcNow;

        operation.SoftDelete();

        operation.IsDeleted.Should().BeTrue();
        operation.DeletedAt.Should().NotBeNull().And.BeOnOrAfter(before);
        operation.DomainEvents.OfType<OperationDeleted>().Single().OperationId.Should().Be(operation.Id);
    }

    [Fact]
    public void SoftDelete_AlreadyDeleted_DoesNotChangeDeletedAtOrRaiseSecondEvent()
    {
        var operation = CreateIncome();
        operation.SoftDelete();
        var deletedAt = operation.DeletedAt;

        var act = () => operation.SoftDelete();

        act.Should().Throw<OperationAlreadyDeletedException>();
        operation.DeletedAt.Should().Be(deletedAt);
        operation.DomainEvents.OfType<OperationDeleted>().Should().ContainSingle();
    }

    [Fact]
    public void Restore_DeletedOperation_ClearsDeletedAtAndRaisesOperationRestoredWithDate()
    {
        var operation = CreateIncome(100m, new DateOnly(2026, 3, 1));
        operation.SoftDelete();

        operation.Restore();

        operation.IsDeleted.Should().BeFalse();
        operation.DeletedAt.Should().BeNull();
        var restored = operation.DomainEvents.OfType<OperationRestored>().Single();
        restored.OperationId.Should().Be(operation.Id);
        restored.WalletId.Should().Be(operation.WalletId);
        restored.OperationDate.Should().Be(new DateOnly(2026, 3, 1));
        restored.AffectedAccountIds.Should().Equal(operation.AccountId);
    }

    [Fact]
    public void Restore_DoesNotTouchUpdatedAtNorAppliedDelta()
    {
        var operation = CreateIncome(100m);
        var updatedAt = operation.UpdatedAt;
        operation.SoftDelete();

        operation.Restore();

        operation.UpdatedAt.Should().Be(updatedAt, "UpdatedAt is the moment of a content edit; delete/restore moments live in DeletedAt and audit");
        operation.AppliedDelta.Amount.Should().Be(100m);
    }

    [Fact]
    public void Restore_NotDeletedOperation_ThrowsOperationNotDeletedExceptionAndRaisesNothing()
    {
        var operation = CreateIncome();

        var act = () => operation.Restore();

        act.Should().Throw<OperationNotDeletedException>();
        operation.DomainEvents.OfType<OperationRestored>().Should().BeEmpty();
    }

    [Fact]
    public void Restore_OperationPartOfTransfer_ThrowsOperationPartOfTransferException()
    {
        var (_, sourceOperation, _) = CreateTransfer();

        var act = () => sourceOperation.Restore();

        act.Should().Throw<OperationPartOfTransferException>();
    }

    [Fact]
    public void SoftDeleteThenRestoreThenSoftDelete_IsAllowed()
    {
        var operation = CreateIncome();

        operation.SoftDelete();
        operation.Restore();
        var act = () => operation.SoftDelete();

        act.Should().NotThrow();
        operation.IsDeleted.Should().BeTrue();
    }

    [Fact]
    public void EnsureNotDeleted_ActiveOperation_DoesNotThrow()
    {
        var operation = CreateIncome();

        var act = () => operation.EnsureNotDeleted();

        act.Should().NotThrow();
    }
}
