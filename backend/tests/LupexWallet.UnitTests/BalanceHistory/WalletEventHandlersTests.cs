using FluentAssertions;
using LupexWallet.BalanceHistory.Application;
using LupexWallet.BalanceHistory.Domain;
using LupexWallet.BalanceHistory.Infrastructure;
using LupexWallet.BuildingBlocks.Infrastructure;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Domain;
using NSubstitute;
using Xunit;
using static LupexWallet.UnitTests.BalanceHistory.BalanceHistoryTestData;

namespace LupexWallet.UnitTests.BalanceHistory;

/// <summary>
/// Wallets event subscribers (ADR-0002, §2; К8, ADR-0013 §9): snapshots are derived data — removed with the wallet
/// (all accounts) or with an account (that account only), BalanceSnapshotDeleted for audit, under the wallet lock.
/// An account currency is immutable (ADR-0014 §7), so there is no currency-change subscriber.
/// </summary>
public sealed class WalletEventHandlersTests
{
    private static readonly CurrencyId OldCurrency = new(Guid.NewGuid());
    private static readonly CurrencyId NewCurrency = new(Guid.NewGuid());

    private readonly IBalanceSnapshotRepository _repository = Substitute.For<IBalanceSnapshotRepository>();
    private readonly IBalanceHistoryUnitOfWork _unitOfWork = Substitute.For<IBalanceHistoryUnitOfWork>();

    [Fact]
    public async Task WalletDeleted_RemovesTheSnapshotsOfEveryAccountUnderTheWalletLockAndSavesOnce()
    {
        var walletId = WalletId.New();
        var eur = Account(walletId, OldCurrency);
        var usd = Account(walletId, NewCurrency);
        var snapshots = new[] { Snapshot(eur, Today, 1m), Snapshot(usd, Today, 2m) };
        _repository.GetAllForWalletAsync(walletId, Arg.Any<CancellationToken>()).Returns(snapshots);

        await new WalletDeletedHandler(_repository, _unitOfWork).Handle(
            new DomainEventNotification<WalletDeleted>(new WalletDeleted(walletId)), CancellationToken.None);

        foreach (var snapshot in snapshots)
        {
            _repository.Received(1).Remove(snapshot);
            snapshot.DomainEvents.OfType<BalanceSnapshotDeleted>().Should().ContainSingle();
        }

        Received.InOrder(() =>
        {
            _unitOfWork.AcquireWalletLockAsync(walletId, Arg.Any<CancellationToken>());
            _repository.GetAllForWalletAsync(walletId, Arg.Any<CancellationToken>());
            _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task WalletDeleted_NoSnapshots_DoesNotSave()
    {
        var walletId = WalletId.New();
        _repository.GetAllForWalletAsync(walletId, Arg.Any<CancellationToken>()).Returns(Array.Empty<BalanceSnapshot>());

        await new WalletDeletedHandler(_repository, _unitOfWork).Handle(
            new DomainEventNotification<WalletDeleted>(new WalletDeleted(walletId)), CancellationToken.None);

        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AccountRemoved_RemovesOnlyThatAccountsSnapshotsUnderTheWalletLock()
    {
        var walletId = WalletId.New();
        var account = Account(walletId, NewCurrency);
        var snapshot = Snapshot(account, Today, 5m);
        _repository.GetAllForAccountAsync(account.Id, Arg.Any<CancellationToken>()).Returns(new[] { snapshot });

        await new AccountRemovedHandler(_repository, _unitOfWork).Handle(
            new DomainEventNotification<AccountRemoved>(new AccountRemoved(walletId, account.Id, NewCurrency)), CancellationToken.None);

        _repository.Received(1).Remove(snapshot);
        snapshot.DomainEvents.OfType<BalanceSnapshotDeleted>().Should().ContainSingle()
            .Which.AccountId.Should().Be(account.Id);
        await _repository.DidNotReceive().GetAllForWalletAsync(Arg.Any<WalletId>(), Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).AcquireWalletLockAsync(walletId, Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }
}
