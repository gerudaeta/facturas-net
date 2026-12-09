using System.Text.Json;
using System.Xml.Linq;
using AwesomeAssertions;
using Facturas.Net.Tests.Support;

namespace Facturas.Net.Tests.Wsfe;

public class WsfeReadTests
{
    private static readonly XNamespace _ns = WsfeHarness.Namespace;

    private static string Fixture(string name) => Fixtures.Read($"Wsfe/{name}");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task GetServerStatusAsync_SendsNoAuthAndParsesStatuses()
    {
        var harness = new WsfeHarness().EnqueueTree(JsonDocument.Parse(Fixture("fedummy.fixture.json")).RootElement.GetProperty("tree").GetRawText());

        var status = await harness.Client.GetServerStatusAsync(Ct);

        status.Should().Be(new WsfeServerStatus("OK", "OK", "OK"));
        harness.LoginCount.Should().Be(0);
        harness.WsfeOperation().Name.Should().Be(_ns + "FEDummy");
        harness.WsfeOperation().Elements().Should().BeEmpty();
    }

    [Fact]
    public async Task Read_SendsAuthFirstWithTicketAndTaxId()
    {
        var harness = new WsfeHarness().EnqueueTree(Fixture("fecompultimoautorizado.response.tree.json"));

        var next = await harness.Client.GetNextVoucherNumberAsync(1, 6, cancellationToken: Ct);

        next.Should().Be(42);
        var children = harness.WsfeOperation().Elements().ToList();
        children.Select(e => e.Name.LocalName).Should().Equal("Auth", "PtoVta", "CbteTipo");
        children[0].Elements().Select(e => e.Value).Should().Equal("token", "sign", "20304050607");
        harness.WsfeRequests.Should().ContainSingle().Which.Uri.Should().Be(ArcaEndpoints.GetUrl(ArcaService.Wsfe, ArcaEnvironment.Test));
    }

    [Theory]
    [InlineData("0", 1)]
    [InlineData("41", 42)]
    [InlineData(" 00041 ", 42)]
    [InlineData("99999999", 100000000)]
    public async Task GetNextVoucherNumberAsync_AcceptsStrictIntegers(string wire, long expected)
    {
        var harness = new WsfeHarness().EnqueueXml(Result("FECompUltimoAutorizado", $"<CbteNro>{wire}</CbteNro>"));

        (await harness.Client.GetNextVoucherNumberAsync(1, 6, cancellationToken: Ct)).Should().Be(expected);
    }

    [Theory]
    [InlineData("<CbteNro></CbteNro>")]
    [InlineData("<CbteNro>   </CbteNro>")]
    [InlineData("<CbteNro>-1</CbteNro>")]
    [InlineData("<CbteNro>1.5</CbteNro>")]
    [InlineData("<CbteNro>1e2</CbteNro>")]
    [InlineData("<CbteNro>100000000</CbteNro>")]
    [InlineData("<CbteNro>not-a-number</CbteNro>")]
    [InlineData("")]
    public async Task GetNextVoucherNumberAsync_RejectsInvalidIntegers(string element)
    {
        var harness = new WsfeHarness().EnqueueXml(Result("FECompUltimoAutorizado", element));

        var act = () => harness.Client.GetNextVoucherNumberAsync(1, 6, cancellationToken: Ct);

        (await act.Should().ThrowAsync<ArcaInvalidSoapResponseException>()).Which.Message.Should().Be("Invalid WSFE last authorized number");
    }

    [Fact]
    public async Task LookupVoucherAsync_Found_MapsFieldsAndCents()
    {
        var harness = new WsfeHarness().EnqueueTree(Fixture("fecompconsultar-found.response.tree.json"));

        var voucher = await harness.Client.LookupVoucherAsync(1, 6, 77, cancellationToken: Ct);

        voucher.Should().NotBeNull();
        voucher!.VoucherNumber.Should().Be(77);
        voucher.VoucherDate.Should().Be(new DateOnly(2026, 5, 1));
        voucher.SalesPoint.Should().Be(1);
        voucher.VoucherType.Should().Be(6);
        voucher.Concept.Should().Be(1);
        voucher.DocumentType.Should().Be(80);
        voucher.DocumentNumber.Should().Be("30717329654");
        voucher.ReceiverVatConditionId.Should().Be(1);
        voucher.TotalAmount.Should().Be(12100);
        voucher.NetAmount.Should().Be(10000);
        voucher.VatAmount.Should().Be(2100);
        voucher.NonTaxableAmount.Should().Be(0);
        voucher.CurrencyId.Should().Be("PES");
        voucher.ExchangeRate.Should().Be(1m);
        voucher.Result.Should().Be(WsfeResult.Approved);
        voucher.Cae.Should().Be("74123456789012");
        voucher.CaeExpiry.Should().Be(new DateOnly(2026, 5, 11));
        voucher.VatRates.Should().BeNull();
        var operation = harness.WsfeOperation();
        operation.Element(_ns + "FeCompConsReq")!.Elements().Select(e => e.Name.LocalName).Should().Equal("CbteTipo", "CbteNro", "PtoVta");
        operation.Element(_ns + "FeCompConsReq")!.Elements().Select(e => e.Value).Should().Equal("6", "77", "1");
    }

    [Fact]
    public async Task LookupVoucherAsync_Details_ParsesDecimalStringsExactly()
    {
        var harness = new WsfeHarness().EnqueueTree(Fixture("fecompconsultar-details.response.tree.json"));

        var voucher = (await harness.Client.LookupVoucherAsync(1, 6, 77, cancellationToken: Ct))!;

        voucher.TotalAmount.Should().Be(23349);
        voucher.VatAmount.Should().Be(3149);
        voucher.VatRates.Should().Equal(new WsfeVatRate(5, 10000, 2100), new WsfeVatRate(4, 10000, 1050));
        voucher.Taxes.Should().Equal(new WsfeTax(99, "Fixture tax", 20000, 1m, 200));
        voucher.ServiceStartDate.Should().Be(new DateOnly(2026, 9, 1));
        voucher.ServiceEndDate.Should().Be(new DateOnly(2026, 9, 30));
        voucher.PaymentDueDate.Should().Be(new DateOnly(2026, 10, 1));
    }

    [Fact]
    public async Task LookupVoucherAsync_AssociatedVouchers_SingleElementBecomesList()
    {
        var harness = new WsfeHarness().EnqueueTree(Fixture("fecompconsultar-associated-vouchers.response.tree.json"));

        var voucher = (await harness.Client.LookupVoucherAsync(1, 13, 9, cancellationToken: Ct))!;

        voucher.AssociatedVouchers.Should().Equal(new WsfeAssociatedVoucher(11, 1, 7, null, null));
    }

    [Fact]
    public async Task LookupVoucherAsync_MalformedDetailRow_LeavesWholeListAbsent()
    {
        const string Body = "<ResultGet><CbteDesde>1</CbteDesde><Iva><AlicIva><Id>5</Id><BaseImp>100.00</BaseImp></AlicIva></Iva></ResultGet>";
        var harness = new WsfeHarness().EnqueueXml(Result("FECompConsultar", Body));

        (await harness.Client.LookupVoucherAsync(1, 6, 1, cancellationToken: Ct))!.VatRates.Should().BeNull();
    }

    [Fact]
    public async Task LookupVoucherAsync_Error602_ReturnsNull()
    {
        var harness = new WsfeHarness().EnqueueTree(Fixture("fecompconsultar-not-found-602.response.tree.json"));

        (await harness.Client.LookupVoucherAsync(1, 6, 77, cancellationToken: Ct)).Should().BeNull();
    }

    [Fact]
    public async Task LookupVoucherAsync_Error602MixedWithOther_Throws()
    {
        const string Errors = "<Errors><Err><Code>602</Code><Msg>Sin Resultados</Msg></Err><Err><Code>1005</Code><Msg>Punto de venta inválido</Msg></Err></Errors>";
        var harness = new WsfeHarness().EnqueueXml(Result("FECompConsultar", Errors));

        var act = () => harness.Client.LookupVoucherAsync(1, 6, 77, cancellationToken: Ct);

        var error = (await act.Should().ThrowAsync<ArcaServiceException>()).Which;
        error.ServiceCode.Should().Be("602");
        error.Issues.Should().HaveCount(2);
    }

    [Fact]
    public async Task LookupVoucherAsync_NoResultGetAndNoErrors_Throws()
    {
        var harness = new WsfeHarness().EnqueueXml(Result("FECompConsultar", ""));

        var act = () => harness.Client.LookupVoucherAsync(1, 6, 77, cancellationToken: Ct);

        (await act.Should().ThrowAsync<ArcaServiceException>()).Which.Message.Should().Be("WSFE did not return the consulted voucher");
    }

    [Theory]
    [InlineData("<CbteDesde>12abc</CbteDesde>")]
    [InlineData("<CbteDesde>0</CbteDesde>")]
    [InlineData("<CbteDesde>100000000</CbteDesde>")]
    [InlineData("<CbteDesde></CbteDesde><CbteHasta>5</CbteHasta>")]
    [InlineData("<CbteHasta>12abc</CbteHasta>")]
    [InlineData("<CbteDesde>9</CbteDesde><CbteHasta>9abc</CbteHasta>")]
    [InlineData("<PtoVta>1</PtoVta>")]
    [InlineData("<CbteDesde>1</CbteDesde><PtoVta>100000</PtoVta>")]
    [InlineData("<CbteDesde>1</CbteDesde><CbteTipo>0</CbteTipo>")]
    public async Task LookupVoucherAsync_RejectsInvalidIntegers(string fields)
    {
        var harness = new WsfeHarness().EnqueueXml(Result("FECompConsultar", $"<ResultGet>{fields}</ResultGet>"));

        var act = () => harness.Client.LookupVoucherAsync(1, 6, 77, cancellationToken: Ct);

        (await act.Should().ThrowAsync<ArcaInvalidSoapResponseException>()).Which.Message.Should().StartWith("Invalid WSFE ");
    }

    [Theory]
    [InlineData("<CbteDesde> 00077 </CbteDesde>", 77)]
    [InlineData("<CbteHasta> 00077 </CbteHasta>", 77)]
    [InlineData("<CbteDesde>1</CbteDesde><CbteHasta>2</CbteHasta>", 1)]
    [InlineData("<CbteDesde>99999999</CbteDesde><CbteHasta>99999999</CbteHasta>", 99999999)]
    public async Task LookupVoucherAsync_VoucherNumberFromEitherField(string fields, long expected)
    {
        var harness = new WsfeHarness().EnqueueXml(Result("FECompConsultar", $"<ResultGet>{fields}</ResultGet>"));

        (await harness.Client.LookupVoucherAsync(1, 6, 77, cancellationToken: Ct))!.VoucherNumber.Should().Be(expected);
    }

    [Theory]
    [InlineData("PES", "N", null)]
    [InlineData("PES", "S", null)]
    [InlineData("DOL", "N", false)]
    [InlineData("DOL", "S", true)]
    [InlineData("DOL", "invalid", null)]
    public async Task LookupVoucherAsync_ForeignFlagOnlyForForeignCurrencyWithValidValue(string currency, string flag, bool? expected)
    {
        var fields = $"<ResultGet><CbteDesde>1</CbteDesde><MonId>{currency}</MonId><CanMisMonExt>{flag}</CanMisMonExt></ResultGet>";
        var harness = new WsfeHarness().EnqueueXml(Result("FECompConsultar", fields));

        (await harness.Client.LookupVoucherAsync(1, 6, 1, cancellationToken: Ct))!.SameCurrencyForeignCancellation.Should().Be(expected);
    }

    [Fact]
    public async Task GetSalesPointsAsync_MapsListSingleElementAndDeletion()
    {
        using var cases = JsonDocument.Parse(Fixture("feparamgetptosventa.cases.json"));
        var tree = (string name) => cases.RootElement.GetProperty("cases").EnumerateArray().Single(c => c.GetProperty("name").GetString() == name).GetProperty("tree").GetRawText();
        var harness = new WsfeHarness()
            .EnqueueTree(tree("lista"))
            .EnqueueTree(tree("uno solo, FchBaja NULL"))
            .EnqueueTree(tree("dado de baja"))
            .EnqueueTree(tree("sin puntos (602)"));

        (await harness.Client.GetSalesPointsAsync(cancellationToken: Ct)).Should().Equal(
            new WsfeSalesPoint(1, null, false, null),
            new WsfeSalesPoint(2, null, false, null));
        (await harness.Client.GetSalesPointsAsync(cancellationToken: Ct)).Should().Equal(new WsfeSalesPoint(1, "CAE - Monotributo", false, null));
        (await harness.Client.GetSalesPointsAsync(cancellationToken: Ct)).Should().Equal(new WsfeSalesPoint(2, "CAE", true, new DateOnly(2026, 3, 1)));
        (await harness.Client.GetSalesPointsAsync(cancellationToken: Ct)).Should().BeEmpty();
    }

    [Fact]
    public async Task GetSalesPointsAsync_ErrorsThrowServiceException()
    {
        using var cases = JsonDocument.Parse(Fixture("feparamgetptosventa.cases.json"));
        var tree = (string name) => cases.RootElement.GetProperty("cases").EnumerateArray().Single(c => c.GetProperty("name").GetString() == name).GetProperty("tree").GetRawText();
        var harness = new WsfeHarness().EnqueueTree(tree("error 500")).EnqueueTree(tree("602 mas otro error"));

        var generic = () => harness.Client.GetSalesPointsAsync(cancellationToken: Ct);
        var error = (await generic.Should().ThrowAsync<ArcaServiceException>()).Which;
        error.ServiceCode.Should().Be("500");
        error.Message.Should().Be("(500) Servicio no disponible");

        var mixed = () => harness.Client.GetSalesPointsAsync(cancellationToken: Ct);
        (await mixed.Should().ThrowAsync<ArcaServiceException>()).Which.ServiceCode.Should().Be("602");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public async Task Catalogs_MapIdAndDescription(int index)
    {
        using var document = JsonDocument.Parse(Fixture("feparamget-catalogs.cases.json"));
        var entry = document.RootElement.GetProperty("cases")[index];
        var operation = entry.GetProperty("operation").GetString()!;
        var tree = $"{{\"{operation}Response\":{{\"{operation}Result\":{{\"ResultGet\":{{\"{entry.GetProperty("resultKey").GetString()}\":{entry.GetProperty("rawEntry").GetRawText()}}}}}}}}}";
        var harness = new WsfeHarness().EnqueueTree(tree);
        var client = harness.Client;

        var result = await (entry.GetProperty("method").GetString() switch
        {
            "getVoucherTypes" => client.GetVoucherTypesAsync(cancellationToken: Ct),
            "getDocumentTypes" => client.GetDocumentTypesAsync(cancellationToken: Ct),
            "getConceptTypes" => client.GetConceptTypesAsync(cancellationToken: Ct),
            "getVatRates" => client.GetVatRatesAsync(cancellationToken: Ct),
            "getTaxTypes" => client.GetTaxTypesAsync(cancellationToken: Ct),
            "getOptionalTypes" => client.GetOptionalTypesAsync(cancellationToken: Ct),
            _ => throw new InvalidOperationException("unknown method"),
        });

        var expected = entry.GetProperty("expected")[0];
        result.Should().Equal(new WsfeCatalogEntry(expected.GetProperty("id").GetInt32(), expected.GetProperty("description").GetString()!));
        harness.WsfeOperation().Name.LocalName.Should().Be(operation);
        harness.WsfeOperation().Elements().Should().ContainSingle().Which.Name.LocalName.Should().Be("Auth");
    }

    [Fact]
    public async Task GetCurrencyTypesAsync_KeepsStringIdsAndNullDates()
    {
        var tree = JsonDocument.Parse(Fixture("feparamgettiposmonedas.fixture.json")).RootElement.GetProperty("tree").GetRawText();
        var harness = new WsfeHarness().EnqueueTree(tree);

        (await harness.Client.GetCurrencyTypesAsync(cancellationToken: Ct)).Should().Equal(
            new WsfeCurrencyType("USD", "Dolar Estadounidense", "20200101", "NULL"));
    }

    [Fact]
    public async Task GetActivitiesAsync_ParsesIdAndOrder()
    {
        var tree = JsonDocument.Parse(Fixture("feparamgetactividades.fixture.json")).RootElement.GetProperty("tree").GetRawText();
        var harness = new WsfeHarness().EnqueueTree(tree);

        (await harness.Client.GetActivitiesAsync(cancellationToken: Ct)).Should().Equal(new WsfeActivityType(46123, "Venta al por menor", 1));
    }

    [Fact]
    public async Task GetReceiverVatConditionsAsync_SendsClassWhenGivenAndAfterAuth()
    {
        var tree = JsonDocument.Parse(Fixture("feparamgetcondicionivareceptor.fixture.json")).RootElement.GetProperty("tree").GetRawText();
        var harness = new WsfeHarness().EnqueueTree(tree);

        var result = await harness.Client.GetReceiverVatConditionsAsync("A", cancellationToken: Ct);

        result.Should().Equal(new WsfeReceiverVatCondition(1, "IVA Responsable Inscripto", "A"));
        harness.WsfeOperation().Elements().Select(e => e.Name.LocalName).Should().Equal("Auth", "ClaseCmp");
    }

    [Fact]
    public async Task GetQuotationAsync_ParsesRateAsDecimal()
    {
        var tree = JsonDocument.Parse(Fixture("feparamgetcotizacion.fixture.json")).RootElement.GetProperty("tree").GetRawText();
        var harness = new WsfeHarness().EnqueueTree(tree);

        var quotation = await harness.Client.GetQuotationAsync("USD", cancellationToken: Ct);

        quotation.Should().Be(new WsfeQuotation("USD", 1095.5m, new DateOnly(2026, 5, 1)));
        harness.WsfeOperation().Elements().Select(e => e.Name.LocalName).Should().Equal("Auth", "MonId");
    }

    [Fact]
    public async Task Read_AuthenticationError600_RetriesOnceWithForcedTicket()
    {
        using var cases = JsonDocument.Parse(Fixture("auth-recovery-600.cases.json"));
        var harness = new WsfeHarness()
            .EnqueueTree(cases.RootElement.GetProperty("first").GetRawText())
            .EnqueueTree(cases.RootElement.GetProperty("second").GetRawText());

        var result = await harness.Client.GetVoucherTypesAsync(cancellationToken: Ct);

        result.Should().Equal(new WsfeCatalogEntry(6, "Factura B"));
        harness.WsfeRequests.Should().HaveCount(2);
        harness.LoginCount.Should().Be(2);
    }

    [Fact]
    public async Task Read_AuthenticationErrorWhenCallerForced_IsNotRetried()
    {
        using var cases = JsonDocument.Parse(Fixture("auth-recovery-600.cases.json"));
        var harness = new WsfeHarness().EnqueueTree(cases.RootElement.GetProperty("first").GetRawText());

        var act = () => harness.Client.GetVoucherTypesAsync(forceRefresh: true, cancellationToken: Ct);

        var error = (await act.Should().ThrowAsync<ArcaAuthenticationException>()).Which;
        error.Reason.Should().Be(ArcaAuthenticationReason.InvalidToken);
        error.ProviderCode.Should().Be("600");
        harness.WsfeRequests.Should().ContainSingle();
    }

    [Fact]
    public async Task Read_PersistentAuthenticationError_ThrowsAfterSingleRetry()
    {
        const string Rejected = "<Errors><Err><Code>601</Code><Msg>No aparecio CUIT en lista de relaciones</Msg></Err></Errors>";
        var harness = new WsfeHarness().EnqueueXml(Result("FEParamGetTiposCbte", Rejected)).EnqueueXml(Result("FEParamGetTiposCbte", Rejected));

        var act = () => harness.Client.GetVoucherTypesAsync(cancellationToken: Ct);

        (await act.Should().ThrowAsync<ArcaAuthenticationException>()).Which.Reason.Should().Be(ArcaAuthenticationReason.MissingRelationship);
        harness.WsfeRequests.Should().HaveCount(2);
    }

    [Fact]
    public async Task Read_BusinessError700_IsNotRetried()
    {
        var harness = new WsfeHarness().EnqueueXml(Result("FEParamGetTiposCbte", "<Errors><Err><Code>700</Code><Msg>Error de catálogo</Msg></Err></Errors>"));

        var act = () => harness.Client.GetVoucherTypesAsync(cancellationToken: Ct);

        (await act.Should().ThrowAsync<ArcaServiceException>()).Which.ServiceCode.Should().Be("700");
        harness.WsfeRequests.Should().ContainSingle();
    }

    [Fact]
    public async Task Read_TransportFailure_IsNotRetried()
    {
        var harness = new WsfeHarness().Enqueue(_ => FakeHttpHandler.Response("Bad Gateway", 502, "text/plain"));

        var act = () => harness.Client.GetVoucherTypesAsync(cancellationToken: Ct);

        (await act.Should().ThrowAsync<ArcaTransportException>()).Which.RequestMayHaveBeenSent.Should().BeTrue();
        harness.WsfeRequests.Should().ContainSingle();
    }

    [Fact]
    public async Task Read_SoapFault_Propagates()
    {
        var harness = new WsfeHarness().Enqueue(_ => FakeHttpHandler.Response(Fixture("soap-fault-1.2.response.xml"), 500, "application/soap+xml"));

        var act = () => harness.Client.GetVoucherTypesAsync(cancellationToken: Ct);

        (await act.Should().ThrowAsync<ArcaSoapFaultException>()).Which.FaultCode.Should().Be("soap12:Sender");
    }

    [Fact]
    public async Task Read_UsesProductionEndpointForProductionEnvironment()
    {
        var harness = new WsfeHarness(ArcaEnvironment.Production).EnqueueTree(Fixture("fecompultimoautorizado.response.tree.json"));

        await harness.Client.GetNextVoucherNumberAsync(1, 6, cancellationToken: Ct);

        harness.WsfeRequests[0].Uri!.Host.Should().Be("servicios1.afip.gov.ar");
    }

    private static string Result(string operation, string inner) =>
        $"<soap12:Envelope xmlns:soap12=\"http://www.w3.org/2003/05/soap-envelope\"><soap12:Body><{operation}Response xmlns=\"{WsfeHarness.Namespace}\"><{operation}Result>{inner}</{operation}Result></{operation}Response></soap12:Body></soap12:Envelope>";
}
