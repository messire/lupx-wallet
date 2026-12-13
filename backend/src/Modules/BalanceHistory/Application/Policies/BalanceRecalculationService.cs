using LupexWallet.BalanceHistory.Domain;
using LupexWallet.Operations.Application;
using LupexWallet.SharedKernel;
using LupexWallet.Wallets.Application;

namespace LupexWallet.BalanceHistory.Application;

/// <summary>
/// The single balance snapshot recalculation mechanism (ddd-model.md, §2.6:
/// "BalanceRecalculationService"), shared by three triggers that must all use the same
/// balance-on-date algorithm (ADR-0003). Stage 2 (ADR-0012 М13, ADR-0013 §8): snapshots are kept
/// per account, so the unit of recalculation is an account.
/// 1. Cascading recalculation on a retroactive transaction change (Operations domain event
///    handlers, see OperationEventHandlers) — for every account the transaction has a posting on
///    (OperationCreated/Updated/Deleted/Restored.AffectedAccountIds, both sides of a transfer),
///    fromDate = the transaction date (the earlier of old/new on edit).
/// 2./3. Scheduled pass at startup and daily at 12:00 UTC — fromDate = the account's AccountingStartDate
///    (the whole history is checked: missing snapshots are created, wrong ones corrected; issue #46, П46.12).
///
/// Recalculates the range [max(fromDate, account.AccountingStartDate) .. today] inclusive, where today is the business
/// date (ADR-0020 §1, user's time zone; the job launch time stays 12:00 UTC). Existing snapshots keep their dates: a
/// change of the zone neither moves nor duplicates them (idempotency by AccountId + DateOnly)
/// (decided, Q4 — recalculating a single date only is not allowed). The balance on date D is
/// the account's InitialBalance plus the sum of the account's daily deltas with date ≤ D
/// (IWalletOperationsLookup.GetDailyAccountDeltasUpToAsync: the signed amounts of the postings on
/// the account of non-deleted transactions, ADR-0014 §1) — the effect of the transaction kind is
/// computed once in Operations, so it's enough to sum the ready posting amounts.
///
/// Balance corrections (ADR-0003, §6) are ordinary transactions with a posting on the account,
/// so the snapshot on the date of a stated balance equals the stated amount X.
///
/// Concurrency: the per-wallet advisory lock of the account's wallet (the same key Operations takes,
/// re-entrant within one transaction) serializes recalculations of the wallet's accounts.
/// </summary>
public sealed class BalanceRecalculationService(
    IBalanceSnapshotRepository repository,
    IBalanceHistoryUnitOfWork unitOfWork,
    IWalletBalanceGateway walletGateway,
    IWalletOperationsLookup operationsLookup,
    IBusinessDateProvider businessDateProvider)
{
    public async Task RecalculateAccountFromAsync(AccountId accountId, DateOnly fromDate, CancellationToken cancellationToken)
    {
        // The wallet id is needed for the lock key; the account is re-read under the lock. The gateway's read members do
        // not track (review W3 C1), so the second read returns the state committed before the lock was granted.
        var located = await walletGateway.GetAccountAsync(accountId, cancellationToken);
        if (located is null)
        {
            // The account (or its wallet) is already gone; its snapshots are removed by the
            // AccountRemoved/WalletDeleted subscribers (ADR-0002, §2). Not an error: the caller
            // (event handler/background job) must not fail.
            return;
        }

        // Сериализует конкурентные пересчеты счетов кошелька (см. IBalanceHistoryUnitOfWork.
        // AcquireWalletLockAsync) — до чтения/записи слепков, чтобы второй конкурентный
        // вызов не увидел промежуточное состояние первого.
        await unitOfWork.AcquireWalletLockAsync(located.WalletId, cancellationToken);

        var account = await walletGateway.GetAccountAsync(accountId, cancellationToken);
        if (account is null)
        {
            return;
        }

        var today = (await businessDateProvider.GetAsync(cancellationToken)).Today;
        var effectiveFrom = fromDate < account.AccountingStartDate ? account.AccountingStartDate : fromDate;
        if (effectiveFrom > today)
        {
            return;
        }

        var deltas = await operationsLookup.GetDailyAccountDeltasUpToAsync(accountId, today, cancellationToken);
        var deltasBeforeFrom = deltas.Where(d => d.OperationDate < effectiveFrom).Sum(d => d.DeltaAmount);
        var deltasFromByDate = deltas
            .Where(d => d.OperationDate >= effectiveFrom)
            .GroupBy(d => d.OperationDate)
            .ToDictionary(g => g.Key, g => g.Sum(d => d.DeltaAmount));

        var existingSnapshots = (await repository.GetRangeAsync(accountId, effectiveFrom, today, cancellationToken))
            .ToDictionary(s => s.SnapshotDate);

        var runningBalance = account.InitialBalance.Amount + deltasBeforeFrom;

        for (var date = effectiveFrom; date <= today; date = date.AddDays(1))
        {
            if (deltasFromByDate.TryGetValue(date, out var dayDelta))
            {
                runningBalance += dayDelta;
            }

            var balance = new Money(runningBalance, account.CurrencyId);

            if (existingSnapshots.TryGetValue(date, out var existing))
            {
                if (existing.Balance.Amount != balance.Amount)
                {
                    existing.UpdateBalance(balance);
                }
            }
            else
            {
                repository.Add(BalanceSnapshot.Create(account.WalletId, accountId, date, balance));
            }
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Recalculates every account of the wallet (archived included) from <paramref name="fromDate"/> —
    /// for triggers that do not name the accounts (events published before Operations fills
    /// AffectedAccountIds, the wallet-level backfill command, a wallet currency change).
    /// </summary>
    public async Task RecalculateWalletFromAsync(WalletId walletId, DateOnly fromDate, CancellationToken cancellationToken)
    {
        var accounts = await walletGateway.GetAccountsAsync(walletId, cancellationToken);
        foreach (var account in accounts)
        {
            await RecalculateAccountFromAsync(account.Id, fromDate, cancellationToken);
        }
    }
}
