using FluentAssertions;
using LupexWallet.Operations.Application;
using LupexWallet.Operations.Domain;
using Xunit;

namespace LupexWallet.UnitTests.Operations;

/// <summary>
/// Комиссия перевода (issue #120, решение владельца 2026-12-16): фиксированная сумма или процент от суммы перевода N,
/// списывается сверх N (G = N + F), без округления до разрядов валюты; точная десятичная арифметика (ADR-0005); единое
/// правило ручного курса и таблица разрядов валют.
/// </summary>
public sealed class TransferFeeTests
{
    [Theory]
    [InlineData(TransferFeeMode.Fixed, "2", "100", "2")]
    [InlineData(TransferFeeMode.Percent, "2", "100", "2")]
    [InlineData(TransferFeeMode.Fixed, "5", "1", "5")]
    [InlineData(TransferFeeMode.Percent, "2.5", "99.99", "2.49975")]
    [InlineData(TransferFeeMode.Percent, "33.333", "0.01", "0.0033333")]
    [InlineData(TransferFeeMode.Percent, "99.99", "100", "99.99")]
    public void Create_ComputesTheExactFee(TransferFeeMode mode, string value, string transferAmount, string expected)
    {
        var fee = TransferFee.Create(mode, D(value), D(transferAmount));

        fee.Should().NotBeNull();
        fee!.Mode.Should().Be(mode);
        fee.Value.Should().Be(D(value));
        fee.Amount.Should().Be(D(expected));
    }

    [Fact]
    public void Create_Percent25Of9999_DebitIs10248975()
    {
        var fee = TransferFee.Create(TransferFeeMode.Percent, 2.5m, 99.99m)!;

        fee.Amount.ToString(System.Globalization.CultureInfo.InvariantCulture).Should().Be("2.49975");
        TransferFee.DebitOf(99.99m, fee).ToString(System.Globalization.CultureInfo.InvariantCulture).Should().Be("102.48975");
    }

    [Theory]
    [InlineData("102.48975", "2.49975", "99.99")]
    [InlineData("102", "2", "100")]
    [InlineData("100.00", null, "100.00")]
    public void TransferAmountOf_IsTheDebitLessTheFee(string debit, string? fee, string expected) =>
        TransferFee.TransferAmountOf(D(debit), fee is null ? null : D(fee)).ToString(System.Globalization.CultureInfo.InvariantCulture)
            .Should().Be(expected);

    [Fact]
    public void DebitOf_WithoutFee_IsTheTransferAmount() =>
        TransferFee.DebitOf(100m, fee: null).Should().Be(100m);

    [Fact]
    public void DebitOf_NotRepresentable_Throws()
    {
        var act = () => TransferFee.DebitOf(79228162514264337593543950335m, TransferFee.Create(TransferFeeMode.Fixed, 0.5m, 1m));

        act.Should().Throw<TransferAmountOutOfRangeException>();
    }

    [Theory]
    [InlineData(TransferFeeMode.Fixed)]
    [InlineData(TransferFeeMode.Percent)]
    public void Create_Zero_IsNoFee(TransferFeeMode mode) =>
        TransferFee.Create(mode, 0m, 100m).Should().BeNull();

    [Theory]
    [InlineData(TransferFeeMode.Fixed, "-0.01", "100")]
    [InlineData(TransferFeeMode.Percent, "-1", "100")]
    [InlineData(TransferFeeMode.Percent, "100", "100")]
    [InlineData(TransferFeeMode.Percent, "150", "100")]
    [InlineData(TransferFeeMode.Percent, "1", "0.0000000000000000000000000001")]
    public void Create_Invalid_Throws(TransferFeeMode mode, string value, string transferAmount)
    {
        var act = () => TransferFee.Create(mode, D(value), D(transferAmount));

        act.Should().Throw<TransferFeeInvalidException>();
    }

    [Fact]
    public void Create_UnknownMode_Throws()
    {
        var act = () => TransferFee.Create((TransferFeeMode)7, 1m, 100m);

        act.Should().Throw<TransferFeeInvalidException>();
    }

    // ---- ExactDecimal ----

    [Theory]
    [InlineData("2.5", "2.5")]
    [InlineData("0", "0")]
    [InlineData("-0.10", "-0.10")]
    [InlineData("007.50", "7.50")]
    [InlineData("79228162514264337593543950335", "79228162514264337593543950335")]
    [InlineData("0.1234567890123456789012345678", "0.1234567890123456789012345678")]
    [InlineData("1.00000000000000000000000000000000", "1.0000000000000000000000000000")]
    public void TryParse_PlainDecimal_Exact(string text, string expected)
    {
        ExactDecimal.TryParse(text, out var value).Should().BeTrue();
        value.ToString(System.Globalization.CultureInfo.InvariantCulture).Should().Be(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("1e3")]
    [InlineData("1,5")]
    [InlineData("+1")]
    [InlineData(".5")]
    [InlineData("1.")]
    [InlineData("79228162514264337593543950336")]
    [InlineData("0.12345678901234567890123456789")]
    public void TryParse_NotExactOrNotPlain_False(string? text) =>
        ExactDecimal.TryParse(text, out _).Should().BeFalse();

    [Theory]
    [InlineData("100.00", "100.00")]
    [InlineData("1e2", "100")]
    [InlineData("1.005E+2", "100.5")]
    [InlineData("25e-1", "2.5")]
    [InlineData("-1.5e1", "-15")]
    [InlineData("1e-28", "0.0000000000000000000000000001")]
    [InlineData("0e-5", "0.00000")]
    public void TryParse_WithExponent_Exact(string text, string expected)
    {
        ExactDecimal.TryParse(text, allowExponent: true, out var value).Should().BeTrue();
        value.ToString(System.Globalization.CultureInfo.InvariantCulture).Should().Be(expected);
    }

    [Theory]
    [InlineData("1e-29")]
    [InlineData("1e29")]
    [InlineData("1e99999999999999999999")]
    [InlineData("100.0000000000000000000000000001")]
    [InlineData("1e")]
    [InlineData("\u0661\u0660")]
    public void TryParse_WithExponent_NotRepresentableOrNotANumber_False(string text) =>
        ExactDecimal.TryParse(text, allowExponent: true, out _).Should().BeFalse();

    [Fact]
    public void TrySubtract_NotRepresentable_False() =>
        ExactDecimal.TrySubtract(79228162514264337593543950335m, 0.5m, out _).Should().BeFalse();

    [Fact]
    public void TryAdd_Exact()
    {
        ExactDecimal.TryAdd(100m, 2.49975m, out var sum).Should().BeTrue();
        sum.Should().Be(102.49975m);
        ExactDecimal.TryAdd(79228162514264337593543950335m, 0.5m, out _).Should().BeFalse();
        ExactDecimal.TryAdd(10000000000000000000000000000m, 0.1m, out _).Should().BeFalse("decimal + would round it");
    }

    // ---- TransferRateClassifier ----

    [Theory]
    [InlineData("109.989", "99.99", "1.1", 2, true)]
    [InlineData("109.99", "99.99", "1.1", 2, true)]
    [InlineData("109.99", "99.99", "1.1", 3, false)]
    [InlineData("110", "99.99", "1.1", 0, true)]
    [InlineData("110.00", "99.99", "1.1", 2, false)]
    [InlineData("108", "100", "1.08", 2, true)]
    [InlineData("108.0000000001", "100", "1.08", 2, true)]
    public void IsAtRate_OneRule(string target, string transferAmount, string rate, int digits, bool expected) =>
        TransferRateClassifier.IsAtRate(D(target), D(transferAmount), D(rate), digits).Should().Be(expected);

    [Fact]
    public void IsAtRate_NoRate_False() =>
        TransferRateClassifier.IsAtRate(108m, 100m, rate: null, 2).Should().BeFalse();

    // ---- CurrencyMinorUnits: the same table as the client (Intl/CLDR, currency-precision.spec.ts) ----

    [Theory]
    [InlineData("EUR", 2)]
    [InlineData("USD", 2)]
    [InlineData("AUD", 2)]
    [InlineData("BGN", 2)]
    [InlineData("BRL", 2)]
    [InlineData("CAD", 2)]
    [InlineData("CHF", 2)]
    [InlineData("CNY", 2)]
    [InlineData("CZK", 2)]
    [InlineData("DKK", 2)]
    [InlineData("GBP", 2)]
    [InlineData("HKD", 2)]
    [InlineData("HUF", 0)]
    [InlineData("IDR", 0)]
    [InlineData("ILS", 2)]
    [InlineData("INR", 2)]
    [InlineData("ISK", 0)]
    [InlineData("JPY", 0)]
    [InlineData("KRW", 0)]
    [InlineData("MXN", 2)]
    [InlineData("MYR", 2)]
    [InlineData("NOK", 2)]
    [InlineData("NZD", 2)]
    [InlineData("PHP", 2)]
    [InlineData("PLN", 2)]
    [InlineData("RON", 2)]
    [InlineData("SEK", 2)]
    [InlineData("SGD", 2)]
    [InlineData("THB", 2)]
    [InlineData("TRY", 2)]
    [InlineData("ZAR", 2)]
    [InlineData("KWD", 3)]
    [InlineData("BHD", 3)]
    [InlineData("JOD", 3)]
    [InlineData("OMR", 3)]
    [InlineData("TND", 3)]
    [InlineData("CLP", 0)]
    [InlineData("VND", 0)]
    [InlineData("IQD", 0)]
    [InlineData("COP", 0)]
    [InlineData("LYD", 3)]
    [InlineData("CLF", 4)]
    [InlineData("jpy", 0)]
    [InlineData("QQQ", 2)]
    [InlineData(null, 2)]
    public void CurrencyMinorUnits_Table(string? code, int expected) =>
        CurrencyMinorUnits.Of(code).Should().Be(expected);

    private static decimal D(string value) => decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
}
