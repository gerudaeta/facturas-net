using AwesomeAssertions;
using Facturas.Net.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace Facturas.Net.Tests.Export;

/// <summary>Vista previa de la factura E y ventana de fechas de exportación, sin ninguna llamada de red.</summary>
public class ExportPreviewTests : IDisposable
{
    private static readonly TestCertificate _certificate = new();
    private readonly FakeHttpHandler _handler = new((_, _) => throw new InvalidOperationException("Preview must not perform I/O."));
    private readonly FakeHttpClientFactory _http;

    public ExportPreviewTests() => _http = new FakeHttpClientFactory(_handler);

    public void Dispose()
    {
        _http.Dispose();
        _handler.Dispose();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public void Preview_ReturnsWhatWouldBeSent_WithNoIo()
    {
        var preview = Client().Preview(ExportDerivationTests.Services());

        preview.VoucherClass.Should().Be("E");
        preview.VoucherType.Should().Be(VoucherType.ExportInvoiceE);
        preview.Service.Should().Be(ArcaService.Wsfex);
        preview.Date.Should().Be(new DateOnly(2026, 10, 2));
        preview.Amounts.Should().Be(new IssueAmounts(150_000, 150_000, 0));
        preview.Request.ExportType.Should().Be(2);
        preview.Request.TotalAmount.Should().Be(150_000);
        preview.Header.Should().BeEquivalentTo(new ExportHeader(ExportType.Services, 203, "Joao Da Silva", "Rua 76 km 34.5 Alagoas", "DOL", ExportLanguage.Spanish)
        {
            ReceiverTaxId = "PJ54482221-l",
            ExchangeRate = 1450.5m,
            PaymentTerms = "Transferencia bancaria",
            PaymentDate = new DateOnly(2026, 10, 15),
        });
        _handler.Requests.Should().BeEmpty();
    }

    [Fact]
    public void Preview_OfGoods_CarriesIncotermsAndThePermitFlag()
    {
        var header = Client().Preview(ExportDerivationTests.Goods()).Header;

        header.ExportType.Should().Be(ExportType.Goods);
        header.Incoterms.Should().Be("FOB");
        header.PermitExists.Should().BeFalse();
        header.PaymentDate.Should().BeNull();
    }

    [Fact]
    public void Preview_UsesTheFiscalDayOfTheInjectedClock()
    {
        // 2026-10-03 01:00 UTC es todavía el 2 de octubre en Buenos Aires.
        var preview = Client(new DateTimeOffset(2026, 10, 3, 1, 0, 0, TimeSpan.Zero)).Preview(ExportDerivationTests.Services());

        preview.Date.Should().Be(new DateOnly(2026, 10, 2));
    }

    [Fact]
    public void Preview_ChecksTheDateWindowLikeIssuance()
    {
        var request = ExportDerivationTests.Services() with { Date = new DateOnly(2026, 10, 8), Export = new ExportOfServices { PaymentDate = new DateOnly(2026, 10, 9) } };

        var error = FluentActions.Invoking(() => Client().Preview(request)).Should().Throw<ArcaValidationException>().Which;

        error.Code.Should().Be(ArcaValidationCodes.DateOutsideWindow);
        error.Window.Should().Be((new DateOnly(2026, 9, 27), new DateOnly(2026, 10, 7)));
    }

    [Fact]
    public void Preview_RejectsInvalidInput()
    {
        FluentActions.Invoking(() => Client().Preview(ExportDerivationTests.Services() with { PaymentTerms = "" })).Should().Throw<ArcaValidationException>();
        FluentActions.Invoking(() => Client().Preview((ExportIssueRequest)null!)).Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void GetDateWindow_ForExportTypes_IsFiveDaysEitherSide_AndServicesStayWithinTheMonth()
    {
        var client = Client(new DateTimeOffset(2026, 10, 29, 15, 0, 0, TimeSpan.Zero));

        client.GetDateWindow(VoucherType.ExportInvoiceE).Should().Be(new VoucherDateWindow(new DateOnly(2026, 10, 24), new DateOnly(2026, 11, 3)));
        client.GetDateWindow(VoucherType.ExportCreditNoteE, Concept.Services).Should().Be(new VoucherDateWindow(new DateOnly(2026, 10, 24), new DateOnly(2026, 10, 31)));
        client.GetDateWindow(VoucherType.ExportDebitNoteE, Concept.ProductsAndServices).Should().Be(new VoucherDateWindow(new DateOnly(2026, 10, 24), new DateOnly(2026, 11, 3)));
    }

    [Fact]
    public void GetDateWindow_ForExportTypes_RefusesAnotherService()
    {
        FluentActions.Invoking(() => Client().GetDateWindow(VoucherType.ExportInvoiceE, Concept.Products, IssuanceService.Wsmtxca)).Should().Throw<ArcaValidationException>()
            .Which.Field.Should().Be("service");
    }

    [Fact]
    public void ForExport_IsTheSameWindowTheClientReports()
    {
        VoucherDateWindow.For(VoucherType.ExportInvoiceE, Concept.Services, new DateOnly(2026, 10, 2)).Should()
            .Be(new VoucherDateWindow(new DateOnly(2026, 9, 27), new DateOnly(2026, 10, 7)));
    }

    private ArcaClient Client(DateTimeOffset? now = null) =>
        new(_http, new ArcaOptions { TaxId = "20123456786", Environment = ArcaEnvironment.Test, CertificatePem = _certificate.CertificatePem, PrivateKeyPem = _certificate.PrivateKeyPem },
            new FakeTimeProvider(now ?? new DateTimeOffset(2026, 10, 2, 15, 0, 0, TimeSpan.Zero)));
}
