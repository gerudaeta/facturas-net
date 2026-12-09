using System.Xml.Linq;
using AwesomeAssertions;
using Facturas.Net.Tests.Support;

namespace Facturas.Net.Tests.Wsfe;

/// <summary>Un snapshot Verify por operación y variante, más la validación de cada request contra el XSD del WSDL oficial (el orden real).</summary>
public class WsfeRequestSnapshotTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Task Check(WsfeHarness harness, string name)
    {
        var body = harness.WsfeBody();
        XDocument.Parse(body).Root!.Elements().Single().Elements().Should().ContainSingle();
        WsfeXsd.Validate(harness.WsfeOperation()).Should().BeEmpty($"the {name} request must satisfy the WSDL schema");
        return Verify(XDocument.Parse(body)).UseDirectory("Snapshots").UseFileName($"WsfeRequest.{name}");
    }

    private static string Empty(string operation) =>
        $"<soap12:Envelope xmlns:soap12=\"http://www.w3.org/2003/05/soap-envelope\"><soap12:Body><{operation}Response xmlns=\"{WsfeHarness.Namespace}\"><{operation}Result /></{operation}Response></soap12:Body></soap12:Envelope>";

    private static string Ok(string operation, string inner) =>
        $"<soap12:Envelope xmlns:soap12=\"http://www.w3.org/2003/05/soap-envelope\"><soap12:Body><{operation}Response xmlns=\"{WsfeHarness.Namespace}\"><{operation}Result>{inner}</{operation}Result></{operation}Response></soap12:Body></soap12:Envelope>";

    [Fact]
    public async Task FEDummy()
    {
        var harness = new WsfeHarness().EnqueueXml(Ok("FEDummy", "<AppServer>OK</AppServer><DbServer>OK</DbServer><AuthServer>OK</AuthServer>"));
        await harness.Client.GetServerStatusAsync(Ct);
        await Check(harness, nameof(FEDummy));
    }

    [Fact]
    public async Task FECompUltimoAutorizado()
    {
        var harness = new WsfeHarness().EnqueueXml(Ok("FECompUltimoAutorizado", "<CbteNro>41</CbteNro>"));
        await harness.Client.GetNextVoucherNumberAsync(1, 6, cancellationToken: Ct);
        await Check(harness, nameof(FECompUltimoAutorizado));
    }

    [Fact]
    public async Task FECompConsultar()
    {
        var harness = new WsfeHarness().EnqueueXml(Ok("FECompConsultar", "<ResultGet><CbteDesde>77</CbteDesde></ResultGet>"));
        await harness.Client.LookupVoucherAsync(1, 6, 77, cancellationToken: Ct);
        await Check(harness, nameof(FECompConsultar));
    }

    [Fact]
    public async Task FEParamGetPtosVenta()
    {
        var harness = new WsfeHarness().EnqueueXml(Ok("FEParamGetPtosVenta", ""));
        await harness.Client.GetSalesPointsAsync(cancellationToken: Ct);
        await Check(harness, nameof(FEParamGetPtosVenta));
    }

    [Theory]
    [InlineData("FEParamGetTiposCbte")]
    [InlineData("FEParamGetTiposDoc")]
    [InlineData("FEParamGetTiposConcepto")]
    [InlineData("FEParamGetTiposMonedas")]
    [InlineData("FEParamGetTiposIva")]
    [InlineData("FEParamGetTiposTributos")]
    [InlineData("FEParamGetTiposOpcional")]
    [InlineData("FEParamGetActividades")]
    public async Task AuthOnlyCatalogs(string operation)
    {
        var harness = new WsfeHarness().EnqueueXml(Ok(operation, ""));
        var client = harness.Client;
        await (operation switch
        {
            "FEParamGetTiposCbte" => (Task)client.GetVoucherTypesAsync(cancellationToken: Ct),
            "FEParamGetTiposDoc" => (Task)client.GetDocumentTypesAsync(cancellationToken: Ct),
            "FEParamGetTiposConcepto" => (Task)client.GetConceptTypesAsync(cancellationToken: Ct),
            "FEParamGetTiposMonedas" => (Task)client.GetCurrencyTypesAsync(cancellationToken: Ct),
            "FEParamGetTiposIva" => (Task)client.GetVatRatesAsync(cancellationToken: Ct),
            "FEParamGetTiposTributos" => (Task)client.GetTaxTypesAsync(cancellationToken: Ct),
            "FEParamGetTiposOpcional" => (Task)client.GetOptionalTypesAsync(cancellationToken: Ct),
            _ => (Task)client.GetActivitiesAsync(cancellationToken: Ct),
        });
        WsfeXsd.Validate(harness.WsfeOperation()).Should().BeEmpty();
        harness.WsfeOperation().Name.LocalName.Should().Be(operation);
        harness.WsfeOperation().Elements().Should().ContainSingle();
    }

    [Fact]
    public async Task FEParamGetCondicionIvaReceptor()
    {
        var harness = new WsfeHarness().EnqueueXml(Ok("FEParamGetCondicionIvaReceptor", ""));
        await harness.Client.GetReceiverVatConditionsAsync("A", cancellationToken: Ct);
        await Check(harness, nameof(FEParamGetCondicionIvaReceptor));
    }

    [Fact]
    public async Task FEParamGetCotizacion()
    {
        var harness = new WsfeHarness().EnqueueXml(Ok("FEParamGetCotizacion", "<ResultGet><MonId>DOL</MonId><MonCotiz>1095.5</MonCotiz></ResultGet>"));
        await harness.Client.GetQuotationAsync("DOL", cancellationToken: Ct);
        await Check(harness, nameof(FEParamGetCotizacion));
    }

    [Fact]
    public async Task FECAESolicitar_InvoiceWithIva()
    {
        var harness = new WsfeHarness().EnqueueXml(Empty("FECAESolicitar"));
        await harness.Client.AuthorizeAsync(WsfeVouchers.FacturaB(), cancellationToken: Ct);
        await Check(harness, "FECAESolicitar.InvoiceWithIva");
    }

    [Fact]
    public async Task FECAESolicitar_WithTributos()
    {
        var voucher = WsfeVouchers.FacturaB() with
        {
            TotalAmount = 12300,
            TaxAmount = 200,
            Taxes = [new WsfeTax(99, "Impuesto municipal", 10000, 2m, 200)],
        };
        var harness = new WsfeHarness().EnqueueXml(Empty("FECAESolicitar"));
        await harness.Client.AuthorizeAsync(voucher, cancellationToken: Ct);
        await Check(harness, "FECAESolicitar.WithTributos");
    }

    [Fact]
    public async Task FECAESolicitar_CreditNoteWithAssociatedVouchers()
    {
        var voucher = WsfeVouchers.FacturaB() with
        {
            VoucherType = 8,
            AssociatedVouchers =
            [
                new WsfeAssociatedVoucher(6, 1, 26505, "30717329654", new DateOnly(2026, 4, 30)),
                new WsfeAssociatedVoucher(6, 1, 26504, null, null),
            ],
        };
        var harness = new WsfeHarness().EnqueueXml(Empty("FECAESolicitar"));
        await harness.Client.AuthorizeAsync(voucher, cancellationToken: Ct);
        await Check(harness, "FECAESolicitar.WithCbtesAsoc");
    }

    [Fact]
    public async Task FECAESolicitar_WithOpcionales()
    {
        var voucher = WsfeVouchers.FacturaB() with
        {
            VoucherType = 206,
            OptionalFields = [new WsfeOptionalField("2101", "0170099220000067055394"), new WsfeOptionalField("27", "SCA")],
        };
        var harness = new WsfeHarness().EnqueueXml(Empty("FECAESolicitar"));
        await harness.Client.AuthorizeAsync(voucher, cancellationToken: Ct);
        await Check(harness, "FECAESolicitar.WithOpcionales");
    }

    [Fact]
    public async Task FECAESolicitar_ServicesInForeignCurrencyWithEveryOptionalBlock()
    {
        var voucher = WsfeVouchers.FacturaB() with
        {
            Concept = 3,
            CurrencyId = "DOL",
            ExchangeRate = 1095.5m,
            SameCurrencyForeignCancellation = true,
            ServiceStartDate = new DateOnly(2026, 5, 1),
            ServiceEndDate = new DateOnly(2026, 5, 31),
            PaymentDueDate = new DateOnly(2026, 5, 10),
            AssociatedPeriod = new WsfePeriod(new DateOnly(2026, 4, 1), new DateOnly(2026, 4, 30)),
            AssociatedVouchers = [new WsfeAssociatedVoucher(1, 1, 1, null, null)],
            Taxes = [new WsfeTax(1, null, 10000, 0.5m, 50)],
            OptionalFields = [new WsfeOptionalField("22", "S")],
            Buyers = [new WsfeBuyer(80, 20111111112, 100m)],
            Activities = [new WsfeActivity(46123)],
        };
        var harness = new WsfeHarness().EnqueueXml(Empty("FECAESolicitar"));
        await harness.Client.AuthorizeAsync(voucher, cancellationToken: Ct);
        await Check(harness, "FECAESolicitar.ForeignCurrencyAllBlocks");
    }

    [Fact]
    public async Task Xsd_RejectsTheOriginalSdkElementOrder()
    {
        var harness = new WsfeHarness().EnqueueXml(Empty("FECAESolicitar"));
        await harness.Client.AuthorizeAsync(WsfeVouchers.FacturaB(), cancellationToken: Ct);
        var operation = harness.WsfeOperation();
        var detail = operation.Descendants().Single(e => e.Name.LocalName == "FECAEDetRequest");
        var ns = detail.Name.Namespace;
        // El original ubica PtoVta y CbteTipo dentro del detalle y antes de MonCotiz; el XSD oficial no lo admite.
        detail.Element(ns + "MonId")!.AddAfterSelf(new XElement(ns + "PtoVta", 1), new XElement(ns + "CbteTipo", 6));

        WsfeXsd.Validate(operation).Should().NotBeEmpty();
    }
}
