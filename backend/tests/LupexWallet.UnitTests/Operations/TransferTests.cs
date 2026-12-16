using FluentAssertions;
using LupexWallet.Operations.Domain;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.Operations;

/// <summary>
/// Перевод — транзакция вида Transfer с проводками TransferSource/TransferTarget (ADR-0014 §1, §3; ADR-0012 §3):
/// разные счета, равенство сумм в одной валюте (Q10 — без комиссии), курс и признак ручного курса для разных валют,
/// атомарное удаление/восстановление одной датой удаления, запрет правки.
/// </summary>
public sealed class TransferTests
{
    private static readonly CurrencyId Currency = new(Guid.NewGuid());
    private static readonly CurrencyId Usd = new(Guid.NewGuid());
    private static Money Money(decimal amount) => new(amount, Currency);
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    private static Operation Create(
        Money amount, Money targetAmount, bool isManualRate = false, WalletId? sourceWallet = null, AccountId? sourceAccount = null,
        WalletId? targetWallet = null, AccountId? targetAccount = null) =>
        Operation.CreateTransfer(
            OperationId.New(), sourceWallet ?? WalletId.New(), sourceAccount ?? AccountId.New(), targetWallet ?? WalletId.New(),
            targetAccount ?? AccountId.New(), amount, targetAmount, Today, isManualRate);

    [Fact]
    public void Create_SameSourceAndTargetAccount_ThrowsTransferSameAccountException()
    {
        var walletId = WalletId.New();
        var accountId = AccountId.New();

        var act = () => Create(Money(10m), Money(10m), sourceWallet: walletId, sourceAccount: accountId, targetWallet: walletId,
            targetAccount: accountId);

        act.Should().Throw<TransferSameAccountException>();
    }

    [Fact]
    public void Create_NonPositiveAmount_ThrowsOperationAmountMustBePositiveException()
    {
        var act = () => AccountTestSupport.CreateTransfer(WalletId.New(), WalletId.New(), Money(0m), Today);

        act.Should().Throw<OperationAmountMustBePositiveException>();
    }

    [Fact]
    public void Create_Valid_ProducesTwoOppositePostings()
    {
        var sourceWalletId = WalletId.New();
        var targetWalletId = WalletId.New();
        var date = new DateOnly(2026, 5, 1);

        var transfer = AccountTestSupport.CreateTransfer(sourceWalletId, targetWalletId, Money(75m), date);

        transfer.Kind.Should().Be(OperationKind.Transfer);
        transfer.IsTransfer.Should().BeTrue();
        transfer.OperationTypeId.Should().BeNull();
        transfer.AdjustmentMode.Should().BeNull();
        transfer.Amount.Amount.Should().Be(75m);
        transfer.WalletId.Should().Be(sourceWalletId);
        transfer.WalletIds.Should().Equal(sourceWalletId, targetWalletId);

        var source = transfer.PrimaryPosting;
        source.Role.Should().Be(PostingRole.TransferSource);
        source.WalletId.Should().Be(sourceWalletId);
        source.Amount.Should().Be(-75m, "списание уменьшает баланс исходного счёта");

        var target = transfer.TransferTarget!;
        target.WalletId.Should().Be(targetWalletId);
        target.Amount.Should().Be(75m, "зачисление увеличивает баланс целевого счёта");
        target.Rate.Should().Be(1m);
        target.IsManualRate.Should().BeFalse();
        target.OperationDate.Should().Be(date);
    }

    [Fact]
    public void Create_BetweenTwoAccountsOfOneWallet_IsAllowedAndReportsOneWallet()
    {
        var walletId = WalletId.New();

        var transfer = Create(Money(10m), Money(10m), sourceWallet: walletId, targetWallet: walletId);

        transfer.WalletIds.Should().Equal(walletId);
        transfer.AffectedAccountIds.Should().HaveCount(2);
    }

    [Fact]
    public void Create_DifferentCurrencies_StoresTargetCurrencyRateAndManualFlag()
    {
        var transfer = Create(Money(100m), new Money(108m, Usd), isManualRate: true);

        var target = transfer.TransferTarget!;
        target.CurrencyId.Should().Be(Usd);
        target.Amount.Should().Be(108m);
        target.Rate.Should().Be(1.08m);
        target.IsManualRate.Should().BeTrue();
        transfer.CurrencyId.Should().Be(Currency);
    }

    [Fact]
    public void Create_SameCurrencyWithManualFlag_IgnoresTheFlag()
    {
        var transfer = Create(Money(10m), Money(10m), isManualRate: true);

        transfer.TransferTarget!.IsManualRate.Should().BeFalse();
    }

    [Fact]
    public void Create_SameCurrencyDifferentTargetAmount_ThrowsTransferTargetAmountMismatchException()
    {
        var act = () => Create(Money(10m), Money(11m));

        act.Should().Throw<TransferTargetAmountMismatchException>();
    }

    [Fact]
    public void Create_NonPositiveTargetAmount_ThrowsTransferTargetAmountMustBePositiveException()
    {
        var act = () => Create(Money(10m), new Money(0m, Usd));

        act.Should().Throw<TransferTargetAmountMustBePositiveException>();
    }

    [Fact]
    public void Create_RaisesOperationCreatedWithBothAccountsAndWallets()
    {
        var transfer = Create(Money(10m), Money(10m));

        var created = transfer.DomainEvents.OfType<OperationCreated>().Single();
        created.Kind.Should().Be(OperationKind.Transfer);
        created.AffectedAccountIds.Should().Equal(transfer.AffectedAccountIds);
        created.WalletIds.Should().Equal(transfer.WalletIds);
    }

    [Fact]
    public void SoftDelete_DeletesTheWholeTransferAtOnce()
    {
        var transfer = Create(Money(10m), Money(10m));
        transfer.ClearDomainEvents();

        transfer.SoftDelete();

        transfer.IsDeleted.Should().BeTrue();
        transfer.Postings.Select(p => p.Amount).Should().Equal(-10m, 10m);
        var deleted = transfer.DomainEvents.OfType<OperationDeleted>().Single();
        deleted.Kind.Should().Be(OperationKind.Transfer);
        deleted.AffectedAccountIds.Should().Equal(transfer.AffectedAccountIds);
        deleted.WalletIds.Should().Equal(transfer.WalletIds);
    }

    [Fact]
    public void SoftDelete_AlreadyDeleted_ThrowsTransferAlreadyDeletedExceptionAndKeepsDeletedAt()
    {
        var transfer = Create(Money(10m), Money(10m));
        transfer.SoftDelete();
        var deletedAt = transfer.DeletedAt;

        var act = () => transfer.SoftDelete();

        act.Should().Throw<TransferAlreadyDeletedException>();
        transfer.DeletedAt.Should().Be(deletedAt);
    }

    [Fact]
    public void Restore_RaisesOperationRestoredWithBothWallets()
    {
        var transfer = Create(Money(10m), Money(10m));
        transfer.SoftDelete();
        transfer.ClearDomainEvents();

        transfer.Restore();

        transfer.IsDeleted.Should().BeFalse();
        var restored = transfer.DomainEvents.OfType<OperationRestored>().Single();
        restored.WalletIds.Should().Equal(transfer.WalletIds);
        restored.AffectedAccountIds.Should().Equal(transfer.AffectedAccountIds);
    }

    [Fact]
    public void Restore_NotDeleted_ThrowsTransferNotDeletedException()
    {
        var transfer = Create(Money(10m), Money(10m));

        var act = () => transfer.Restore();

        act.Should().Throw<TransferNotDeletedException>();
    }

    [Fact]
    public void SoftDeleteThenRestoreThenSoftDelete_IsAllowed()
    {
        var transfer = Create(Money(10m), Money(10m));

        transfer.SoftDelete();
        transfer.Restore();
        transfer.SoftDelete();

        transfer.IsDeleted.Should().BeTrue();
    }

    [Fact]
    public void EnsureEditable_Transfer_ThrowsTransferNotEditableEvenWhenDeleted()
    {
        var transfer = Create(Money(10m), Money(10m));
        transfer.SoftDelete();

        var act = () => transfer.EnsureEditable();

        act.Should().Throw<TransferNotEditableException>();
    }

    [Fact]
    public void UpdateRegular_Transfer_ThrowsTransferNotEditable()
    {
        var transfer = Create(Money(10m), Money(10m));

        var act = () => transfer.UpdateRegular(
            OperationKind.Income, transfer.WalletId, transfer.AccountId, OperationTypeId.New(), Money(5m), Today, null);

        act.Should().Throw<TransferNotEditableException>();
    }

    // ---- Issue #120: optional fee on top of the transfer amount (ADR-0012 §3, ADR-0014 §3; owner, 2026-12-16) ----

    private static Operation CreateWithFee(Money transferAmount, Money targetAmount, TransferFee? fee, bool isManualRate = false) =>
        Operation.CreateTransfer(
            OperationId.New(), WalletId.New(), AccountId.New(), WalletId.New(), AccountId.New(), transferAmount, targetAmount,
            Today, isManualRate, fee);

    [Fact]
    public void Create_WithoutFee_PostingsRateAndFeeUnchanged()
    {
        var transfer = CreateWithFee(Money(100m), new Money(108m, Usd), fee: null, isManualRate: true);

        transfer.Postings.Select(p => p.Amount).Should().Equal(-100m, 108m);
        transfer.Amount.Should().Be(Money(100m));
        transfer.TransferTarget!.Rate.Should().Be(1.08m);
        transfer.TransferTarget.IsManualRate.Should().BeTrue();
        transfer.FeeMode.Should().BeNull();
        transfer.FeeValue.Should().BeNull();
        transfer.FeeAmount.Should().BeNull();
        transfer.Fee.Should().BeNull();
        transfer.TransferAmount.Should().Be(Money(100m));
    }

    [Theory]
    [InlineData(TransferFeeMode.Fixed)]
    [InlineData(TransferFeeMode.Percent)]
    public void Create_SameCurrencyWithFee_DebitsTransferPlusFeeCreditsTransfer(TransferFeeMode mode)
    {
        var fee = TransferFee.Create(mode, 2m, 100m);

        var transfer = CreateWithFee(Money(100m), Money(100m), fee);

        transfer.Postings.Select(p => p.Amount).Should().Equal(-102m, 100m);
        transfer.Postings.Should().HaveCount(2, "the fee is data of the transaction, not a third posting");
        transfer.Amount.Should().Be(Money(102m), "Amount is the debit G = N + F");
        transfer.FeeMode.Should().Be(mode);
        transfer.FeeValue.Should().Be(2m);
        transfer.FeeAmount.Should().Be(2m);
        transfer.TransferAmount.Should().Be(Money(100m));
        transfer.TransferTarget!.Rate.Should().Be(100m / 102m, "the stored rate stays T / G");
        transfer.TransferTarget.IsManualRate.Should().BeFalse();
    }

    [Fact]
    public void Create_SameCurrencyWithFee_TargetNotTransferAmount_Throws()
    {
        var act = () => CreateWithFee(Money(100m), Money(98m), TransferFee.Create(TransferFeeMode.Fixed, 2m, 100m));

        act.Should().Throw<TransferTargetAmountMismatchException>();
    }

    [Fact]
    public void Create_SameCurrencyWithoutFee_StillRequiresEqualAmounts_Q10()
    {
        var act = () => CreateWithFee(Money(100m), Money(98m), fee: null);

        act.Should().Throw<TransferTargetAmountMismatchException>();
    }

    [Fact]
    public void Create_ConversionWithFee_KeepsTheClientTarget()
    {
        var transfer = CreateWithFee(Money(100m), new Money(110m, Usd), TransferFee.Create(TransferFeeMode.Fixed, 2m, 100m));

        transfer.Postings.Select(p => p.Amount).Should().Equal(-102m, 110m);
        transfer.TransferTarget!.Rate.Should().Be(110m / 102m);
        transfer.TransferAmount.Amount.Should().Be(100m);
    }

    [Fact]
    public void Create_FixedFeeLargerThanTheTransfer_IsAllowed()
    {
        // The fee is charged on top: transferring 1 with a fee of 5 debits 6.
        var transfer = CreateWithFee(Money(1m), Money(1m), TransferFee.Create(TransferFeeMode.Fixed, 5m, 1m));

        transfer.Postings.Select(p => p.Amount).Should().Equal(-6m, 1m);
    }

    [Fact]
    public void Create_ExactDebit_NeverRounded()
    {
        var fee = TransferFee.Create(TransferFeeMode.Percent, 2.5m, 99.99m);

        var transfer = CreateWithFee(Money(99.99m), new Money(109.99m, Usd), fee);

        transfer.FeeAmount.Should().Be(2.49975m);
        transfer.Amount.Amount.Should().Be(102.48975m);
        transfer.PrimaryPosting.Amount.Should().Be(-102.48975m);
    }

    [Fact]
    public void Create_DebitNotRepresentable_Throws()
    {
        var act = () => CreateWithFee(
            Money(79228162514264337593543950335m), new Money(1m, Usd), TransferFee.Create(TransferFeeMode.Fixed, 0.5m, 1m));

        act.Should().Throw<TransferAmountOutOfRangeException>();
    }

    [Fact]
    public void Create_RateOverflowsDecimal_ThrowsOutOfRange()
    {
        var withoutFee = () => CreateWithFee(Money(0.0001m), new Money(79228162514264337593543950335m, Usd), fee: null);
        var withFee = () => CreateWithFee(
            Money(0.0001m), new Money(79228162514264337593543950335m, Usd), TransferFee.Create(TransferFeeMode.Fixed, 0.0001m, 0.0001m));

        withoutFee.Should().Throw<TransferAmountOutOfRangeException>();
        withFee.Should().Throw<TransferAmountOutOfRangeException>();
    }

    [Fact]
    public void Create_RateRoundsToZero_ThrowsOutOfRange()
    {
        var act = () => CreateWithFee(
            Money(100m), new Money(0.0000000000000000000000000001m, Usd), TransferFee.Create(TransferFeeMode.Fixed, 1m, 100m));

        act.Should().Throw<TransferAmountOutOfRangeException>();
    }

    [Fact]
    public void Create_ConversionRateTN_OverflowsWhileTG_Fits_ThrowsOutOfRange()
    {
        // T / G = 2^96-1 / 2 fits; T / N = (2^96-1) / 0.5 does not — the response's conversion rate must fit too.
        var act = () => CreateWithFee(
            Money(0.5m), new Money(79228162514264337593543950335m, Usd), TransferFee.Create(TransferFeeMode.Fixed, 1.5m, 0.5m));

        act.Should().Throw<TransferAmountOutOfRangeException>();
    }

    [Fact]
    public void SoftDeleteAndRestore_WithFee_KeepTheFee()
    {
        var transfer = CreateWithFee(Money(100m), Money(100m), TransferFee.Create(TransferFeeMode.Fixed, 2m, 100m));

        transfer.SoftDelete();
        transfer.Restore();

        transfer.FeeAmount.Should().Be(2m);
        transfer.Postings.Select(p => p.Amount).Should().Equal(-102m, 100m);
    }
}
