using LupexWallet.BuildingBlocks.Infrastructure;
using LupexWallet.Debts.Application;
using LupexWallet.Debts.Domain;
using LupexWallet.Funds.Application;
using LupexWallet.Operations.Domain;
using LupexWallet.SharedKernel;
using MediatR;

namespace LupexWallet.Funds.Infrastructure;

/// <summary>
/// ADR-0010 §4, B9 (ADR-0001 §2 way e; ADR-0013 §5): a loan payment releases the reserve of the funds linked to the
/// loan on every account of the paying wallet the expense touched, by its part on that account, in the same transaction
/// as the payment. A spending of the fund itself releases its reserve inside RecordFundSpendingCommand. Registered in
/// AddFundsModule.
/// </summary>
public sealed class FundsLoanPaymentRecordedHandler(ISender sender)
    : INotificationHandler<DomainEventNotification<LoanPaymentRecorded>>
{
    public Task Handle(DomainEventNotification<LoanPaymentRecorded> notification, CancellationToken cancellationToken)
    {
        var e = notification.DomainEvent;
        // Every payment carries its shares (review W3 N3: no fallback to an account with the wallet's id, which may be gone).
        var shares = e.AccountShares.Where(s => s.Amount > 0m).Select(s => new LinkedReleaseShare(s.AccountId, s.Amount)).ToList();
        return sender.Send(
            new ReleaseLinkedReserveCommand(null, e.LoanId.Value, e.WalletId.Value, e.OperationId.Value, shares),
            cancellationToken);
    }
}

/// <summary>
/// The spending or loan payment expense was soft-deleted: the reserve it released comes back within the free funds of
/// each account. A no-op for operations that released nothing.
/// </summary>
public sealed class FundsOperationDeletedHandler(ISender sender)
    : INotificationHandler<DomainEventNotification<OperationDeleted>>
{
    public Task Handle(DomainEventNotification<OperationDeleted> notification, CancellationToken cancellationToken) =>
        sender.Send(new RestoreLinkedReserveCommand(notification.DomainEvent.OperationId.Value), cancellationToken);
}

/// <summary>
/// The spending or loan payment expense was restored: it releases the reserve again, like a new spending/payment from
/// the operation's current wallet, on every account the operation touches now, by its current part there (review of
/// stage 1: an edited operation releases what `spent` counts, not the amount recorded at linking). A no-op for other
/// operations. Review v0.4.0, R3: the release is not more than what the fund (or the loan) still needed before the
/// restore (its target/amount minus the other counted spendings/payments) — the parts are scaled down proportionally
/// when the operation is worth more than that — and nothing is released for a closed fund, a cancelled loan or a target
/// already covered: a restore never takes a reserve there is nothing left to pay on.
/// Issue #46 (Р6; ADR-0010 §3 "an edited amount is picked up as is"): what the operation is worth is its current amount
/// from the transaction facts for a loan payment too — the same rule as for a fund spending (before, the loan used the
/// amount recorded at linking). The wallet of the release is the wallet of the transaction's Main posting
/// (<c>WalletIds[0]</c>). Review S7, R2: a restored transaction that is no longer an expense (its type was changed to
/// an income or a delta adjustment) releases nothing — it is not counted in `spent` either.
/// </summary>
public sealed class FundsOperationRestoredHandler(
    ISender sender, IFundRepository funds, PaymentFactsReader factsReader, IDebtObligationsLookup obligations, FundViewBuilder viewBuilder)
    : INotificationHandler<DomainEventNotification<OperationRestored>>
{
    private readonly LinkedReserveReleaseAgain _releaseAgain = new(sender, funds, factsReader, obligations, viewBuilder);

    public Task Handle(DomainEventNotification<OperationRestored> notification, CancellationToken cancellationToken) =>
        _releaseAgain.RunAsync(notification.DomainEvent.OperationId, notification.DomainEvent.WalletIds[0], cancellationToken);
}

/// <summary>
/// Review S7, R2 (issue #46 §4; ADR-0014, «Реализация: отклонения и уточнения»): a linked expense that stops being an
/// expense when its type is changed (UC-13: to an income or a delta adjustment) is handled exactly like a deleted one —
/// the reserve it released comes back by <see cref="RestoreLinkedReserveCommand"/>; one that becomes an expense again is
/// handled like a restored one (<see cref="FundsOperationRestoredHandler"/>). No new rule: "not an expense" is treated
/// as "deleted" by the rules already in force. Other edits keep the previous behavior (the release is not recalculated).
/// </summary>
public sealed class FundsOperationUpdatedHandler(
    ISender sender, IFundRepository funds, PaymentFactsReader factsReader, IDebtObligationsLookup obligations, FundViewBuilder viewBuilder)
    : INotificationHandler<DomainEventNotification<OperationUpdated>>
{
    private readonly LinkedReserveReleaseAgain _releaseAgain = new(sender, funds, factsReader, obligations, viewBuilder);

    public async Task Handle(DomainEventNotification<OperationUpdated> notification, CancellationToken cancellationToken)
    {
        var e = notification.DomainEvent;
        var wasExpense = e.PreviousKind == OperationKind.Expense;
        var isExpense = e.Kind == OperationKind.Expense;

        if (wasExpense && !isExpense)
        {
            await sender.Send(new RestoreLinkedReserveCommand(e.OperationId.Value), cancellationToken);
        }
        else if (!wasExpense && isExpense)
        {
            await _releaseAgain.RunAsync(e.OperationId, e.WalletIds[0], cancellationToken);
        }
    }
}

/// <summary>The release of a linked expense that counts again (restored, or its type made it an expense again).</summary>
internal sealed class LinkedReserveReleaseAgain(
    ISender sender, IFundRepository funds, PaymentFactsReader factsReader, IDebtObligationsLookup obligations, FundViewBuilder viewBuilder)
{
    public async Task RunAsync(OperationId operationId, WalletId walletId, CancellationToken cancellationToken)
    {
        var fund = await funds.GetBySpendingOperationAsync(operationId, cancellationToken);
        if (fund is not null)
        {
            if (!fund.IsActive)
            {
                return;
            }

            var spending = fund.FindSpending(operationId)!;
            var facts = await factsReader.ReadAsync(fund.Spendings.Select(s => s.OperationId), cancellationToken);
            if (!facts.IsLiveExpense(operationId))
            {
                return;
            }

            var spentWithout = await viewBuilder.CountedSpentAsync(fund, facts, cancellationToken, except: operationId);
            var remainingWithout = fund.Remaining(spentWithout);

            // The release follows the operation as it is now (it may have been edited after linking), the same value
            // that `spent` counts. The restored operation is always found (no copies to fall back to, issue #46 Р5).
            var value = await viewBuilder.ValueSpendingAsync(fund, spending, facts, cancellationToken);
            if (value is null)
            {
                return;
            }

            await ReleaseAsync(
                fund.Id.Value, null, operationId, walletId, facts.AccountShares(operationId), value.ConvertedAmount,
                remainingWithout, cancellationToken);
            return;
        }

        var payment = await obligations.FindPaymentByOperationAsync(operationId, cancellationToken);
        if (payment is null || payment.IsObligationCancelled)
        {
            return;
        }

        var paymentFacts = await factsReader.ReadAsync([operationId], cancellationToken);
        if (!paymentFacts.IsLiveExpense(operationId))
        {
            return;
        }

        // The restored operation is always found; no fallback to an account with the wallet's id (review W3 N3).
        var paymentShares = paymentFacts.AccountShares(operationId);
        await ReleaseAsync(
            null, payment.ObligationId, operationId, walletId, paymentShares, payment.Amount, payment.RemainingWithoutPayment,
            cancellationToken);
    }

    /// <param name="worth">What the operation is worth in the obligation currency; null — unknown (no rate).</param>
    private async Task ReleaseAsync(
        Guid? fundId,
        Guid? loanId,
        OperationId operationId,
        WalletId walletId,
        IReadOnlyList<AccountShare> shares,
        decimal? worth,
        decimal remainingWithout,
        CancellationToken cancellationToken)
    {
        if (remainingWithout <= 0m || shares.Count == 0)
        {
            return;
        }

        var factor = worth is { } w && w > remainingWithout ? remainingWithout / w : 1m;
        var releaseShares = shares
            .Select(s => new LinkedReleaseShare(s.AccountId, s.Amount * factor, s.Amount))
            .Where(s => s.Amount > 0m)
            .ToList();
        if (releaseShares.Count == 0)
        {
            return;
        }

        await sender.Send(
            new ReleaseLinkedReserveCommand(fundId, loanId, walletId.Value, operationId.Value, releaseShares),
            cancellationToken);
    }
}
