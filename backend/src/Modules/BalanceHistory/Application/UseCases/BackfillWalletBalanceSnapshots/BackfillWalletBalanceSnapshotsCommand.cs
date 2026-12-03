using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;
using MediatR;

namespace LupexWallet.BalanceHistory.Application;

/// <summary>
/// Scheduled/startup balance snapshot pass for a single account (ADR-0003, §3/§4; ADR-0013 §8): creates the
/// missing snapshots and refreshes the existing ones from (latest snapshot date of the account + 1), or from
/// the account's AccountingStartDate if it has no snapshots yet, up to today. Sent by
/// BalanceSnapshotSchedulerHostedService once per account so that, as a command, it goes through
/// TransactionBehavior (ADR-0001, §4/§6): the snapshot writes, their AuditEntry records (Audit
/// subscribers run from SavedChangesAsync) and the wallet advisory lock share one transaction.
/// </summary>
public sealed record BackfillAccountBalanceSnapshotsCommand(AccountId AccountId) : IRequest, ICommand<Unit>;

public sealed class BackfillAccountBalanceSnapshotsCommandHandler(
    IBalanceSnapshotRepository repository,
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

        var latestSnapshotDate = await repository.GetLatestSnapshotDateAsync(request.AccountId, cancellationToken);
        var fromDate = latestSnapshotDate?.AddDays(1) ?? account.AccountingStartDate;

        await recalculationService.RecalculateAccountFromAsync(request.AccountId, fromDate, cancellationToken);
    }
}

/// <summary>
/// The same pass for every account of a wallet in one transaction. Kept for callers that address a wallet
/// (integration-test helpers, manual runs); the scheduler sends <see cref="BackfillAccountBalanceSnapshotsCommand"/>.
/// </summary>
public sealed record BackfillWalletBalanceSnapshotsCommand(WalletId WalletId) : IRequest, ICommand<Unit>;

public sealed class BackfillWalletBalanceSnapshotsCommandHandler(
    IBalanceSnapshotRepository repository,
    IWalletBalanceGateway walletGateway,
    BalanceRecalculationService recalculationService) : IRequestHandler<BackfillWalletBalanceSnapshotsCommand>
{
    public async Task Handle(BackfillWalletBalanceSnapshotsCommand request, CancellationToken cancellationToken)
    {
        var accounts = await walletGateway.GetAccountsAsync(request.WalletId, cancellationToken);
        foreach (var account in accounts)
        {
            var latestSnapshotDate = await repository.GetLatestSnapshotDateAsync(account.Id, cancellationToken);
            var fromDate = latestSnapshotDate?.AddDays(1) ?? account.AccountingStartDate;

            await recalculationService.RecalculateAccountFromAsync(account.Id, fromDate, cancellationToken);
        }
    }
}
