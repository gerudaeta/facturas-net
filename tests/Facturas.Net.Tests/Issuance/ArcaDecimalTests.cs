using AwesomeAssertions;
using Facturas.Net.Internal;

namespace Facturas.Net.Tests.Issuance;

public class ArcaDecimalTests
{
    [Fact]
    public void MajorUnits_ConvertToExactCentsAndBack()
    {
        ArcaDecimal.MajorToCents(1234.56m, "totalAmount").Should().Be(123_456L);
        ArcaDecimal.MajorToCents(0.1m + 0.2m, "totalAmount").Should().Be(30L);
        ArcaDecimal.MajorToCents(1234.5m, "totalAmount").Should().Be(123_450L);
        ArcaDecimal.CentsToMajor(12_345L).Should().Be(123.45m);
        WsfeRequestBuilder.Amount(12_345L).Should().Be("123.45");
    }

    [Fact]
    public void MajorToCents_RejectsOverPreciseValues()
    {
        var act = () => ArcaDecimal.MajorToCents(259.2576m, "totalAmount");

        act.Should().Throw<ArcaValidationException>()
            .Where(e => e.Code == ArcaValidationCodes.AmountPrecision && e.Field == "totalAmount");
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("-0.01")]
    [InlineData("10000000000000")]
    [InlineData("79228162514264337593543950335")]
    public void MajorToCents_RejectsNegativeAndOverLimitValues(string value)
    {
        var act = () => ArcaDecimal.MajorToCents(decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture), "totalAmount");

        act.Should().Throw<ArcaValidationException>()
            .Where(e => e.Code == ArcaValidationCodes.InvalidAmount && e.Field == "totalAmount");
    }

    [Fact]
    public void MajorToCents_AcceptsTheLimit() =>
        ArcaDecimal.MajorToCents(9_999_999_999_999.99m, "totalAmount").Should().Be(ArcaDecimal.MaxAmount);

    [Fact]
    public void AssertAmount_ReturnsValidAmounts() => ArcaDecimal.AssertAmount(12_345L, "amount").Should().Be(12_345L);

    [Theory]
    [InlineData(-1L)]
    [InlineData(1_000_000_000_000_000L)]
    [InlineData(long.MaxValue)]
    public void AssertAmount_RejectsNegativeAndOverLimitCents(long cents)
    {
        var act = () => ArcaDecimal.AssertAmount(cents, "amount");

        act.Should().Throw<ArcaValidationException>()
            .Where(e => e.Code == ArcaValidationCodes.InvalidAmount && e.Field == "amount");
    }

    public static TheoryData<VatRate, long, long> VatCases => new()
    {
        { VatRate.Zero, 10_000L, 0L },
        { VatRate.TwoAndHalf, 10_000L, 250L },
        { VatRate.Five, 10_000L, 500L },
        { VatRate.TenAndHalf, 10_000L, 1050L },
        { VatRate.TwentyOne, 10_000L, 2100L },
        { VatRate.TwentySeven, 10_000L, 2700L },
        { VatRate.Five, 10L, 0L },
        { VatRate.Five, 30L, 2L },
        { VatRate.TwentyOne, 50L, 10L },
        { VatRate.TwentyOne, 150L, 32L },
        { VatRate.TwentyOne, 49L, 10L },
        { VatRate.TwentyOne, 51L, 11L },
    };

    [Theory]
    [MemberData(nameof(VatCases))]
    public void CalculateVat_UsesIntegerBasisPointsAndHalfEven(VatRate rate, long net, long vat) =>
        ArcaDecimal.CalculateVat(net, rate, "vatRate").Should().Be(vat);

    [Theory]
    [InlineData((VatRate)19)]
    [InlineData(default(VatRate))]
    [InlineData(VatRate.Exempt)]
    [InlineData(VatRate.Untaxed)]
    public void CalculateVat_RejectsRatesWithoutAPercentage(VatRate rate)
    {
        var act = () => ArcaDecimal.CalculateVat(10_000L, rate, "vatRate");

        act.Should().Throw<ArcaValidationException>()
            .Where(e => e.Code == ArcaValidationCodes.InvalidValue && e.Field == "vatRate");
    }

    [Theory]
    [InlineData(0L, 4L, 0L)]
    [InlineData(2L, 4L, 0L)]
    [InlineData(6L, 4L, 2L)]
    [InlineData(10L, 4L, 2L)]
    [InlineData(14L, 4L, 4L)]
    [InlineData(7L, 4L, 2L)]
    [InlineData(9L, 4L, 2L)]
    [InlineData(11L, 4L, 3L)]
    public void RoundHalfEven_BreaksTiesTowardTheEvenNeighbour(long numerator, long denominator, long expected) =>
        ((long)ArcaDecimal.RoundHalfEven(numerator, denominator)).Should().Be(expected);

    [Fact]
    public void RoundHalfEven_HandlesProductsBeyondLong() =>
        ((long)ArcaDecimal.RoundHalfEven((Int128)ArcaDecimal.MaxAmount * 10_000, 10_000)).Should().Be(ArcaDecimal.MaxAmount);

    [Fact]
    public void RoundHalfEven_RejectsAnInvalidRatio()
    {
        var negative = () => ArcaDecimal.RoundHalfEven(-1, 4);
        var zero = () => ArcaDecimal.RoundHalfEven(1, 0);

        negative.Should().Throw<ArgumentOutOfRangeException>();
        zero.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Theory]
    [InlineData("1.234567", "1.234567")]
    [InlineData("1095.500000", "1095.5")]
    [InlineData("1095.5", "1095.5")]
    [InlineData("1", "1")]
    [InlineData("0.000001", "0.000001")]
    [InlineData("9999.999999", "9999.999999")]
    public void ParseExchangeRate_ValidatesAndCanonicalizes(string text, string canonical) =>
        ArcaDecimal.FormatExchangeRate(ArcaDecimal.ParseExchangeRate(text, "exchangeRate")).Should().Be(canonical);

    [Theory]
    [InlineData("0")]
    [InlineData("0.000000")]
    [InlineData("1.2345678")]
    [InlineData("10000")]
    [InlineData("01")]
    [InlineData("-1")]
    [InlineData("1,5")]
    [InlineData("1.")]
    [InlineData(".5")]
    [InlineData(" 1")]
    [InlineData("1e3")]
    [InlineData("")]
    public void ParseExchangeRate_RejectsMalformedValues(string text)
    {
        var act = () => ArcaDecimal.ParseExchangeRate(text, "exchangeRate");

        act.Should().Throw<ArcaValidationException>()
            .Where(e => e.Code == ArcaValidationCodes.InvalidExchangeRate && e.Field == "exchangeRate");
    }

    [Fact]
    public void ParseExchangeRate_ReportsTheOriginalMessage()
    {
        var act = () => ArcaDecimal.ParseExchangeRate("0", "exchangeRate");

        act.Should().Throw<ArcaValidationException>()
            .WithMessage("exchangeRate must be a positive decimal with at most 4 integer and 6 fractional digits.");
    }

    [Theory]
    [InlineData("1095.5")]
    [InlineData("0.000001")]
    [InlineData("9999.999999")]
    public void NormalizeExchangeRate_AcceptsDecimals(string text) =>
        ArcaDecimal.NormalizeExchangeRate(decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture), "exchangeRate")
            .Should().Be(decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture));

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("1.2345678")]
    [InlineData("10000")]
    public void NormalizeExchangeRate_RejectsInvalidDecimals(string text)
    {
        var act = () => ArcaDecimal.NormalizeExchangeRate(decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture), "exchangeRate");

        act.Should().Throw<ArcaValidationException>().Where(e => e.Code == ArcaValidationCodes.InvalidExchangeRate);
    }

    [Theory]
    [InlineData("0", true)]
    [InlineData("3", true)]
    [InlineData("10.5", true)]
    [InlineData("999.99", true)]
    [InlineData("-0.01", false)]
    [InlineData("1000", false)]
    public void NormalizePercentage_ChecksSignAndLimit(string text, bool valid)
    {
        var value = decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
        var act = () => ArcaDecimal.NormalizePercentage(value, "taxes[0].rate");

        if (valid)
        {
            act.Should().NotThrow();
        }
        else
        {
            act.Should().Throw<ArcaValidationException>().Where(e => e.Code == ArcaValidationCodes.InvalidAmount && e.Field == "taxes[0].rate");
        }
    }

    [Fact]
    public void NormalizePercentage_RejectsMoreThanTwoDecimals()
    {
        var act = () => ArcaDecimal.NormalizePercentage(10.555m, "taxes[0].rate");

        act.Should().Throw<ArcaValidationException>().Where(e => e.Code == ArcaValidationCodes.AmountPrecision);
    }

    [Theory]
    [InlineData(10_001L, 10_000L, 1, true)]
    [InlineData(10_002L, 10_000L, 1, false)]
    [InlineData(20_002L, 20_000L, 2, true)]
    [InlineData(10_000L, 10_000L, 1, true)]
    [InlineData(0L, 0L, 1, true)]
    [InlineData(2L, 0L, 1, false)]
    [InlineData(1_000_001L, 1_000_100L, 1, true)]
    [InlineData(1_000_000L, 1_000_101L, 1, false)]
    public void IsWithinTolerance_AppliesAbsoluteAllowanceOrOneHundredthOfAPercent(long actual, long expected, int allowance, bool within) =>
        ArcaDecimal.IsWithinTolerance(actual, expected, allowance).Should().Be(within);
}
