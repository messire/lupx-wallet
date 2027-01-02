using LupexWallet.BuildingBlocks.Infrastructure;
using LupexWallet.Debts.Application;
using LupexWallet.Debts.Domain;
using LupexWallet.Funds.Application;
using LupexWallet.Operations.Application;
using LupexWallet.Operations.Domain;
using LupexWallet.SharedKernel;
using MediatR;

namespace LupexWallet.Funds.Infrastructure;

/// <summary>
/// ADR-0010 §4, B9 (ADR-0001 §2 way e; ADR-0013 §5; ADR-0032 §4): a loan payment releases the reserve of the funds linked to the
/// loan in the paying wallet by the payment distribution (addressed positions on the paying accounts by their parts, then general
/// positions within the rest), in the same transaction as the payment. The postings (and the payment rates of the spill parts)
/// are read from the operation facts. A spending of the fund itself releases its reserve inside RecordFundSpendingCommand.
/// Registered in AddFundsModule.
/// </summary>
public sealed class FundsLoanPaymentRecordedHandler(ISender sender, PaymentFactsReader factsReader)
    : INotificationHandler<DomainEventNotification<LoanPaymentRecorded>>
{
    public async Task Handle(DomainEventNotification<LoanPaymentRecorded> notification, CancellationToken cancellationToken)
    {
        var e = notification.DomainEvent;
        var fact = (await factsReader.ReadAsync([e.OperationId], cancellationToken)).Find(e.OperationId);
        if (fact is null || fact.IsDeleted)
        {
            return;
        }

        await sender.Send(
            new ReleaseLinkedReserveCommand(
                null, e.LoanId.Value, new PaymentReleaseContext(e.OperationId, e.WalletId, fact.CurrencyId, fact.OperationDate, fact.Postings)),
            cancellationToken);
    }
}

/// <summary>
/// The spending or loan payment expense was soft-deleted: every position gets back exactly what the operation released from it,
/// once (ADR-0032 §4). A no-op for operations that released nothing.
/// </summary>
public sealed class FundsOperationDeletedHandler(ISender sender)
    : INotificationHandler<DomainEventNotification<OperationDeleted>>
{
    public Task Handle(DomainEventNotification<OperationDeleted> notification, CancellationToken cancellationToken) =>
        sender.Send(new RestoreLinkedReserveCommand(notification.DomainEvent.OperationId.Value), cancellationToken);
}

/// <summary>
/// The spending or loan payment expense was restored: it releases the reserve again, like a new spending/payment from the
/// operation's current wallet, by its current postings (review of stage 1: an edited operation releases what `spent` counts),
/// with the payment rate or the rate on the operation date (ADR-0032 §4; not the current rate, §5 example 3). A fund that still
/// keeps an active release of the operation is a repeat — no-op (#174 clarification 3). A no-op for other operations. Review
/// v0.4.0, R3: the parts are scaled down when the operation is worth more than what the fund (or the loan) still needed before
/// the restore, and nothing is released for a closed fund, a cancelled loan or a target already covered. Issue #46 (Р6): what the
/// operation is worth is its current amount from the transaction facts. The wallet of the release is the wallet of the
/// transaction's Main posting (<c>WalletIds[0]</c>). Review S7, R2: a restored transaction that is no longer an expense releases
/// nothing.
/// </summary>
public sealed class FundsOperationRestoredHandler(
    ISender sender, IFundRepository funds, PaymentFactsReader factsReader, IDebtObligationsLookup obligations, FundViewBuilder viewBuilder)
    : INotificationHandler<DomainEventNotification<OperationRestored>>
{
    private readonly LinkedReserveReleaseAgain _releaseAgain = new(sender, funds, factsReader, obligations, viewBuilder);

    public Task Handle(DomainEventNotification<OperationRestored> notification, CancellationToken cancellationToken) =>
        _releaseAgain.RunAsync(
            notification.DomainEvent.OperationId, notification.DomainEvent.WalletIds[0], PaymentReleaseIntent.Restore, [], false,
            cancellationToken);
}

/// <summary>
/// Review S7, R2 (issue #46 §4; ADR-0014, «Реализация: отклонения и уточнения»): a linked expense that stops being an expense when
/// its type is changed (UC-13: to an income or a delta adjustment) is handled exactly like a deleted one — the reserve it released
/// comes back by <see cref="RestoreLinkedReserveCommand"/>; one that becomes an expense again is handled like a restored one
/// (<see cref="FundsOperationRestoredHandler"/>). Issue #159 (ADR-0032 §4 «редактирование отменяет старое распределение и
/// применяет новое атомарно»): an expense that stays an expense (amount, accounts, date or wallet edited) is distributed again
/// from its current facts, planned after a virtual cancellation of its previous lines, in the same transaction; the previous
/// wallets are locked too (ascending WalletId). Unchanged facts are a repeat — no-op; an edit that changed no money fact
/// (<see cref="OperationUpdated.MoneyFactsChanged"/>: only the description or the type) is not sent at all.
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
            await _releaseAgain.RunAsync(e.OperationId, e.WalletIds[0], PaymentReleaseIntent.Restore, [], false, cancellationToken);
        }
        else if (wasExpense && isExpense && e.MoneyFactsChanged)
        {
            // An edit of the description or of the type alone never distributes (#159, critic GPT_FIX 0201): also for a payment
            // without a processed-facts row (processed before the migration, or paid before a fund was linked to the loan).
            await _releaseAgain.RunAsync(
                e.OperationId, e.WalletIds[0], PaymentReleaseIntent.Edit, e.PreviousWalletIds, e.OperationDate != e.PreviousOperationDate,
                cancellationToken);
        }
    }
}

/// <summary>The release of a linked expense that counts again (restored, an expense again) or was edited.</summary>
internal sealed class LinkedReserveReleaseAgain(
    ISender sender, IFundRepository funds, PaymentFactsReader factsReader, IDebtObligationsLookup obligations, FundViewBuilder viewBuilder)
{
    public async Task RunAsync(
        OperationId operationId,
        WalletId walletId,
        PaymentReleaseIntent intent,
        IReadOnlyList<WalletId> previousWalletIds,
        bool dateChanged,
        CancellationToken cancellationToken)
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
                fund.Id.Value, null, facts.Find(operationId)!, walletId, value.ConvertedAmount, remainingWithout,
                spending.ManualRate, fund.CurrencyId, intent, previousWalletIds, dateChanged, cancellationToken);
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
        await ReleaseAsync(
            null, payment.ObligationId, paymentFacts.Find(operationId)!, walletId, payment.Amount, payment.RemainingWithoutPayment,
            null, null, intent, previousWalletIds, dateChanged, cancellationToken);
    }

    /// <param name="worth">What the operation is worth in the obligation currency; null — unknown (no rate).</param>
    private async Task ReleaseAsync(
        Guid? fundId,
        Guid? loanId,
        OperationFact fact,
        WalletId walletId,
        decimal? worth,
        decimal remainingWithout,
        decimal? manualRate,
        CurrencyId? fundCurrencyId,
        PaymentReleaseIntent intent,
        IReadOnlyList<WalletId> previousWalletIds,
        bool dateChanged,
        CancellationToken cancellationToken)
    {
        // Nothing is left to pay on the target: a restore releases nothing; an edit cancels what the operation released.
        var factor = remainingWithout <= 0m ? 0m : worth is { } w && w > remainingWithout ? remainingWithout / w : 1m;
        if (factor == 0m && intent != PaymentReleaseIntent.Edit)
        {
            return;
        }

        var context = new PaymentReleaseContext(fact.OperationId, walletId, fact.CurrencyId, fact.OperationDate, fact.Postings)
        {
            Intent = intent,
            Factor = factor,
            ManualRate = manualRate,
            ManualRateCurrencyId = fundCurrencyId,
            PreviousWalletIds = previousWalletIds,
            DateChanged = dateChanged,
        };
        await sender.Send(new ReleaseLinkedReserveCommand(fundId, loanId, context), cancellationToken);
    }
}
