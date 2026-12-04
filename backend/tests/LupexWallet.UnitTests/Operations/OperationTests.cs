using FluentAssertions;
using LupexWallet.Operations.Domain;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Operations;

/// <summary>
/// Агрегат Operation (ADR-0014 §1; ddd-model.md §2.4): фабрики дохода/расхода/корректировки дельтой, проводки,
/// части списания расхода (ADR-0012 §2, ADR-0013 §5), правка с переносом на другой кошелёк/счёт и сменой вида,
/// мягкое удаление и восстановление, счета и кошельки в событиях.
/// </summary>
public sealed class OperationTests
{
    private static readonly CurrencyId Currency = new(Guid.NewGuid());
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static Money Money(decimal amount) => new(amount, Currency);
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    private static Operation CreateIncome(decimal amount = 100m, DateOnly? date = null, AccountId? accountId = null) =>
        Operation.CreateIncome(
            OperationId.New(), WalletId.New(), accountId ?? AccountId.New(), OperationTypeId.New(), Money(amount), date ?? Today);

    private static Operation CreateExpense(
        decimal amount, IReadOnlyList<SpillPartSpec> parts, AccountId? accountId = null, WalletId? walletId = null) =>
        Operation.CreateExpense(
            OperationId.New(), walletId ?? WalletId.New(), accountId ?? AccountId.New(), OperationTypeId.New(), Money(amount), Today,
            parts);

    private static void Update(
        Operation operation, Money amount, DateOnly? date = null, WalletId? walletId = null, AccountId? accountId = null,
        OperationKind kind = OperationKind.Income, IReadOnlyList<SpillPartSpec>? parts = null) =>
        operation.UpdateRegular(
            kind, walletId ?? operation.WalletId, accountId ?? operation.AccountId,
            operation.OperationTypeId ?? OperationTypeId.New(), amount, date ?? operation.OperationDate, parts);

    private static SpillPartSpec Part(AccountId accountId, decimal taken = 54m, decimal covered = 50m) =>
        new(accountId, Usd, taken, covered, Rate: 1.08m, IsManualRate: false);

    // ---- Factories ----

    [Fact]
    public void CreateIncome_HasOneMainPostingWithPositiveAmount()
    {
        var accountId = AccountId.New();
        var operation = CreateIncome(100m, accountId: accountId);

        operation.Kind.Should().Be(OperationKind.Income);
        operation.Amount.Amount.Should().Be(100m);
        operation.AccountId.Should().Be(accountId);
        var main = operation.Postings.Single();
        main.Role.Should().Be(PostingRole.Main);
        main.Id.Should().Be(operation.Id.Value, "the Main posting carries the transaction id");
        main.Amount.Should().Be(100m);
        main.CurrencyId.Should().Be(Currency);
        main.TransactionKind.Should().Be(OperationKind.Income);
        operation.SpillPostings.Should().BeEmpty();
        operation.TransferTarget.Should().BeNull();
        operation.AdjustmentMode.Should().BeNull();
        operation.StatedBalance.Should().BeNull();
        var created = operation.DomainEvents.OfType<OperationCreated>().Single();
        created.Kind.Should().Be(OperationKind.Income);
        created.AffectedAccountIds.Should().Equal(accountId);
        created.WalletIds.Should().Equal(operation.WalletId);
    }

    [Fact]
    public void CreateExpense_WithoutParts_HasNegativeMainPosting()
    {
        var operation = CreateExpense(40m, []);

        operation.Kind.Should().Be(OperationKind.Expense);
        operation.Amount.Amount.Should().Be(40m);
        operation.Postings.Single().Amount.Should().Be(-40m);
    }

    [Fact]
    public void CreateDeltaAdjustment_KeepsTheSignAndHasDeltaMode()
    {
        var operation = Operation.CreateDeltaAdjustment(
            OperationId.New(), WalletId.New(), AccountId.New(), OperationTypeId.New(), Money(-50m), Today);

        operation.Kind.Should().Be(OperationKind.DeltaAdjustment);
        operation.AdjustmentMode.Should().Be(AdjustmentMode.Delta);
        operation.Amount.Amount.Should().Be(-50m);
        operation.Postings.Single().Amount.Should().Be(-50m);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void CreateIncome_NonPositiveAmount_ThrowsOperationAmountMustBePositiveException(decimal amount)
    {
        var act = () => CreateIncome(amount);

        act.Should().Throw<OperationAmountMustBePositiveException>();
    }

    [Fact]
    public void CreateExpense_NonPositiveAmount_ThrowsOperationAmountMustBePositiveException()
    {
        var act = () => CreateExpense(0m, []);

        act.Should().Throw<OperationAmountMustBePositiveException>();
    }

    // ---- ValidateRegularInput ----

    [Fact]
    public void ValidateRegularInput_DeltaAdjustmentWithoutMode_ThrowsAdjustmentModeRequiredException()
    {
        var act = () => Operation.ValidateRegularInput(OperationKind.DeltaAdjustment, 10m, null);

        act.Should().Throw<AdjustmentModeRequiredException>();
    }

    [Theory]
    [InlineData(OperationKind.Income)]
    [InlineData(OperationKind.Expense)]
    public void ValidateRegularInput_NonAdjustmentWithMode_ThrowsAdjustmentModeNotAllowedException(OperationKind kind)
    {
        var act = () => Operation.ValidateRegularInput(kind, 10m, AdjustmentMode.Delta);

        act.Should().Throw<AdjustmentModeNotAllowedException>();
    }

    [Theory]
    [InlineData(OperationKind.Income)]
    [InlineData(OperationKind.Expense)]
    public void ValidateRegularInput_IncomeOrExpenseWithNonPositiveAmount_Throws(OperationKind kind)
    {
        var act = () => Operation.ValidateRegularInput(kind, 0m, null);

        act.Should().Throw<OperationAmountMustBePositiveException>();
    }

    [Fact]
    public void ValidateRegularInput_DeltaAdjustmentWithNegativeAmount_DoesNotThrow()
    {
        var act = () => Operation.ValidateRegularInput(OperationKind.DeltaAdjustment, -50m, AdjustmentMode.Delta);

        act.Should().NotThrow();
    }

    [Theory]
    [InlineData(OperationKind.Transfer)]
    [InlineData(OperationKind.StatedBalanceCorrection)]
    public void ValidateRegularInput_KindNotOfAnOperationType_ThrowsDirectOperationCreationNotAllowed(OperationKind kind)
    {
        var act = () => Operation.ValidateRegularInput(kind, 10m, null);

        act.Should().Throw<DirectOperationCreationNotAllowedForBehaviorException>();
    }

    // ---- Spill postings (ADR-0012 §2, ADR-0013 §5) ----

    [Fact]
    public void CreateExpense_WithSpillPart_StoresSpillPostingAndReportsAllAffectedAccounts()
    {
        // Пример владельца: 100 EUR + 100 USD, расход −150 EUR → −100 EUR со счёта EUR, 50 EUR покрыто со счёта USD.
        var walletId = WalletId.New();
        var eurAccount = AccountId.New();
        var usdAccount = AccountId.New();

        var operation = CreateExpense(150m, [Part(usdAccount)], eurAccount, walletId);

        operation.PrimaryPosting.Amount.Should().Be(-100m);
        var spill = operation.SpillPostings.Single();
        spill.Role.Should().Be(PostingRole.Spill);
        spill.WalletId.Should().Be(walletId);
        spill.AccountId.Should().Be(usdAccount);
        spill.CurrencyId.Should().Be(Usd);
        spill.Amount.Should().Be(-54m, "a spill posting is stored signed — taken from the account");
        spill.CoveredAmount.Should().Be(50m);
        spill.Rate.Should().Be(1.08m);
        spill.Id.Should().NotBe(operation.Id.Value);
        operation.AffectedAccountIds.Should().Equal(eurAccount, usdAccount);
        operation.WalletIds.Should().Equal(walletId);
        operation.DomainEvents.OfType<OperationCreated>().Single().AffectedAccountIds.Should().Equal(eurAccount, usdAccount);
    }

    [Fact]
    public void CreateExpense_PartsCoveringEverything_LeavesZeroMainPosting()
    {
        var operation = CreateExpense(50m, [Part(AccountId.New())]);

        operation.PrimaryPosting.Amount.Should().Be(0m);
    }

    [Fact]
    public void CreateExpense_SpillPartOnAccountC_ThrowsInvalidSpillParts()
    {
        var accountId = AccountId.New();

        var act = () => CreateExpense(100m, [Part(accountId, 10m, 10m)], accountId);

        act.Should().Throw<InvalidSpillPartsException>();
    }

    [Fact]
    public void CreateExpense_TwoPartsOnOneAccount_ThrowsInvalidSpillParts()
    {
        var other = AccountId.New();

        var act = () => CreateExpense(100m, [Part(other, 10m, 10m), Part(other, 5m, 5m)]);

        act.Should().Throw<InvalidSpillPartsException>();
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(10, 0)]
    [InlineData(-1, 10)]
    public void CreateExpense_NonPositivePartAmounts_ThrowsInvalidSpillParts(decimal taken, decimal covered)
    {
        var act = () => CreateExpense(100m, [Part(AccountId.New(), taken, covered)]);

        act.Should().Throw<InvalidSpillPartsException>();
    }

    [Fact]
    public void CreateExpense_PartsCoveringMoreThanAmount_ThrowsInvalidSpillParts()
    {
        var act = () => CreateExpense(100m, [Part(AccountId.New(), 120m, 110m)]);

        act.Should().Throw<InvalidSpillPartsException>();
    }

    [Fact]
    public void UpdateRegular_IncomeWithSpillParts_ThrowsInvalidSpillParts()
    {
        var operation = CreateIncome();

        var act = () => Update(operation, Money(100m), parts: [Part(AccountId.New(), 10m, 10m)]);

        act.Should().Throw<InvalidSpillPartsException>();
    }

    // ---- UpdateRegular (UC-13) ----

    [Fact]
    public void UpdateRegular_ExpenseWithoutParts_KeepsTheCurrentSpill()
    {
        var other = AccountId.New();
        var operation = CreateExpense(150m, [Part(other)]);
        var spillId = operation.SpillPostings.Single().Id;

        Update(operation, Money(200m), kind: OperationKind.Expense, parts: null);

        operation.PrimaryPosting.Amount.Should().Be(-150m);
        var spill = operation.SpillPostings.Single();
        spill.AccountId.Should().Be(other);
        spill.Amount.Should().Be(-54m);
        spill.Id.Should().Be(spillId, "a posting on an account that stays keeps its row");
    }

    [Fact]
    public void UpdateRegular_ExpenseWithEmptyParts_RemovesSpillAndReportsPreviousAccounts()
    {
        var accountC = AccountId.New();
        var other = AccountId.New();
        var operation = CreateExpense(150m, [Part(other)], accountC);
        operation.ClearDomainEvents();

        Update(operation, Money(150m), kind: OperationKind.Expense, parts: []);

        operation.Postings.Should().ContainSingle().Which.Amount.Should().Be(-150m);
        var updated = operation.DomainEvents.OfType<OperationUpdated>().Single();
        updated.AffectedAccountIds.Should().Equal(accountC);
        updated.PreviousAffectedAccountIds.Should().Equal(accountC, other);
    }

    [Fact]
    public void UpdateRegular_ToAnotherCurrencyAndAccount_AdoptsThem()
    {
        var operation = CreateIncome();
        var usdAccount = AccountId.New();

        Update(operation, new Money(7m, Usd), accountId: usdAccount);

        operation.CurrencyId.Should().Be(Usd);
        operation.AccountId.Should().Be(usdAccount);
        operation.PrimaryPosting.CurrencyId.Should().Be(Usd);
        operation.PrimaryPosting.Amount.Should().Be(7m);
        operation.PrimaryPosting.Id.Should().NotBe(Guid.Empty);
    }

    [Fact]
    public void UpdateRegular_ToAnotherKind_FollowsTheBehaviorOfTheNewType()
    {
        var operation = CreateIncome(100m);

        Update(operation, Money(30m), kind: OperationKind.Expense, parts: []);

        operation.Kind.Should().Be(OperationKind.Expense);
        operation.PrimaryPosting.Amount.Should().Be(-30m);
        operation.PrimaryPosting.TransactionKind.Should().Be(OperationKind.Expense);
        operation.DomainEvents.OfType<OperationUpdated>().Single().Kind.Should().Be(OperationKind.Expense);
    }

    [Fact]
    public void UpdateRegular_ValidChange_UpdatesFieldsAndRaisesOperationUpdatedWithPreviousDate()
    {
        var originalDate = Today.AddDays(-3);
        var operation = CreateIncome(100m, originalDate);
        var updatedAtBefore = operation.UpdatedAt;
        var newDate = Today.AddDays(-1);

        Update(operation, Money(250m), newDate);

        operation.Amount.Amount.Should().Be(250m);
        operation.OperationDate.Should().Be(newDate);
        operation.PrimaryPosting.OperationDate.Should().Be(newDate);
        operation.UpdatedAt.Should().BeOnOrAfter(updatedAtBefore);
        var updated = operation.DomainEvents.OfType<OperationUpdated>().Single();
        updated.OperationDate.Should().Be(newDate);
        updated.PreviousOperationDate.Should().Be(originalDate);
    }

    [Fact]
    public void UpdateRegular_ToAnotherWallet_RaisesOperationUpdatedWithPreviousWallet()
    {
        var operation = CreateIncome();
        var previousWallet = operation.WalletId;
        var previousAccount = operation.AccountId;
        var newWallet = WalletId.New();
        var newAccount = AccountId.New();

        Update(operation, Money(100m), walletId: newWallet, accountId: newAccount);

        operation.WalletId.Should().Be(newWallet);
        operation.AccountId.Should().Be(newAccount);
        var updated = operation.DomainEvents.OfType<OperationUpdated>().Single();
        updated.WalletIds.Should().Equal(newWallet);
        updated.PreviousWalletIds.Should().Equal(previousWallet);
        updated.AffectedAccountIds.Should().Equal(newAccount);
        updated.PreviousAffectedAccountIds.Should().Equal(previousAccount);
    }

    [Fact]
    public void UpdateRegular_SameWallet_PreviousWalletEqualsCurrent()
    {
        var operation = CreateIncome();

        Update(operation, Money(50m));

        var updated = operation.DomainEvents.OfType<OperationUpdated>().Single();
        updated.PreviousWalletIds.Should().Equal(updated.WalletIds);
    }

    [Fact]
    public void UpdateRegular_DeletedOperation_ThrowsOperationIsDeletedExceptionAndKeepsState()
    {
        var operation = CreateIncome(100m);
        operation.SoftDelete();
        operation.ClearDomainEvents();

        var act = () => Update(operation, Money(200m));

        act.Should().Throw<OperationIsDeletedException>();
        operation.Amount.Amount.Should().Be(100m);
        operation.DomainEvents.Should().BeEmpty();
    }

    [Fact]
    public void UpdateRegular_AfterRestore_IsAllowedAgain()
    {
        var operation = CreateIncome(100m);
        operation.SoftDelete();
        operation.Restore();

        Update(operation, Money(300m));

        operation.Amount.Amount.Should().Be(300m);
    }

    [Fact]
    public void UpdateRegular_Correction_ThrowsCorrectionNotEditable()
    {
        var correction = Operation.CreateStatedBalanceCorrection(
            OperationId.New(), WalletId.New(), AccountId.New(), Currency, Today, 100m);

        var act = () => Update(correction, Money(10m));

        act.Should().Throw<CorrectionNotEditableException>();
    }

    // ---- Lifecycle ----

    [Fact]
    public void SoftDelete_SetsDeletedAtWithoutTouchingUpdatedAt()
    {
        var operation = CreateIncome();
        var updatedAt = operation.UpdatedAt;

        operation.SoftDelete();

        operation.IsDeleted.Should().BeTrue();
        operation.DeletedAt.Should().NotBeNull();
        operation.UpdatedAt.Should().Be(updatedAt);
    }

    [Fact]
    public void SoftDelete_RaisesOperationDeletedWithKindAccountsAndWallet()
    {
        var accountC = AccountId.New();
        var other = AccountId.New();
        var operation = CreateExpense(150m, [Part(other)], accountC);
        operation.ClearDomainEvents();

        operation.SoftDelete();

        var deleted = operation.DomainEvents.OfType<OperationDeleted>().Single();
        deleted.OperationId.Should().Be(operation.Id);
        deleted.Kind.Should().Be(OperationKind.Expense);
        deleted.OperationDate.Should().Be(operation.OperationDate);
        deleted.AffectedAccountIds.Should().Equal(accountC, other);
        deleted.WalletIds.Should().Equal(operation.WalletId);
    }

    [Fact]
    public void SoftDelete_DoesNotChangePostings()
    {
        var operation = CreateIncome(100m);

        operation.SoftDelete();

        operation.Postings.Single().Amount.Should().Be(100m);
    }

    [Fact]
    public void SoftDelete_AlreadyDeleted_ThrowsAndKeepsDeletedAt()
    {
        var operation = CreateIncome();
        operation.SoftDelete();
        var deletedAt = operation.DeletedAt;
        operation.ClearDomainEvents();

        var act = () => operation.SoftDelete();

        act.Should().Throw<OperationAlreadyDeletedException>();
        operation.DeletedAt.Should().Be(deletedAt);
        operation.DomainEvents.Should().BeEmpty();
    }

    [Fact]
    public void Restore_DeletedOperation_ClearsDeletedAtAndRaisesOperationRestored()
    {
        var operation = CreateIncome(date: Today.AddDays(-2));
        operation.SoftDelete();
        operation.ClearDomainEvents();

        operation.Restore();

        operation.DeletedAt.Should().BeNull();
        var restored = operation.DomainEvents.OfType<OperationRestored>().Single();
        restored.OperationDate.Should().Be(Today.AddDays(-2));
        restored.AffectedAccountIds.Should().Equal(operation.AccountId);
        restored.WalletIds.Should().Equal(operation.WalletId);
    }

    [Fact]
    public void Restore_NotDeleted_ThrowsOperationNotDeletedException()
    {
        var operation = CreateIncome();
        operation.ClearDomainEvents();

        var act = () => operation.Restore();

        act.Should().Throw<OperationNotDeletedException>();
        operation.DomainEvents.Should().BeEmpty();
    }

    [Fact]
    public void SoftDeleteThenRestoreThenSoftDelete_IsAllowed()
    {
        var operation = CreateIncome();

        operation.SoftDelete();
        operation.Restore();
        operation.SoftDelete();

        operation.IsDeleted.Should().BeTrue();
    }

    [Fact]
    public void EnsureNotDeleted_ActiveOperation_DoesNotThrow()
    {
        var act = () => CreateIncome().EnsureNotDeleted();

        act.Should().NotThrow();
    }
}
