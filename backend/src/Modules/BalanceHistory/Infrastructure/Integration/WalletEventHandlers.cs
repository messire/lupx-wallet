using LupexWallet.BalanceHistory.Application;
using LupexWallet.BalanceHistory.Domain;
using LupexWallet.BuildingBlocks.Infrastructure;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Domain;
using MediatR;

namespace LupexWallet.BalanceHistory.Infrastructure;

/// <summary>
/// Subscribers to Wallets domain events (ADR-0002, §2) — in Infrastructure for the same reason
/// as OperationEventHandlers (DomainEventNotification + another module's Domain, ADR-0001, §2
/// way e); registered manually in BalanceHistoryModuleExtensions.
/// Snapshots are derived data, not wallet history: they are removed with the wallet or the account
/// and rebuilt when the currency changes.
///
/// Not subscribed (ADR-0013 §8): AccountAdded — a new account gets its snapshots from the next
/// operation cascade or the scheduled pass, and the read side computes missing dates on the fly (as for a
/// new wallet before stage 2); AccountArchived — an archived account keeps its history (К8);
/// WalletDisplayCurrencyChanged — the display-currency chart is computed on request, nothing is stored.
/// </summary>
internal static class SnapshotRemoval
{
    /// <summary>
    /// Under the wallet advisory lock (serializes with the scheduled pass), marks every given snapshot
    /// as deleted (<see cref="BalanceSnapshotDeleted"/> for audit), removes it and saves.
    /// </summary>
    public static async Task RemoveAsync(
        IBalanceSnapshotRepository repository,
        IBalanceHistoryUnitOfWork unitOfWork,
        WalletId walletId,
        Func<CancellationToken, Task<IReadOnlyList<BalanceSnapshot>>> load,
        CancellationToken cancellationToken)
    {
        await unitOfWork.AcquireWalletLockAsync(walletId, cancellationToken);

        var snapshots = await load(cancellationToken);
        if (snapshots.Count == 0)
        {
            return;
        }

        foreach (var snapshot in snapshots)
        {
            snapshot.MarkAsDeleted();
            repository.Remove(snapshot);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}

/// <summary>ADR-0002, §2: deleting a wallet removes the snapshots of all its accounts in the same transaction.</summary>
public sealed class WalletDeletedHandler(IBalanceSnapshotRepository repository, IBalanceHistoryUnitOfWork unitOfWork)
    : INotificationHandler<DomainEventNotification<WalletDeleted>>
{
    public Task Handle(DomainEventNotification<WalletDeleted> notification, CancellationToken cancellationToken)
    {
        var walletId = notification.DomainEvent.WalletId;
        return SnapshotRemoval.RemoveAsync(
            repository, unitOfWork, walletId, ct => repository.GetAllForWalletAsync(walletId, ct), cancellationToken);
    }
}

/// <summary>К8, ADR-0013 §9: an account without operations is deleted together with its snapshots.</summary>
public sealed class AccountRemovedHandler(IBalanceSnapshotRepository repository, IBalanceHistoryUnitOfWork unitOfWork)
    : INotificationHandler<DomainEventNotification<AccountRemoved>>
{
    public Task Handle(DomainEventNotification<AccountRemoved> notification, CancellationToken cancellationToken)
    {
        var e = notification.DomainEvent;
        return SnapshotRemoval.RemoveAsync(
            repository, unitOfWork, e.WalletId, ct => repository.GetAllForAccountAsync(e.AccountId, ct), cancellationToken);
    }
}

/// <summary>
/// ADR-0002, §2 (deprecated PUT /wallets/{id}/currency, single-account wallet without operations): the
/// account currency changes even if it has snapshots. BalanceSnapshot.UpdateBalance rejects a currency change,
/// so old snapshots are removed (separate SaveChanges — the same (AccountId, SnapshotDate) key must not be
/// deleted and inserted in one change set) and then rebuilt in the new currency from the accounting start date.
/// </summary>
public sealed class WalletCurrencyChangedHandler(
    IBalanceSnapshotRepository repository,
    IBalanceHistoryUnitOfWork unitOfWork,
    BalanceRecalculationService recalculationService)
    : INotificationHandler<DomainEventNotification<WalletCurrencyChanged>>
{
    public async Task Handle(DomainEventNotification<WalletCurrencyChanged> notification, CancellationToken cancellationToken)
    {
        var walletId = notification.DomainEvent.WalletId;

        await SnapshotRemoval.RemoveAsync(
            repository, unitOfWork, walletId, ct => repository.GetAllForWalletAsync(walletId, ct), cancellationToken);

        // DateOnly.MinValue is clamped to each account's accounting start date.
        await recalculationService.RecalculateWalletFromAsync(walletId, DateOnly.MinValue, cancellationToken);
    }
}
