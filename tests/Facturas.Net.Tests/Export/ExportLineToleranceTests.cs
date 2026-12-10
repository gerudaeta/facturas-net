using AwesomeAssertions;
using Facturas.Net.Internal;

namespace Facturas.Net.Tests.Export;

/// <summary>Tolerancia de línea (regla 1815): ARCA redondea half-even a 5 decimales y acepta hasta 0,01 o 0,01 % de diferencia.</summary>
public class ExportLineToleranceTests
{
    private static readonly DateOnly _today = new(2026, 10, 2);

    private static ExportIssueRequest Line(decimal unitPrice, long amount, decimal quantity = 1m) =>
        ExportDerivationTests.Services() with
        {
            Items = [new ExportItem { Description = "Horas", Unit = 7, Quantity = quantity, UnitPrice = unitPrice, Amount = amount }],
        };

    [Fact]
    public void ALineOff00149_IsRefused_WhichRoundingToCentsWouldHide()
    {
        FluentActions.Invoking(() => ExportDerivation.Derive(Line(1.0149m, 100), _today)).Should().Throw<ArcaValidationException>()
            .Which.Should().Match<ArcaValidationException>(e => e.Code == ArcaValidationCodes.AmountMismatch && e.Field == "items[0].amount");
    }

    [Theory]
    [InlineData("1.01", 100, "1")]
    [InlineData("1.0149", 101, "1")]
    [InlineData("0.333333", 100, "3")]
    [InlineData("1000000.00", 99_999_000, "1")]
    public void ALineWithinTheTolerance_IsAccepted(string unitPrice, long amount, string quantity)
    {
        var request = Line(decimal.Parse(unitPrice, System.Globalization.CultureInfo.InvariantCulture), amount, decimal.Parse(quantity, System.Globalization.CultureInfo.InvariantCulture));

        FluentActions.Invoking(() => ExportDerivation.Derive(request, _today)).Should().NotThrow();
    }

    [Fact]
    public void AnErrorOverBothBounds_OnALargeLine_IsRefused()
    {
        FluentActions.Invoking(() => ExportDerivation.Derive(Line(1_000_000.00m, 99_989_000), _today)).Should().Throw<ArcaValidationException>()
            .Which.Code.Should().Be(ArcaValidationCodes.AmountMismatch);
    }

    [Fact]
    public void TheDiscount_IsSubtractedBeforeTheCheck()
    {
        var request = Line(10m, 900, 1m) with { };
        var discounted = request with { Items = [request.Items[0] with { Discount = 100 }] };

        FluentActions.Invoking(() => ExportDerivation.Derive(discounted, _today)).Should().NotThrow();
        FluentActions.Invoking(() => ExportDerivation.Derive(request, _today)).Should().Throw<ArcaValidationException>();
    }

    [Fact]
    public void AQuarterCentDifference_IsAcceptedAndOneAndAQuarterIsNot()
    {
        // 0.5 x 1.015 = 0.5075: contra 0.51 la diferencia es 0.0025 (dentro de 0.01); contra 0.52 es 0.0125 (fuera).
        FluentActions.Invoking(() => ExportDerivation.Derive(Line(1.015m, 51, 0.5m), _today)).Should().NotThrow();
        FluentActions.Invoking(() => ExportDerivation.Derive(Line(1.015m, 52, 0.5m), _today)).Should().Throw<ArcaValidationException>();
    }
}
