using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;

namespace LupexWallet.Operations.Domain;

/// <summary>
/// Exact decimal arithmetic for the transfer fee (ADR-0005, issue #120): <see cref="decimal"/> silently rounds a product
/// or a parsed string that has more than 28–29 significant digits. These helpers either give the exact value or report
/// that it cannot be represented, so a fee is never stored rounded.
/// </summary>
public static partial class ExactDecimal
{
    private static readonly BigInteger MaxMantissa = (BigInteger.One << 96) - 1;

    private const int MaxScale = 28;

    /// <summary>
    /// Parses a plain decimal string ("2.5", "-0.10"; invariant culture, no exponent, no grouping) without losing a digit.
    /// False for any other text or a value <see cref="decimal"/> cannot hold exactly. Trailing zeros of the fraction are kept.
    /// </summary>
    public static bool TryParse(string? text, out decimal value)
    {
        value = 0m;
        if (text is null)
        {
            return false;
        }

        var trimmed = text.Trim();
        if (!PlainDecimal().IsMatch(trimmed))
        {
            return false;
        }

        var negative = trimmed.StartsWith('-');
        var unsigned = negative ? trimmed[1..] : trimmed;
        var dot = unsigned.IndexOf('.');
        var digits = dot < 0 ? unsigned : string.Concat(unsigned.AsSpan(0, dot), unsigned.AsSpan(dot + 1));
        var scale = dot < 0 ? 0 : unsigned.Length - dot - 1;
        var mantissa = BigInteger.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture);
        return TryCreate(negative ? -mantissa : mantissa, scale, out value);
    }

    /// <summary>
    /// <paramref name="value"/> × <paramref name="percent"/> / 100 exactly (99.99 × 2.5 % = 2.49975), trailing zeros
    /// removed. False when the exact result does not fit <see cref="decimal"/>.
    /// </summary>
    public static bool TryPercentOf(decimal value, decimal percent, out decimal result)
    {
        var (leftMantissa, leftScale) = Decompose(value);
        var (rightMantissa, rightScale) = Decompose(percent);
        return TryCreate(leftMantissa * rightMantissa, leftScale + rightScale + 2, out result, trimTrailingZeros: true);
    }

    /// <summary>
    /// <paramref name="minuend"/> − <paramref name="subtrahend"/> exactly; false when the difference does not fit
    /// <see cref="decimal"/> without rounding.
    /// </summary>
    public static bool TrySubtract(decimal minuend, decimal subtrahend, out decimal result) =>
        TryAdd(minuend, -subtrahend, out result);

    /// <summary>
    /// <paramref name="left"/> + <paramref name="right"/> exactly (100 + 2.49975 = 102.49975); false when the sum does
    /// not fit <see cref="decimal"/> without rounding.
    /// </summary>
    public static bool TryAdd(decimal left, decimal right, out decimal result)
    {
        var (leftMantissa, leftScale) = Decompose(left);
        var (rightMantissa, rightScale) = Decompose(right);
        var scale = Math.Max(leftScale, rightScale);
        var sum = leftMantissa * BigInteger.Pow(10, scale - leftScale) + rightMantissa * BigInteger.Pow(10, scale - rightScale);
        return TryCreate(sum, scale, out result);
    }

    private static (BigInteger Mantissa, int Scale) Decompose(decimal value)
    {
        var bits = decimal.GetBits(value);
        var mantissa = new BigInteger((uint)bits[0])
            | (new BigInteger((uint)bits[1]) << 32)
            | (new BigInteger((uint)bits[2]) << 64);
        var scale = (bits[3] >> 16) & 0xFF;
        return (bits[3] < 0 ? -mantissa : mantissa, scale);
    }

    /// <summary>
    /// mantissa × 10^-scale as a decimal: trailing zeros are dropped only when needed to fit (or when asked); false when
    /// a non-zero digit would be lost or the value is too large.
    /// </summary>
    private static bool TryCreate(BigInteger mantissa, int scale, out decimal value, bool trimTrailingZeros = false)
    {
        value = 0m;
        var negative = mantissa.Sign < 0;
        var magnitude = BigInteger.Abs(mantissa);

        while (scale > 0 && magnitude % 10 == 0 && (trimTrailingZeros || scale > MaxScale || magnitude > MaxMantissa))
        {
            magnitude /= 10;
            scale--;
        }

        if (scale > MaxScale || magnitude > MaxMantissa)
        {
            return false;
        }

        var lo = (int)(uint)(magnitude & uint.MaxValue);
        var mid = (int)(uint)((magnitude >> 32) & uint.MaxValue);
        var hi = (int)(uint)((magnitude >> 64) & uint.MaxValue);
        value = new decimal(lo, mid, hi, negative && !magnitude.IsZero, (byte)scale);
        return true;
    }

    [GeneratedRegex(@"^-?\d+(\.\d+)?$", RegexOptions.CultureInvariant)]
    private static partial Regex PlainDecimal();
}
