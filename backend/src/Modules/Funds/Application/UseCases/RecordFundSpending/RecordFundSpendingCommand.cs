using LupexWallet.Debts.Application;
using LupexWallet.Funds.Domain;
using LupexWallet.Operations.Application;
using LupexWallet.SharedKernel;
using MediatR;

namespace LupexWallet.Funds.Application;

/// <summary>
/// POST /funds/{id}/spendings (ADR-0010 §4, B13; the former debt repayment): in one transaction creates a regular
/// expense (through Operations — balance, history, audit, account and spill as POST /operations), links it to the fund
/// and releases the fund's reserve on every account the operation touched (account C and the accounts of its parts), by
/// the operation's part on that account, not more than the allocation (B9; ADR-0013 §5). What was released is kept per
/// operation and account (FundLinkedRelease), so a soft delete of the expense brings it back
/// (RestoreLinkedReserveCommand). An account without a reserve of the fund is allowed (open question 4, variant A).
/// Stage 2 (ADR-0012 М8): any wallet; the currency is <see cref="CurrencyId"/> (default — the fund currency); the
/// amount is converted into the fund currency by <see cref="ManualRate"/> or the current rate (400 rate-required
/// without either) and must not exceed the remaining amount in the fund currency.
/// </summary>
public sealed record RecordFundSpendingCommand(Guid FundId, Guid WalletId, Guid OperationTypeId, decimal Amount, DateOnly SpendingDate)
    : IRequest<FundDto>, ICommand<FundDto>
{
    /// <summary>The spending currency; null — the fund currency.</summary>
    public Guid? CurrencyId { get; init; }

    /// <summary>Units of the fund currency per one unit of the spending currency; null — the current rate.</summary>
    public decimal? ManualRate { get; init; }

    /// <summary>Explicit spill parts from other accounts (ADR-0012 М7); null — the server computes them.</summary>
    public IReadOnlyList<OperationPartInput>? Parts { get; init; }
}

public sealed class RecordFundSpendingCommandHandler(
    IFundRepository repository,
    IFundsUnitOfWork unitOfWork,
    PaymentFactsReader factsReader,
    FundSpendingRecorder spendingRecorder,
    CurrentRateConverter rateConverter,
    FundViewBuilder viewBuilder) : IRequestHandler<RecordFundSpendingCommand, FundDto>
{
    public async Task<FundDto> Handle(RecordFundSpendingCommand request, CancellationToken cancellationToken)
    {
        var walletId = new WalletId(request.WalletId);
        var operationTypeId = new OperationTypeId(request.OperationTypeId);

        if (request.ManualRate is { } manual && manual <= 0m)
        {
            throw new FundManualRateMustBePositiveException();
        }

        // Serializes reserve changes on the wallet's accounts (ReservationPolicy); re-entrant for the operation recorder.
        await unitOfWork.AcquireWalletLockAsync(walletId, cancellationToken);

        var fund = await repository.GetByIdAsync(new FundId(request.FundId), cancellationToken)
            ?? throw new FundNotFoundException();
        var currencyId = request.CurrencyId is { } requested ? new CurrencyId(requested) : fund.CurrencyId;

        var facts = await factsReader.ReadAsync(fund.Spendings.Select(s => s.OperationId), cancellationToken);
        var scope = rateConverter.Into(fund.CurrencyId);
        var counted = await FundSpendingValuation.CountedSpentAsync(fund, facts, scope, cancellationToken);

        await spendingRecorder.ValidateAsync(walletId, currencyId, fund.CurrencyId, operationTypeId, request.SpendingDate, cancellationToken);

        // A manual rate for a spending in the fund currency is meaningless: it is ignored (the rate is 1).
        var manualRate = currencyId == fund.CurrencyId ? null : request.ManualRate;
        var converted = await ConvertAsync(request.Amount, currencyId, manualRate, scope, cancellationToken);
        fund.EnsureCanAcceptSpending(converted, counted);

        var operation = await spendingRecorder.RecordAsync(
            walletId, operationTypeId, currencyId, request.Amount, request.SpendingDate, request.Parts, cancellationToken);
        var shares = AccountShare.Of(operation);
        var accountC = operation.AccountId ?? AccountId.OfMigratedWallet(walletId);

        // The amount recorded by Operations is the requested one; convert it again only if it differs (never expected).
        var recordedConverted = operation.Amount == request.Amount && operation.CurrencyId == currencyId
            ? converted
            : await ConvertAsync(operation.Amount, operation.CurrencyId, manualRate, scope, cancellationToken);
        fund.RecordSpending(
            operation.OperationId, walletId, accountC, new Money(operation.Amount, operation.CurrencyId), manualRate,
            recordedConverted, operation.OperationDate, counted);

        foreach (var share in shares)
        {
            fund.ReleaseForPayment(walletId, share.AccountId, operation.OperationId, share.Amount);
        }

        // Two concurrent spendings of the fund both touch UpdatedAt: the second save fails with
        // FundModifiedConcurrentlyException (409) and its whole transaction, the operation included, rolls back.
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return await viewBuilder.BuildAsync(fund, cancellationToken);
    }

    private static async Task<decimal> ConvertAsync(
        decimal amount,
        CurrencyId currencyId,
        decimal? manualRate,
        CurrentRateConverter.ConversionScope scope,
        CancellationToken cancellationToken)
    {
        if (currencyId == scope.TargetCurrencyId)
        {
            return amount;
        }

        if (manualRate is { } rate)
        {
            return amount * rate;
        }

        return await scope.ConvertAsync(amount, currencyId, cancellationToken, countsInTotals: false)
            ?? throw new FundRateRequiredException();
    }
}
