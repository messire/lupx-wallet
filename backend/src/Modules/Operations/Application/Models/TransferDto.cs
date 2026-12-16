using LupexWallet.Operations.Domain;

namespace LupexWallet.Operations.Application;

/// <summary>A transaction of kind Transfer in the shape of the «Переводы» screen (ADR-0014 §3); the id is the transaction id.</summary>
/// <param name="Amount">Debited from the source account (G = N + F), in <paramref name="CurrencyId"/>.</param>
/// <param name="TargetAmount">Credited to the target account, in <paramref name="TargetCurrencyId"/> (ADR-0012 §3).</param>
/// <param name="Rate">T / G — the effective rate, the fee included; within one currency with a fee it is below 1.</param>
/// <param name="FeeMode">
/// Transfer fee (issue #120), charged on top of N: mode, entered value and F in the source currency; all null without a fee.
/// </param>
/// <param name="TransferAmount">
/// N = G − F, the transfer amount as entered, in <paramref name="CurrencyId"/>; equals <paramref name="Amount"/> without a fee.
/// </param>
/// <param name="ConversionRate">T / N, computed from the stored amounts; equals <paramref name="Rate"/> without a fee.</param>
public sealed record TransferDto(
    Guid Id,
    Guid SourceWalletId,
    Guid TargetWalletId,
    Guid SourceAccountId,
    Guid TargetAccountId,
    decimal Amount,
    Guid CurrencyId,
    decimal TargetAmount,
    Guid TargetCurrencyId,
    decimal Rate,
    bool IsManualRate,
    DateOnly TransferDate,
    DateTimeOffset CreatedAt,
    bool IsDeleted,
    DateTimeOffset? DeletedAt,
    TransferFeeMode? FeeMode,
    decimal? FeeValue,
    decimal? FeeAmount,
    decimal TransferAmount,
    decimal ConversionRate)
{
    public static TransferDto FromDomain(Operation transfer)
    {
        if (!transfer.IsTransfer)
        {
            throw new InvalidOperationException("The transaction is not a transfer.");
        }

        var source = transfer.PrimaryPosting;
        var target = transfer.TransferTarget!;
        var rate = target.Rate ?? target.Amount / transfer.Amount.Amount;
        var transferAmount = transfer.TransferAmount.Amount;
        return new TransferDto(
            transfer.Id.Value,
            source.WalletId.Value,
            target.WalletId.Value,
            source.AccountId.Value,
            target.AccountId.Value,
            transfer.Amount.Amount,
            transfer.CurrencyId.Value,
            target.Amount,
            target.CurrencyId.Value,
            rate,
            target.IsManualRate,
            transfer.OperationDate,
            transfer.CreatedAt,
            transfer.IsDeleted,
            transfer.DeletedAt,
            transfer.FeeMode,
            transfer.FeeValue,
            transfer.FeeAmount,
            transferAmount,
            ConversionRateOf(target.Amount, transferAmount, transfer.FeeAmount, rate));
    }

    /// <summary>
    /// T / N from the stored amounts (issue #120), never from the current rate; without a fee — the stored rate (T / G),
    /// so a transfer without a fee reports exactly what it did before.
    /// </summary>
    public static decimal ConversionRateOf(decimal targetAmount, decimal transferAmount, decimal? feeAmount, decimal rate) =>
        feeAmount is null || transferAmount <= 0 ? rate : targetAmount / transferAmount;
}
