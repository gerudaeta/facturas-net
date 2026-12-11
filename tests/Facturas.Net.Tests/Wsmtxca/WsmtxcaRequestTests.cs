using System.Xml.Linq;
using AwesomeAssertions;
using Facturas.Net.Tests.Support;

namespace Facturas.Net.Tests.Wsmtxca;

/// <summary>Un snapshot Verify por operación y variante, más el orden de los hijos y las reglas de serialización del original.</summary>
public class WsmtxcaRequestTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Task Check(WsmtxcaHarness harness, string name) =>
        Verify(XDocument.Parse(harness.WsmtxcaRequests[0].Body)).UseDirectory("Snapshots").UseFileName($"WsmtxcaRequest.{name}");

    private static WsmtxcaHarness Ready(string operation, string tree) =>
        new WsmtxcaHarness().EnqueueTree(operation, tree);

    private static async Task<XElement> Sent(WsmtxcaVoucher voucher)
    {
        var harness = Ready("autorizarComprobante", "{\"resultado\":\"R\"}");
        await harness.Client.AuthorizeAsync(voucher, cancellationToken: Ct);
        return harness.Operation().Element("comprobanteCAERequest")!;
    }

    private static string[] Names(XElement element) => [.. element.Elements().Select(e => e.Name.LocalName)];

    [Fact]
    public async Task Envelope_UsesSoap11PrefixModeWithAuthFirst_AndTheOperationAction()
    {
        var harness = Ready("autorizarComprobante", "{\"resultado\":\"R\"}");
        await harness.Client.AuthorizeAsync(WsmtxcaVouchers.FacturaA(), 20304050607, cancellationToken: Ct);

        var body = harness.WsmtxcaRequests[0].Body;
        body.Should().StartWith("<?xml version=\"1.0\" encoding=\"utf-8\"?><soap:Envelope");
        body.Should().Contain("<tns:autorizarComprobanteRequest xmlns:tns=\"http://impl.service.wsmtxca.afip.gov.ar/service/\">");
        body.Should().Contain("xmlns:soap=\"http://schemas.xmlsoap.org/soap/envelope/\"");
        body.IndexOf("<authRequest>", StringComparison.Ordinal).Should().BeInRange(1, body.IndexOf("<comprobanteCAERequest>", StringComparison.Ordinal) - 1);
        Names(harness.Operation()).Should().Equal("authRequest", "comprobanteCAERequest");
        Names(harness.Operation().Element("authRequest")!).Should().Equal("token", "sign", "cuitRepresentada");
        var request = harness.WsmtxcaRequests[0];
        request.Uri!.ToString().Should().Be("https://fwshomo.afip.gov.ar/wsmtxca/services/MTXCAService");
        request.Headers["SOAPAction"].Should().Be("\"http://impl.service.wsmtxca.afip.gov.ar/service/autorizarComprobante\"");
        request.ContentHeaders["Content-Type"].Should().Be("text/xml; charset=\"utf-8\"");
    }

    [Fact]
    public async Task ConsultarUltimoComprobanteAutorizado()
    {
        var harness = Ready("consultarUltimoComprobanteAutorizado", "{\"numeroComprobante\":\"4\"}");
        await harness.Client.GetLastAuthorizedVoucherAsync(4, 1, cancellationToken: Ct);
        Names(harness.Operation()).Should().Equal("authRequest", "consultaUltimoComprobanteAutorizadoRequest");
        Names(harness.Operation().Element("consultaUltimoComprobanteAutorizadoRequest")!).Should().Equal("codigoTipoComprobante", "numeroPuntoVenta");
        await Check(harness, nameof(ConsultarUltimoComprobanteAutorizado));
    }

    [Fact]
    public async Task ConsultarComprobante()
    {
        var harness = Ready("consultarComprobante", "{\"comprobanteResponse\":{\"fechaEmision\":\"20260301\"}}");
        await harness.Client.LookupVoucherAsync(8, 6, 25, 20304050607, cancellationToken: Ct);
        Names(harness.Operation().Element("consultaComprobanteRequest")!).Should().Equal("codigoTipoComprobante", "numeroPuntoVenta", "numeroComprobante");
        await Check(harness, nameof(ConsultarComprobante));
    }

    [Fact]
    public async Task ConsultarPuntosVenta()
    {
        var harness = Ready("consultarPuntosVenta", "{}");
        await harness.Client.GetSalesPointsAsync(20304050607, cancellationToken: Ct);
        Names(harness.Operation()).Should().Equal("authRequest");
        await Check(harness, nameof(ConsultarPuntosVenta));
    }

    [Fact]
    public async Task AutorizarComprobante_FacturaA()
    {
        var harness = Ready("autorizarComprobante", "{\"resultado\":\"R\"}");
        await harness.Client.AuthorizeAsync(WsmtxcaVouchers.FacturaA(), 20304050607, cancellationToken: Ct);
        await Check(harness, nameof(AutorizarComprobante_FacturaA));
    }

    [Fact]
    public async Task AutorizarComprobante_AllBlocks()
    {
        var harness = Ready("autorizarComprobante", "{\"resultado\":\"R\"}");
        await harness.Client.AuthorizeAsync(WsmtxcaVouchers.Full(), 20304050607, cancellationToken: Ct);
        await Check(harness, nameof(AutorizarComprobante_AllBlocks));
    }

    [Fact]
    public async Task Voucher_ChildrenFollowTheSpecOrder()
    {
        var request = await Sent(WsmtxcaVouchers.Full());

        Names(request).Should().Equal(
            "codigoTipoComprobante", "numeroPuntoVenta", "numeroComprobante", "fechaEmision",
            "codigoTipoDocumento", "numeroDocumento", "condicionIVAReceptor",
            "importeGravado", "importeNoGravado", "importeExento", "importeSubtotal", "importeOtrosTributos", "importeTotal",
            "codigoMoneda", "cotizacionMoneda", "codigoConcepto",
            "fechaServicioDesde", "fechaServicioHasta", "fechaVencimientoPago", "cancelaEnMismaMonedaExtranjera",
            "arrayComprobantesAsociados", "periodoComprobantesAsociados", "arrayCompradores", "arrayOtrosTributos",
            "arrayItems", "arraySubtotalesIVA", "arrayDatosAdicionales", "arrayActividades");
        Names(request.Element("arrayItems")!.Element("item")!).Should().Equal(
            "unidadesMtx", "codigoMtx", "codigo", "descripcion", "cantidad", "codigoUnidadMedida", "precioUnitario", "importeBonificacion", "codigoCondicionIVA", "importeIVA", "importeItem");
        Names(request.Element("arrayComprobantesAsociados")!.Element("comprobanteAsociado")!).Should().Equal("codigoTipoComprobante", "numeroPuntoVenta", "numeroComprobante", "cuit", "fechaEmision");
        Names(request.Element("arrayOtrosTributos")!.Element("otroTributo")!).Should().Equal("codigo", "descripcion", "baseImponible", "importe");
        Names(request.Element("arrayCompradores")!.Element("comprador")!).Should().Equal("codigoTipoDocumento", "numeroDocumento", "porcentaje");
        Names(request.Element("arrayDatosAdicionales")!.Elements("datoAdicional").First()).Should().Equal("t", "c1", "c2");
    }

    [Fact]
    public async Task Voucher_AmountsGoAsMajorUnitsWithoutTrailingZeros_AndUnitPriceWithSixDecimals()
    {
        var request = await Sent(WsmtxcaVouchers.Full());
        string Value(params string[] path) => path.Aggregate(request, (e, n) => e.Element(n)!).Value;

        Value("importeGravado").Should().Be("100");
        Value("importeSubtotal").Should().Be("100");
        Value("importeOtrosTributos").Should().Be("3");
        Value("importeTotal").Should().Be("124");
        Value("cotizacionMoneda").Should().Be("1050.5");
        Value("fechaEmision").Should().Be("2026-03-04");
        Value("fechaServicioDesde").Should().Be("2026-03-01");
        Value("cancelaEnMismaMonedaExtranjera").Should().Be("S");
        Value("arrayItems", "item", "cantidad").Should().Be("1.5");
        Value("arrayItems", "item", "precioUnitario").Should().Be("66.666667");
        Value("arrayItems", "item", "importeBonificacion").Should().Be("0.5");
        Value("arrayItems", "item", "importeIVA").Should().Be("21");
        Value("arrayItems", "item", "importeItem").Should().Be("121");
        Value("arrayItems", "item", "descripcion").Should().Be("Producto <uno> & más");
        Value("arrayComprobantesAsociados", "comprobanteAsociado", "fechaEmision").Should().Be("2026-02-01");
        Value("arrayCompradores", "comprador", "porcentaje").Should().Be("50.5");
        Value("arrayOtrosTributos", "otroTributo", "baseImponible").Should().Be("100");
        Value("arraySubtotalesIVA", "subtotalIVA", "importe").Should().Be("21");
        Value("arrayActividades", "actividad", "codigo").Should().Be("620100");
    }

    [Fact]
    public async Task Voucher_CentValuesKeepTheirDecimals()
    {
        var voucher = WsmtxcaVouchers.FacturaA() with
        {
            TotalAmount = 22101,
            Items =
            [
                new WsmtxcaItem { Description = "a", Quantity = 2m, Unit = 7, UnitPrice = 100m, VatConditionId = 3, VatAmount = 0, Amount = 10000 },
                new WsmtxcaItem { Description = "b", Quantity = 1m, Unit = 7, UnitPrice = 100m, VatConditionId = 5, VatAmount = 2101, Amount = 12101 },
                new WsmtxcaItem { Description = "c", Quantity = 1m, Unit = 7, UnitPrice = 0.02m, VatConditionId = 5, Amount = 2 },
            ],
            VatSubtotals = [new WsfeVatRate(3, 10000, 0), new WsfeVatRate(5, 10000, 2101)],
        };

        var request = await Sent(voucher);

        request.Element("importeTotal")!.Value.Should().Be("221.01");
        var items = request.Element("arrayItems")!.Elements("item").ToList();
        items.Select(i => i.Element("importeItem")!.Value).Should().Equal("100", "121.01", "0.02");
        items.Select(i => i.Element("importeIVA")?.Value).Should().Equal("0", "21.01", null);
        items[2].Element("precioUnitario")!.Value.Should().Be("0.020000");
        request.Element("arraySubtotalesIVA")!.Elements("subtotalIVA").Select(s => (s.Element("codigo")!.Value, s.Element("importe")!.Value)).Should().Equal(("3", "0"), ("5", "21.01"));
    }

    [Fact]
    public async Task Voucher_UnidentifiedReceiver_OmitsDocumentTypeAndNumber()
    {
        var request = await Sent(WsmtxcaVouchers.FacturaA() with { DocumentType = 99, DocumentNumber = 0 });

        request.Element("codigoTipoDocumento").Should().BeNull();
        request.Element("numeroDocumento").Should().BeNull();
        request.Element("condicionIVAReceptor").Should().NotBeNull();
    }

    [Fact]
    public async Task Voucher_WithoutOptionals_OmitsEveryOptionalElement()
    {
        var request = await Sent(WsmtxcaVouchers.FacturaA() with { VoucherNumber = null, ExchangeRate = null });

        Names(request).Should().Equal(
            "codigoTipoComprobante", "numeroPuntoVenta", "fechaEmision", "codigoTipoDocumento", "numeroDocumento", "condicionIVAReceptor",
            "importeGravado", "importeNoGravado", "importeExento", "importeSubtotal", "importeTotal", "codigoMoneda", "codigoConcepto",
            "arrayItems", "arraySubtotalesIVA");
        request.Element("importeOtrosTributos").Should().BeNull();
        request.Element("arrayOtrosTributos").Should().BeNull();
        request.Element("arrayItems")!.Element("item")!.Element("codigo").Should().BeNull();
    }

    [Fact]
    public async Task Voucher_Tribute_SendsAmountAndDetailTogether()
    {
        var voucher = WsmtxcaVouchers.FacturaA() with
        {
            TaxAmount = 300,
            TotalAmount = 12400,
            Taxes = [new WsfeTax(2, null, 10000, 3m, 300)],
        };

        var request = await Sent(voucher);

        request.Element("importeOtrosTributos")!.Value.Should().Be("3");
        var tribute = request.Element("arrayOtrosTributos")!.Element("otroTributo")!;
        Names(tribute).Should().Equal("codigo", "baseImponible", "importe");
    }

    [Fact]
    public async Task Voucher_AdditionalDataFce_KeepsTheOriginalShape()
    {
        var voucher = WsmtxcaVouchers.FacturaA() with
        {
            AdditionalData = [new WsmtxcaAdditionalData(21, "1234567890123456789012", "EMISOR.ALIAS"), new WsmtxcaAdditionalData(27, "SCA")],
        };

        var data = (await Sent(voucher)).Element("arrayDatosAdicionales")!.Elements("datoAdicional").ToList();

        data.Select(d => string.Join("|", d.Elements().Select(e => $"{e.Name.LocalName}={e.Value}"))).Should().Equal("t=21|c1=1234567890123456789012|c2=EMISOR.ALIAS", "t=27|c1=SCA");
    }

    [Fact]
    public async Task Voucher_TaxAmountWithoutDetail_IsRejectedBeforeAnyCall()
    {
        var harness = new WsmtxcaHarness();

        var act = () => harness.Client.AuthorizeAsync(WsmtxcaVouchers.FacturaA() with { TaxAmount = 100 }, cancellationToken: Ct);

        (await act.Should().ThrowAsync<ArcaValidationException>()).Which.Field.Should().Be("taxes");
        harness.LoginCount.Should().Be(0);
        harness.WsmtxcaRequests.Should().BeEmpty();
    }

    [Fact]
    public async Task Voucher_WithoutItems_IsRejectedBeforeAnyCall()
    {
        var harness = new WsmtxcaHarness();

        var act = () => harness.Client.AuthorizeAsync(WsmtxcaVouchers.FacturaA() with { Items = [] }, cancellationToken: Ct);

        (await act.Should().ThrowAsync<ArcaValidationException>()).Which.Field.Should().Be("items");
        harness.WsmtxcaRequests.Should().BeEmpty();
    }

    [Fact]
    public async Task Voucher_UnitPriceWithMoreThanSixDecimals_IsRejectedBeforeAnyCall()
    {
        var harness = new WsmtxcaHarness();
        var voucher = WsmtxcaVouchers.FacturaA() with
        {
            Items = [WsmtxcaVouchers.FacturaA().Items[0] with { UnitPrice = 1.1234567m }],
        };

        var act = () => harness.Client.AuthorizeAsync(voucher, cancellationToken: Ct);

        (await act.Should().ThrowAsync<ArcaValidationException>()).Which.Field.Should().Be("items.unitPrice");
        harness.WsmtxcaRequests.Should().BeEmpty();
    }

    [Fact]
    public void Constructor_ValidatesOptions()
    {
        var harness = new WsmtxcaHarness();
        var act = () => new WsmtxcaClient(new FakeHttpClientFactory(), new ArcaOptions(), harness.Wsaa, TimeProvider.System, Microsoft.Extensions.Logging.Abstractions.NullLogger<WsmtxcaClient>.Instance);

        act.Should().Throw<ArcaConfigurationException>();
    }
}
