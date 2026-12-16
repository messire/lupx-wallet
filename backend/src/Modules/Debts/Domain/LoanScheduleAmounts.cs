using System.Numerics;

namespace LupexWallet.Debts.Domain;

/// <summary>
/// The exact total of schedule amounts (ADR-0026 §2, review #121 R1/R2). The amount to repay is Σ schedule and PostgreSQL
/// sums <c>numeric</c> exactly, so a schedule whose total <c>decimal</c> cannot hold exactly is rejected instead of being
/// rounded silently: the total must be representable at the largest scale of its amounts (then every partial sum and every
/// difference the schedule rules compute is exact as well). Too large a total — <see cref="LoanScheduleTotalOverflowException"/>,
/// too many significant digits — <see cref="LoanScheduleAmountPrecisionException"/> (both 400, never a 500).
/// </summary>
public static class LoanScheduleAmounts
{
    private static readonly BigInteger MaxMantissa = (BigInteger.One << 96) - 1;
    private const int MaxScale = 28;

    /// <summary>Σ <paramref name="amounts"/>, exact, or a validation exception.</summary>
    public static decimal ExactTotal(IEnumerable<decimal> amounts)
    {
        var parts = amounts.Select(Decompose).ToList();
        if (parts.Count == 0)
        {
            return 0m;
        }

        var scale = parts.Max(x => x.Scale);
        var total = BigInteger.Zero;
        foreach (var (mantissa, partScale) in parts)
        {
            total += mantissa * BigInteger.Pow(10, scale - partScale);
        }

        if (BigInteger.Abs(total) <= MaxMantissa)
        {
            return ToDecimal(total, scale);
        }

        var integerPart = BigInteger.Abs(total) / BigInteger.Pow(10, scale);
        throw integerPart > MaxMantissa
            ? new LoanScheduleTotalOverflowException()
            : new LoanScheduleAmountPrecisionException();
    }

    /// <summary><paramref name="amount"/> × <paramref name="count"/>, exact, or a validation exception.</summary>
    public static decimal ExactTotal(decimal amount, int count) => ExactTotal(Enumerable.Repeat(amount, count));

    /// <summary>Mantissa and the smallest scale of the value (trailing zeros of the fraction dropped).</summary>
    private static (BigInteger Mantissa, int Scale) Decompose(decimal value)
    {
        var bits = decimal.GetBits(value);
        var mantissa = new BigInteger((uint)bits[0])
            | (new BigInteger((uint)bits[1]) << 32)
            | (new BigInteger((uint)bits[2]) << 64);
        var scale = (bits[3] >> 16) & 0xFF;
        if (bits[3] < 0)
        {
            mantissa = -mantissa;
        }

        while (scale > 0 && mantissa % 10 == 0)
        {
            mantissa /= 10;
            scale--;
        }

        return (mantissa, scale);
    }

    private static decimal ToDecimal(BigInteger mantissa, int scale)
    {
        var negative = mantissa.Sign < 0;
        var magnitude = BigInteger.Abs(mantissa);
        var lo = (int)(uint)(magnitude & uint.MaxValue);
        var mid = (int)(uint)((magnitude >> 32) & uint.MaxValue);
        var hi = (int)(uint)((magnitude >> 64) & uint.MaxValue);
        return new decimal(lo, mid, hi, negative, (byte)Math.Min(scale, MaxScale));
    }
}
