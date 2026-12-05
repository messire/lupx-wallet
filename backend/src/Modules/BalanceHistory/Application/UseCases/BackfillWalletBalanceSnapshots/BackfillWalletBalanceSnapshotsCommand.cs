using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using MediatR;

namespace LupexWallet.BalanceHistory.Application;

/// <summary>
/// Scheduled/startup balance snapshot pass for a single account (ADR-0003, §3/§4; ADR-0013 §8): recalculates the
/// whole range [AccountingStartDate .. today] — creates the missing snapshots and corrects every existing one that
/// differs from the journal (only changed snapshots are written and audited). Starting from the latest snapshot + 1,
/// as before, never healed a wrong snapshot in the past (issue #46, П46.12: snapshots written by a second backend
/// that shared the production DB until 2026-11-29 kept a deleted income for 17–29 Nov). Sent by
/// BalanceSnapshotSchedulerHostedService once per account so that, as a command, it goes through
/// TransactionBehavior (ADR-0001, §4/§6): the snapshot writes, their AuditEntry records (Audit
/// subscribers run from SavedChangesAsync) and the wallet advisory lock share one transaction.
/// </summary>
public sealed record BackfillAccountBalanceSnapshotsCommand(AccountId AccountId) : IRequest, ICommand<Unit>;

public sealed class BackfillAccountBalanceSnapshotsCommandHandler(
    IWalletBalanceGateway walletGateway,
    BalanceRecalculationService recalculationService) : IRequestHandler<BackfillAccountBalanceSnapshotsCommand>
{
    public async Task Handle(BackfillAccountBalanceSnapshotsCommand request, CancellationToken cancellationToken)
    {
        var account = await walletGateway.GetAccountAsync(request.AccountId, cancellationToken);
        if (account is null)
        {
            // Defensive: a race with a concurrent account/wallet removal.
            return;
        }

        await recalculationService.RecalculateAccountFromAsync(request.AccountId, account.AccountingStartDate, cancellationToken);
    }
}

/// <summary>
/// The same pass for every account of a wallet in one transaction. Kept for callers that address a wallet
/// (integration-test helpers, manual runs); the scheduler sends <see cref="BackfillAccountBalanceSnapshotsCommand"/>.
/// </summary>
public sealed record BackfillWalletBalanceSnapshotsCommand(WalletId WalletId) : IRequest, ICommand<Unit>;

public sealed class BackfillWalletBalanceSnapshotsCommandHandler(
    IWalletBalanceGateway walletGateway,
    BalanceRecalculationService recalculationService) : IRequestHandler<BackfillWalletBalanceSnapshotsCommand>
{
    public async Task Handle(BackfillWalletBalanceSnapshotsCommand request, CancellationToken cancellationToken)
    {
        var accounts = await walletGateway.GetAccountsAsync(request.WalletId, cancellationToken);
        foreach (var account in accounts)
        {
            await recalculationService.RecalculateAccountFromAsync(account.Id, account.AccountingStartDate, cancellationToken);
        }
    }
}
