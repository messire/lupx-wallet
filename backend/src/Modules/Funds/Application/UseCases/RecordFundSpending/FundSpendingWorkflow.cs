using LupexWallet.Debts.Application;
using LupexWallet.Funds.Domain;
using LupexWallet.Operations.Application;
using LupexWallet.SharedKernel;

namespace LupexWallet.Funds.Application;

/// <summary>What a spending towards a fund needs; <see cref="CurrencyId"/> null — the fund currency.</summary>
public sealed record FundSpendingInput(
    FundId FundId,
    WalletId WalletId,
    OperationTypeId OperationTypeId,
    decimal Amount,
    DateOnly SpendingDate,
    CurrencyId? CurrencyId,
    decimal? ManualRate,
    IReadOnlyList<OperationPartInput>? Parts,
    string? Description = null);

/// <summary>
/// The one spending workflow of a fund (ADR-0010 §4, B9, B13; ADR-0012 М7, М8; ADR-0013 §5), shared by
/// POST /funds/{id}/spendings (<see cref="RecordFundSpendingCommand"/>) and the execution of a planned payment linked to
/// the fund (release blocker #96, <see cref="IFundPaymentRecorder"/>): checks the spending, records the expense through
/// Operations, links it to the fund and releases the fund's reserve by the payment distribution (PaymentReleaseService,
/// ADR-0032 §4), then saves the fund. Runs inside the caller's transaction (TransactionBehavior), so a failure of any step —
/// here or later in the caller — rolls the operation back too.
/// </summary>
public sealed class FundSpendingWorkflow(
    IFundRepository repository,
    IFundsUnitOfWork unitOfWork,
    PaymentFactsReader factsReader,
    FundSpendingRecorder spendingRecorder,
    CurrentRateConverter rateConverter,
    PaymentReleaseService releaseService)
{
    public async Task<(Fund Fund, RecordedOperation Operation)> RunAsync(FundSpendingInput input, CancellationToken cancellationToken)
    {
        if (input.ManualRate is { } manual && manual <= 0m)
        {
            throw new FundManualRateMustBePositiveException();
        }

        // Serializes reserve changes on the wallet's accounts (ReservationPolicy); re-entrant for the operation recorder
        // and for a caller that already holds it (Planning's execution takes it first, ADR-0001 §4).
        await unitOfWork.AcquireWalletLockAsync(input.WalletId, cancellationToken);

        var fund = await repository.GetByIdAsync(input.FundId, cancellationToken)
            ?? throw new FundNotFoundException();
        var currencyId = input.CurrencyId ?? fund.CurrencyId;

        var facts = await factsReader.ReadAsync(fund.Spendings.Select(s => s.OperationId), cancellationToken);
        var scope = rateConverter.Into(fund.CurrencyId);
        var counted = await FundSpendingValuation.CountedSpentAsync(fund, facts, scope, cancellationToken);

        await spendingRecorder.ValidateAsync(
            input.WalletId, currencyId, fund.CurrencyId, input.OperationTypeId, input.SpendingDate, cancellationToken);

        // A manual rate for a spending in the fund currency is meaningless: it is ignored (the rate is 1).
        var manualRate = currencyId == fund.CurrencyId ? null : input.ManualRate;
        var converted = await ConvertAsync(input.Amount, currencyId, manualRate, scope, cancellationToken);
        fund.EnsureCanAcceptSpending(converted, counted);

        var operation = await spendingRecorder.RecordAsync(
            input.WalletId, input.OperationTypeId, currencyId, input.Amount, input.SpendingDate, input.Parts, cancellationToken, input.Description);
        var accountC = operation.PrimaryPosting.AccountId;

        // The amount recorded by Operations is the requested one; convert it again only if it differs (never expected).
        var recordedConverted = operation.Amount == input.Amount && operation.CurrencyId == currencyId
            ? converted
            : await ConvertAsync(operation.Amount, operation.CurrencyId, manualRate, scope, cancellationToken);
        fund.RecordSpending(
            operation.OperationId, input.WalletId, accountC, new Money(operation.Amount, operation.CurrencyId), manualRate,
            recordedConverted, operation.OperationDate, counted);

        // ADR-0032 §4 (#159): addressed positions on the paying accounts by their parts, then general positions of the wallet;
        // the rate of the payment, the manual rate of the spending, otherwise the rate on the operation date. A missing rate
        // refuses the whole spending (409), the operation included.
        await releaseService.ReleaseAsync(
            new PaymentReleaseContext(operation.OperationId, input.WalletId, operation.CurrencyId, operation.OperationDate, operation.Postings)
            {
                ManualRate = manualRate,
                ManualRateCurrencyId = fund.CurrencyId,
            },
            [fund],
            cancellationToken);

        // Two concurrent spendings of the fund both touch UpdatedAt: the second save fails with
        // FundModifiedConcurrentlyException (409) and its whole transaction, the operation included, rolls back.
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return (fund, operation);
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
