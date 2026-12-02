using LupexWallet.BuildingBlocks.Infrastructure;
using LupexWallet.Debts.Application;
using LupexWallet.Debts.Domain;
using LupexWallet.Funds.Application;
using LupexWallet.Operations.Domain;
using MediatR;

namespace LupexWallet.Funds.Infrastructure;

/// <summary>
/// ADR-0010 §4, B9 (ADR-0001 §2 way e): a loan payment releases the reserve of the funds linked to
/// the loan on the paying wallet, in the same transaction as the payment. A spending of the fund itself
/// releases its reserve inside RecordFundSpendingCommand. Registered in AddFundsModule.
/// </summary>
public sealed class FundsLoanPaymentRecordedHandler(ISender sender)
    : INotificationHandler<DomainEventNotification<LoanPaymentRecorded>>
{
    public Task Handle(DomainEventNotification<LoanPaymentRecorded> notification, CancellationToken cancellationToken)
    {
        var e = notification.DomainEvent;
        return sender.Send(
            new ReleaseLinkedReserveCommand(null, e.LoanId.Value, e.WalletId.Value, e.Amount.Amount, e.OperationId.Value),
            cancellationToken);
    }
}

/// <summary>
/// The spending or loan payment expense was soft-deleted: the reserve it released comes back within the
/// wallet's free funds. A no-op for operations that released nothing.
/// </summary>
public sealed class FundsOperationDeletedHandler(ISender sender)
    : INotificationHandler<DomainEventNotification<OperationDeleted>>
{
    public Task Handle(DomainEventNotification<OperationDeleted> notification, CancellationToken cancellationToken) =>
        sender.Send(new RestoreLinkedReserveCommand(notification.DomainEvent.OperationId.Value), cancellationToken);
}

/// <summary>
/// The spending or loan payment expense was restored: it releases the reserve again, like a new spending/payment
/// from the operation's current wallet — for a fund spending, of the operation's current amount (review of stage 1:
/// an edited operation releases what `spent` counts, not the amount recorded at linking). A no-op for other operations.
/// Review v0.4.0, R3: the release is not more than what the fund (or the loan) still needed before the restore
/// (its target/amount minus the other counted spendings/payments), and nothing is released for a closed fund, a
/// cancelled loan or a target already covered — a restore never takes a reserve there is nothing left to pay on.
/// </summary>
public sealed class FundsOperationRestoredHandler(
    ISender sender, IFundRepository funds, PaymentFactsReader factsReader, IDebtObligationsLookup obligations)
    : INotificationHandler<DomainEventNotification<OperationRestored>>
{
    public async Task Handle(DomainEventNotification<OperationRestored> notification, CancellationToken cancellationToken)
    {
        var e = notification.DomainEvent;

        var fund = await funds.GetBySpendingOperationAsync(e.OperationId, cancellationToken);
        if (fund is not null)
        {
            if (!fund.IsActive)
            {
                return;
            }

            var spending = fund.FindSpending(e.OperationId)!;
            var otherIds = fund.Spendings.Where(s => s.OperationId != e.OperationId).Select(s => s.OperationId).ToList();
            var facts = await factsReader.ReadAsync([.. otherIds, e.OperationId], cancellationToken);
            var remainingWithout = fund.Remaining(facts.CountedTotal(otherIds, fund.CurrencyId));
            // The release follows the operation as it is now (it may have been edited after linking), the same amount
            // that `spent` counts; the amount recorded at linking only if the operation's facts are unavailable.
            var currentAmount = facts.Find(e.OperationId) is null
                ? spending.Amount
                : facts.CountedAmount(e.OperationId, fund.CurrencyId);
            await ReleaseAsync(fund.Id.Value, null, e, currentAmount, remainingWithout, cancellationToken);
            return;
        }

        var payment = await obligations.FindPaymentByOperationAsync(e.OperationId, cancellationToken);
        if (payment is null || payment.IsObligationCancelled)
        {
            return;
        }

        await ReleaseAsync(null, payment.ObligationId, e, payment.Amount, payment.RemainingWithoutPayment, cancellationToken);
    }

    private async Task ReleaseAsync(
        Guid? fundId, Guid? loanId, OperationRestored e, decimal recordedAmount, decimal remainingWithout, CancellationToken cancellationToken)
    {
        var amount = Math.Min(recordedAmount, remainingWithout);
        if (amount <= 0m)
        {
            return;
        }

        await sender.Send(
            new ReleaseLinkedReserveCommand(fundId, loanId, e.WalletId.Value, amount, e.OperationId.Value) { PaymentAmount = recordedAmount },
            cancellationToken);
    }
}
