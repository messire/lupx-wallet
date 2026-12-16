namespace LupexWallet.Operations.Domain;

/// <summary>
/// The optional fee of a transfer (issue #120; ADR-0012 §3, ADR-0014 §3): kept out of the full debited amount G in the
/// source currency. <see cref="Value"/> is what the user entered (an amount for <see cref="TransferFeeMode.Fixed"/>, a
/// percent of G for <see cref="TransferFeeMode.Percent"/>); <see cref="Amount"/> is the fee F in the source currency,
/// exact and never rounded to the currency digits (ADR-0005). 0 &lt; F &lt; G; the amount taking part in the conversion is
/// N = G − F. A zero fee is no fee (<see cref="Create"/> returns null).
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
    /// The fee of a transfer debiting <paramref name="grossAmount"/>; null for a zero fee. Throws
    /// <see cref="TransferFeeInvalidException"/> for a negative value, a percent of 100 or more, a fee not less than the
    /// debited amount or a percent whose exact fee does not fit a decimal.
    /// </summary>
    public static TransferFee? Create(TransferFeeMode mode, decimal value, decimal grossAmount)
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

            if (!ExactDecimal.TryPercentOf(grossAmount, value, out amount))
            {
                throw new TransferFeeInvalidException("Слишком много знаков в сумме или проценте комиссии.");
            }
        }
        else
        {
            amount = value;
        }

        if (amount <= 0 || amount >= grossAmount)
        {
            throw new TransferFeeInvalidException("Комиссия должна быть меньше суммы списания.");
        }

        return new TransferFee(mode, value, amount);
    }

    /// <summary>Restores a stored fee (the columns of a saved transfer); no validation — the database CHECKs hold it.</summary>
    internal static TransferFee Restore(TransferFeeMode mode, decimal value, decimal amount) => new(mode, value, amount);
}
