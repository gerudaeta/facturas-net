using AwesomeAssertions;
using Facturas.Net.Internal;

namespace Facturas.Net.Tests.Issuance;

/// <summary>Auditoría de tributos (SPEC "Tributos") de punta a punta a través de la derivación: lo que las Fases 4, 6 y 8 ya cubrían a nivel de unidad, ahora sobre el comprobante derivado.</summary>
public class TributesTests
{
    private static readonly DateOnly _today = new(2026, 9, 5);

    private static IssueRequest Invoice(params Tribute[] taxes) =>
        WsfeDerivationTests.Base() with { Items = [LineItem.NetWithVat(10_000, VatRate.TwentyOne)], Taxes = taxes };

    private static DerivedInvoice Derive(IssueRequest request) => WsfeDerivation.Derive(request, _today);

    private static ArcaValidationException Fails(IssueRequest request) =>
        FluentActions.Invoking(() => Derive(request)).Should().Throw<ArcaValidationException>().Which;

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(77)]
    [InlineData(int.MaxValue)]
    public void Id_IsAnyPositiveIntegerNotOnlyTheKnownOnes(int id)
    {
        var voucher = Derive(Invoice(new Tribute(id, 10_000, 3m, 300))).Voucher;

        voucher.Taxes.Should().ContainSingle().Which.Id.Should().Be(id);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Id_MustBePositive(int id) => Fails(Invoice(new Tribute(id, 10_000, 3m, 300))).Field.Should().Be("taxes.id");

    [Fact]
    public void Description_IsOptionalAndTravelsWhenGiven()
    {
        var voucher = Derive(Invoice(new Tribute(2, 10_000, 3m, 300), new Tribute(5, 10_000, 1m, 100) { Description = "IIBB" })).Voucher;

        voucher.Taxes!.Select(t => t.Description).Should().Equal(null, "IIBB");
    }

    [Fact]
    public void ImpTrib_IsTheSumOfTheTributesAndAddsToTheTotalOutsideTheItemArithmetic()
    {
        var derived = Derive(Invoice(new Tribute(2, 10_000, 3m, 300), new Tribute(99, 10_000, 1m, 125)));

        derived.Voucher.TaxAmount.Should().Be(425);
        (derived.Voucher.NetAmount, derived.Voucher.VatAmount, derived.Voucher.TotalAmount).Should().Be((10_000L, 2_100L, 12_525L));
        derived.Voucher.VatRates.Should().ContainSingle().Which.Should().Be(new WsfeVatRate((int)VatRate.TwentyOne, 10_000, 2_100));
        derived.Amounts.Should().Be(new IssueAmounts(12_525, 12_525, 0));
    }

    [Fact]
    public void ItemsMode_SubtractsTheTributesFromTheAssertedTotal()
    {
        Derive(Invoice(new Tribute(2, 10_000, 3m, 300)) with { Total = 12_400 }).Voucher.TotalAmount.Should().Be(12_400);

        var error = Fails(Invoice(new Tribute(2, 10_000, 3m, 300)) with { Total = 12_100 });
        error.Code.Should().Be(ArcaValidationCodes.AmountMismatch);
        Fails(Invoice(new Tribute(2, 10_000, 3m, 300)) with { Total = 299 }).Code.Should().Be(ArcaValidationCodes.InvalidAmount);
    }

    [Fact]
    public void EmptyList_MeansNoTributes()
    {
        var derived = Derive(Invoice());

        derived.Voucher.TaxAmount.Should().Be(0);
        derived.Voucher.TotalAmount.Should().Be(12_100);
        WsfeRequestBuilder.AuthorizeRequest(derived.Voucher with { VoucherNumber = 1 }).ToString().Should().NotContain("Tributos");
    }

    [Theory]
    [InlineData("0")]
    [InlineData("3")]
    [InlineData("10.5")]
    [InlineData("999.99")]
    public void Rate_AcceptsAZeroToTwoDecimalPercentage(string rate) =>
        Derive(Invoice(new Tribute(2, 10_000, decimal.Parse(rate, System.Globalization.CultureInfo.InvariantCulture), 300))).Voucher.Taxes!.Single().Rate
            .Should().Be(decimal.Parse(rate, System.Globalization.CultureInfo.InvariantCulture));

    [Fact]
    public void Rate_RejectsNegativeMoreThanTwoDecimalsAndAbove999_99()
    {
        Fails(Invoice(new Tribute(2, 10_000, -0.01m, 300))).Should().Match<ArcaValidationException>(e => e.Code == ArcaValidationCodes.InvalidValue && e.Field == "taxes.rate");

        var precision = Fails(Invoice(new Tribute(2, 10_000, 3.456m, 300)));
        (precision.Code, precision.Field).Should().Be((ArcaValidationCodes.AmountPrecision, "taxes[0].rate"));

        var limit = Fails(Invoice(new Tribute(2, 10_000, 1_000m, 300)));
        (limit.Code, limit.Field).Should().Be((ArcaValidationCodes.InvalidAmount, "taxes[0].rate"));
    }

    [Fact]
    public void RateTimesBase_IsNotCheckedAgainstTheAmount() =>
        Derive(Invoice(new Tribute(2, 10_000, 3m, 1))).Voucher.TaxAmount.Should().Be(1);

    [Fact]
    public void BaseAndAmount_AreCentsWithinTheArcaLimit()
    {
        Fails(Invoice(new Tribute(2, -1, 3m, 300))).Should().Match<ArcaValidationException>(e => e.Code == ArcaValidationCodes.InvalidAmount && e.Field == "taxes.base");
        Fails(Invoice(new Tribute(2, 10_000, 3m, -1))).Should().Match<ArcaValidationException>(e => e.Code == ArcaValidationCodes.InvalidAmount && e.Field == "taxes.amount");
    }

    [Fact]
    public void TheSumOfTributes_MustFitTheArcaAmountLimit()
    {
        // Cada importe cabe, pero la suma no: ARCA admite hasta 13 enteros y 2 decimales.
        const long almostMax = 999_999_999_999_999L;
        var error = Fails(Invoice(new Tribute(2, 1, 1m, almostMax), new Tribute(3, 1, 1m, almostMax)));

        (error.Code, error.Field).Should().Be((ArcaValidationCodes.InvalidAmount, "taxes.total"));
    }

    [Fact]
    public void ReviewedMode_AddsTheTributesToTheBreakdownVerbatim()
    {
        var request = WsfeDerivationTests.Base() with
        {
            Items = null,
            Amounts = new VoucherAmounts { Net = 10_000, Vat = 2_100, VatRates = [new VoucherVatRate((int)VatRate.TwentyOne, 10_000, 2_100)] },
            Taxes = [new Tribute(2, 10_000, 3m, 300)],
            Total = 12_400,
        };

        var voucher = Derive(request).Voucher;

        (voucher.TaxAmount, voucher.TotalAmount).Should().Be((300L, 12_400L));
    }
}
