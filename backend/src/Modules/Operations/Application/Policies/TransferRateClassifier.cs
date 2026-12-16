namespace LupexWallet.Operations.Application;

/// <summary>
/// The single rule that tells whether the credited amount of a new conversion transfer is «at the current rate»
/// (isManualRate = false) — issue #120, ADR-0012 §3. The same rule for a transfer with and without a fee: the credited
/// amount T is at the rate R when it equals N × R (N — the transfer amount, the fee is charged on top) within a relative tolerance of 1e−9, or equals N × R
/// rounded half away from zero to the target currency's digits — the amount the Angular form prefills and sends.
/// Anything else, or no rate at all, is a manual rate. T itself is stored as sent, never rounded.
/// </summary>
public static class TransferRateClassifier
{
    /// <summary>Relative tolerance under which a client target amount equals the one at the current rate.</summary>
    public const decimal SameRateTolerance = 0.000000001m;

    public static bool IsAtRate(decimal targetAmount, decimal transferAmount, decimal? rate, int targetFractionDigits)
    {
        if (rate is not { } currentRate)
        {
            return false;
        }

        decimal atRate;
        try
        {
            atRate = checked(transferAmount * currentRate);
        }
        catch (OverflowException)
        {
            return false;
        }

        if (Math.Abs(targetAmount - atRate) <= atRate * SameRateTolerance)
        {
            return true;
        }

        return targetAmount == Math.Round(atRate, targetFractionDigits, MidpointRounding.AwayFromZero);
    }
}
