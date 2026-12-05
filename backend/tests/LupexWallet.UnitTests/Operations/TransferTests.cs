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
}
