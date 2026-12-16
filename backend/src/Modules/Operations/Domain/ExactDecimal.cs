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
    public static bool TryParse(string? text, out decimal value) => TryParse(text, allowExponent: false, out value);

    /// <summary>
    /// <see cref="TryParse(string?, out decimal)"/>; with <paramref name="allowExponent"/> a JSON-style exponent is
    /// accepted too ("1.5e2" = 150) — the amounts of a transfer request keep accepting what <see cref="decimal"/>
    /// binding accepted before, only without the silent rounding (review #120 R2).
    /// </summary>
    public static bool TryParse(string? text, bool allowExponent, out decimal value)
    {
        value = 0m;
        if (text is null)
        {
            return false;
        }

        var trimmed = text.Trim();
        var match = (allowExponent ? JsonDecimal() : PlainDecimal()).Match(trimmed);
        if (!match.Success)
        {
            return false;
        }

        var integer = match.Groups["int"].Value;
        var fraction = match.Groups["frac"].Value;
        var scale = (long)fraction.Length;
        if (match.Groups["exp"].Success)
        {
            // An exponent too long for a long is out of the decimal range anyway.
            if (!long.TryParse(match.Groups["exp"].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var exponent)
                || Math.Abs(exponent) > 1000)
            {
                return false;
            }

            scale -= exponent;
        }

        var mantissa = BigInteger.Parse(integer + fraction, NumberStyles.None, CultureInfo.InvariantCulture);
        if (scale < 0)
        {
            mantissa *= BigInteger.Pow(10, (int)-scale);
            scale = 0;
        }

        var negative = trimmed.StartsWith('-');
        return TryCreate(negative ? -mantissa : mantissa, (int)scale, out value);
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

    [GeneratedRegex(@"^-?(?<int>[0-9]+)(\.(?<frac>[0-9]+))?$", RegexOptions.CultureInvariant)]
    private static partial Regex PlainDecimal();

    [GeneratedRegex(@"^-?(?<int>[0-9]+)(\.(?<frac>[0-9]+))?([eE](?<exp>[+-]?[0-9]+))?$", RegexOptions.CultureInvariant)]
    private static partial Regex JsonDecimal();
}
