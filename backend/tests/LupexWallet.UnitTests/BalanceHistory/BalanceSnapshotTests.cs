using FluentAssertions;
using LupexWallet.BalanceHistory.Domain;
using LupexWallet.SharedKernel;
using Xunit;

namespace LupexWallet.UnitTests.BalanceHistory;

/// <summary>
/// BalanceSnapshot (ddd-model.md, §2.6; ADR-0013 §8): identified by (AccountId, SnapshotDate), WalletId is a
/// denormalized field; every event carries both; UpdateBalance rejects a currency change.
/// </summary>
public sealed class BalanceSnapshotTests
{
    private static readonly CurrencyId Currency = new(Guid.NewGuid());
    private static readonly DateOnly Date = new(2026, 1, 1);

    [Fact]
    public void Create_SetsAccountWalletDateAndBalance()
    {
        var walletId = WalletId.New();
        var accountId = AccountId.New();
        var balance = new Money(500m, Currency);

        var snapshot = BalanceSnapshot.Create(walletId, accountId, Date, balance);

        snapshot.AccountId.Should().Be(accountId);
        snapshot.WalletId.Should().Be(walletId);
        snapshot.SnapshotDate.Should().Be(Date);
        snapshot.Balance.Should().Be(balance);
    }

    [Fact]
    public void Create_RaisesCreatedEventWithAccountAndWallet()
    {
        var walletId = WalletId.New();
        var accountId = AccountId.New();

        var snapshot = BalanceSnapshot.Create(walletId, accountId, Date, new Money(100m, Currency));

        var created = snapshot.DomainEvents.OfType<BalanceSnapshotCreated>().Should().ContainSingle().Subject;
        created.WalletId.Should().Be(walletId);
        created.AccountId.Should().Be(accountId);
        created.SnapshotDate.Should().Be(Date);
        created.Balance.Should().Be(new Money(100m, Currency));
    }

    [Fact]
    public void UpdateBalance_DifferentCurrency_ThrowsInvalidOperationException()
    {
        var snapshot = BalanceSnapshot.Create(WalletId.New(), AccountId.New(), Date, new Money(100m, Currency));

        var act = () => snapshot.UpdateBalance(new Money(100m, new CurrencyId(Guid.NewGuid())));

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void UpdateBalance_RaisesUpdatedEventWithOldAndNewBalanceAndAccount()
    {
        var accountId = AccountId.New();
        var snapshot = BalanceSnapshot.Create(WalletId.New(), accountId, Date, new Money(100m, Currency));

        snapshot.UpdateBalance(new Money(150m, Currency));

        snapshot.Balance.Amount.Should().Be(150m);
        var updated = snapshot.DomainEvents.OfType<BalanceSnapshotUpdated>().Should().ContainSingle().Subject;
        updated.OldBalance.Amount.Should().Be(100m);
        updated.NewBalance.Amount.Should().Be(150m);
        updated.AccountId.Should().Be(accountId);
    }

    [Fact]
    public void MarkAsDeleted_RaisesDeletedEventWithBalanceBeforeRemoval()
    {
        var walletId = WalletId.New();
        var accountId = AccountId.New();
        var snapshot = BalanceSnapshot.Create(walletId, accountId, Date, new Money(42m, Currency));

        snapshot.MarkAsDeleted();

        var deleted = snapshot.DomainEvents.OfType<BalanceSnapshotDeleted>().Should().ContainSingle().Subject;
        deleted.WalletId.Should().Be(walletId);
        deleted.AccountId.Should().Be(accountId);
        deleted.SnapshotDate.Should().Be(Date);
        deleted.Balance.Amount.Should().Be(42m);
    }
}
