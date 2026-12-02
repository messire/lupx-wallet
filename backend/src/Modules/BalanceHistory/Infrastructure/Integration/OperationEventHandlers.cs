using LupexWallet.BalanceHistory.Application;
using LupexWallet.BuildingBlocks.Infrastructure;
using LupexWallet.Operations.Domain;
using LupexWallet.SharedKernel;
using MediatR;

namespace LupexWallet.BalanceHistory.Infrastructure;

/// <summary>
/// Subscribers to Operations domain events (ADR-0001) — live in Infrastructure, not
/// Application, because they reference DomainEventNotification&lt;T&gt; (BuildingBlocks.
/// Infrastructure, a MediatR wrapper) and Operations.Domain (event types): the Application
/// layer must not depend on another module's Infrastructure (high-level-architecture.md, §2).
/// Registered manually in BalanceHistoryModuleExtensions.
///
/// Stage 2 (ADR-0013 §1, §8): snapshots are per account, so each event recalculates the accounts it
/// names in AffectedAccountIds (account C and the accounts of its spill parts). An event without them
/// (published before Operations fills the field) recalculates every account of the wallet — correct,
/// only more work.
///
/// TransferCreated/TransferDeleted/TransferRestored don't need separate subscribers — both
/// "legs" of a transfer already raise OperationCreated/OperationDeleted/OperationRestored,
/// so both accounts are recalculated through the leg events (ADR-0002, §3).
/// </summary>
internal static class AccountCascade
{
    /// <summary>Recalculates each account from its date; <paramref name="walletFallbacks"/> — wallets whose accounts are unknown.</summary>
    public static async Task RunAsync(
        BalanceRecalculationService recalculationService,
        IReadOnlyDictionary<AccountId, DateOnly> accounts,
        IReadOnlyList<(WalletId WalletId, DateOnly FromDate)> walletFallbacks,
        CancellationToken cancellationToken)
    {
        foreach (var (walletId, fromDate) in walletFallbacks)
        {
            await recalculationService.RecalculateWalletFromAsync(walletId, fromDate, cancellationToken);
        }

        foreach (var (accountId, fromDate) in accounts)
        {
            await recalculationService.RecalculateAccountFromAsync(accountId, fromDate, cancellationToken);
        }
    }

    public static Task RunAsync(
        BalanceRecalculationService recalculationService,
        WalletId walletId,
        IReadOnlyList<AccountId>? affectedAccountIds,
        DateOnly fromDate,
        CancellationToken cancellationToken)
    {
        var builder = new Builder();
        builder.Add(walletId, affectedAccountIds, fromDate);
        return builder.RunAsync(recalculationService, cancellationToken);
    }

    public sealed class Builder
    {
        private readonly Dictionary<AccountId, DateOnly> _accounts = [];
        private readonly Dictionary<WalletId, DateOnly> _wallets = [];

        public void Add(WalletId walletId, IReadOnlyList<AccountId>? accountIds, DateOnly fromDate)
        {
            if (accountIds is null)
            {
                _wallets[walletId] = _wallets.TryGetValue(walletId, out var known) && known < fromDate ? known : fromDate;
                return;
            }

            foreach (var accountId in accountIds)
            {
                _accounts[accountId] = _accounts.TryGetValue(accountId, out var known) && known < fromDate ? known : fromDate;
            }
        }

        public Task RunAsync(BalanceRecalculationService recalculationService, CancellationToken cancellationToken) =>
            AccountCascade.RunAsync(
                recalculationService, _accounts, _wallets.Select(w => (w.Key, w.Value)).ToList(), cancellationToken);
    }
}

public sealed class OperationCreatedHandler(BalanceRecalculationService recalculationService)
    : INotificationHandler<DomainEventNotification<OperationCreated>>
{
    public Task Handle(DomainEventNotification<OperationCreated> notification, CancellationToken cancellationToken)
    {
        var e = notification.DomainEvent;
        return AccountCascade.RunAsync(recalculationService, e.WalletId, e.AffectedAccountIds, e.OperationDate, cancellationToken);
    }
}

/// <summary>
/// UC-13 and stage 2: the operation may move to another wallet, account or currency, and its spill parts may
/// change. The previous accounts are recalculated from PreviousOperationDate (where the operation's effect is no
/// longer counted), the current ones from OperationDate (where it starts); an account in both — from the earlier.
/// </summary>
public sealed class OperationUpdatedHandler(BalanceRecalculationService recalculationService)
    : INotificationHandler<DomainEventNotification<OperationUpdated>>
{
    public Task Handle(DomainEventNotification<OperationUpdated> notification, CancellationToken cancellationToken)
    {
        var e = notification.DomainEvent;
        var builder = new AccountCascade.Builder();
        builder.Add(e.PreviousWalletId, e.PreviousAffectedAccountIds, e.PreviousOperationDate);
        builder.Add(e.WalletId, e.AffectedAccountIds, e.OperationDate);
        return builder.RunAsync(recalculationService, cancellationToken);
    }
}

public sealed class OperationDeletedHandler(BalanceRecalculationService recalculationService)
    : INotificationHandler<DomainEventNotification<OperationDeleted>>
{
    public Task Handle(DomainEventNotification<OperationDeleted> notification, CancellationToken cancellationToken)
    {
        var e = notification.DomainEvent;
        return AccountCascade.RunAsync(recalculationService, e.WalletId, e.AffectedAccountIds, e.OperationDate, cancellationToken);
    }
}

/// <summary>Restoring a soft-deleted operation brings its effect back (ADR-0002, §3) — same cascade as deletion, from the operation date (ADR-0003, §2).</summary>
public sealed class OperationRestoredHandler(BalanceRecalculationService recalculationService)
    : INotificationHandler<DomainEventNotification<OperationRestored>>
{
    public Task Handle(DomainEventNotification<OperationRestored> notification, CancellationToken cancellationToken)
    {
        var e = notification.DomainEvent;
        return AccountCascade.RunAsync(recalculationService, e.WalletId, e.AffectedAccountIds, e.OperationDate, cancellationToken);
    }
}

/// <summary>
/// The system changed the amount of a balance correction (ADR-0003, §6). The correction is an
/// ordinary operation row on its account with its own applied delta, so the cascade is the same
/// as for an edit, from the correction's date.
/// </summary>
public sealed class CorrectionRecalculatedHandler(BalanceRecalculationService recalculationService)
    : INotificationHandler<DomainEventNotification<CorrectionRecalculated>>
{
    public Task Handle(DomainEventNotification<CorrectionRecalculated> notification, CancellationToken cancellationToken)
    {
        var e = notification.DomainEvent;
        return AccountCascade.RunAsync(
            recalculationService, e.WalletId, e.AccountId is { } accountId ? [accountId] : null, e.OperationDate, cancellationToken);
    }
}
