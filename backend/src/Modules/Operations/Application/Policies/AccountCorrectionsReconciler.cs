using LupexWallet.Operations.Domain;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;

namespace LupexWallet.Operations.Application;

/// <summary>
/// Merges the persisted journal of an account with the operations of the running command and
/// recalculates all its corrections. Domain events are published only after SaveChanges, so the
/// journal cannot be read back after an intermediate save: the unsaved operations are taken from
/// memory and their persisted rows are excluded from the database read (otherwise an edited
/// operation would be counted twice). The journal of an account is the AppliedDelta of the operations on it plus the
/// spill parts taken from it (ADR-0012 §2).
/// </summary>
public sealed class AccountCorrectionsReconciler(
    IOperationRepository repository,
    IWalletBalanceGateway walletBalanceGateway) : IAccountCorrectionsReconciler
{
    public async Task<decimal> ReconcileAsync(
        AccountId accountId, IReadOnlyCollection<Operation> pendingOperations, CancellationToken cancellationToken)
    {
        var pendingCorrections = pendingOperations.Where(x => x.IsCorrection && x.AccountId == accountId).ToList();

        if (pendingCorrections.Count == 0 && !await repository.AnyCorrectionsAsync(accountId, cancellationToken))
        {
            return 0m;
        }

        var account = await walletBalanceGateway.GetAccountAsync(accountId, cancellationToken)
            ?? throw new AccountReferenceNotFoundException(accountId.Value);

        var corrections = (await repository.GetCorrectionsAsync(accountId, cancellationToken)).ToList();
        foreach (var pending in pendingCorrections.Where(p => corrections.All(c => c.Id != p.Id)))
        {
            corrections.Add(pending);
        }

        var changedIds = pendingOperations.Where(x => !x.IsCorrection).Select(x => x.Id).ToList();

        // Operations after the last stated balance cannot affect any correction, so they are not read.
        DateOnly? lastStatedDate = corrections.Count == 0 ? null : corrections.Max(c => c.OperationDate);
        var ledger = (await repository.GetAccountLedgerAsync(accountId, changedIds, lastStatedDate, cancellationToken)).ToList();
        ledger.AddRange(LedgerOf(accountId, pendingOperations));

        var amounts = StatedBalanceCorrectionCalculator.Calculate(
            account.InitialBalance.Amount,
            ledger,
            corrections.Select(c => new CorrectionInput(c.Id, c.OperationDate, c.StatedBalance!.Value.Amount)));

        var totalChange = 0m;
        foreach (var amount in amounts)
        {
            var correction = corrections.Single(c => c.Id == amount.Id);
            var previous = correction.Amount.Amount;
            correction.ApplyRecalculatedDelta(amount.Amount);
            totalChange += amount.Amount - previous;
        }

        return totalChange;
    }

    /// <summary>The effect of the non-deleted regular operations of the command on the account.</summary>
    internal static IEnumerable<WalletLedgerEntry> LedgerOf(AccountId accountId, IEnumerable<Operation> operations)
    {
        foreach (var operation in operations.Where(x => !x.IsCorrection && !x.IsDeleted))
        {
            if (operation.AccountId == accountId)
            {
                yield return new WalletLedgerEntry(operation.OperationDate, operation.AppliedDelta.Amount);
            }

            foreach (var part in operation.SpillParts.Where(p => p.AccountId == accountId))
            {
                yield return new WalletLedgerEntry(operation.OperationDate, part.Amount);
            }
        }
    }
}
