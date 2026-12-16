namespace LupexWallet.Operations.Domain;

/// <summary>
/// The optional fee of a transfer (issue #120; ADR-0012 §3, ADR-0014 §3; owner's decision of 2026-12-16): charged on top
/// of the transfer amount N in the source currency, so the source account is debited G = N + F. <see cref="Value"/> is
/// what the user entered (an amount for <see cref="TransferFeeMode.Fixed"/>, a percent of N for
/// <see cref="TransferFeeMode.Percent"/>); <see cref="Amount"/> is the fee F in the source currency, exact and never
/// rounded to the currency digits (ADR-0005). F &gt; 0; a zero fee is no fee (<see cref="Create"/> returns null).
/// </summary>
public sealed record TransferFee
{
    private TransferFee(TransferFeeMode mode, decimal value, decimal amount)
    {
        Mode = mode;
        Value = value;
        Amount = amount;
    }

    public TransferFeeMode Mode { get; }

    public decimal Value { get; }

    public decimal Amount { get; }

    /// <summary>
    /// The fee of a transfer of <paramref name="transferAmount"/> (N); null for a zero fee. Throws
    /// <see cref="TransferFeeInvalidException"/> for a negative value, a percent of 100 or more, or a percent whose exact
    /// fee does not fit a decimal.
    /// </summary>
    public static TransferFee? Create(TransferFeeMode mode, decimal value, decimal transferAmount)
    {
        if (!Enum.IsDefined(mode))
        {
            throw new TransferFeeInvalidException("Неизвестный способ комиссии.");
        }

        if (value < 0)
        {
            throw new TransferFeeInvalidException("Комиссия не может быть отрицательной.");
        }

        if (value == 0)
        {
            return null;
        }

        decimal amount;
        if (mode == TransferFeeMode.Percent)
        {
            if (value >= 100)
            {
                throw new TransferFeeInvalidException("Процент комиссии должен быть меньше 100.");
            }

            if (!ExactDecimal.TryPercentOf(transferAmount, value, out amount) || amount <= 0)
            {
                throw new TransferFeeInvalidException("Слишком много знаков в сумме перевода или проценте комиссии.");
            }
        }
        else
        {
            amount = value;
        }

        return new TransferFee(mode, value, amount);
    }

    /// <summary>
    /// G = N + F exactly (without a fee — N). Throws <see cref="TransferAmountOutOfRangeException"/> when the exact sum
    /// does not fit a decimal (a decimal sum would round it silently).
    /// </summary>
    public static decimal DebitOf(decimal transferAmount, TransferFee? fee) =>
        fee is null
            ? transferAmount
            : ExactDecimal.TryAdd(transferAmount, fee.Amount, out var debit) ? debit : throw new TransferAmountOutOfRangeException();

    /// <summary>
    /// N = G − F of a stored transfer (exact: G was built as N + F); the trailing zeros the subtraction adds
    /// (102.48975 − 2.49975 = 99.99000) are dropped — the same value. Without a fee — G as it is.
    /// </summary>
    public static decimal TransferAmountOf(decimal debit, decimal? feeAmount) =>
        feeAmount is { } fee ? (debit - fee) / 1.0000000000000000000000000000m : debit;

    /// <summary>Restores a stored fee (the columns of a saved transfer); no validation — the database CHECKs hold it.</summary>
    internal static TransferFee Restore(TransferFeeMode mode, decimal value, decimal amount) => new(mode, value, amount);
}
