using System.Text.Json;
using AwesomeAssertions;
using Facturas.Net.Tests.Support;

namespace Facturas.Net.Tests.Wsfe;

public class WsfeAuthorizeTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Fixture(string name) => Fixtures.Read($"Wsfe/{name}");

    [Fact]
    public async Task AuthorizeAsync_Authorized_ParsesCaeAndDates()
    {
        var harness = new WsfeHarness().EnqueueTree(Fixture("fecaesolicitar-factura-b-base.response.tree.json"));

        var response = await harness.Client.AuthorizeAsync(WsfeVouchers.FacturaB(), cancellationToken: Ct);

        response.Header.Should().BeNull();
        var detail = response.Details.Should().ContainSingle().Subject;
        detail.Result.Should().Be(WsfeResult.Approved);
        detail.Cae.Should().Be("123456789");
        detail.CaeExpiry.Should().Be(new DateOnly(2026, 5, 1));
        detail.Observations.Should().BeEmpty();
        response.Errors.Should().BeEmpty();
    }

    [Fact]
    public async Task AuthorizeAsync_ObservationsKeepOrderAndCodes()
    {
        var harness = new WsfeHarness().EnqueueTree(Fixture("fecaesolicitar-authorized-observations.response.tree.json"));

        var response = await harness.Client.AuthorizeAsync(WsfeVouchers.FacturaB(), cancellationToken: Ct);

        response.Header!.Result.Should().Be(WsfeResult.Approved);
        response.Details[0].Observations.Should().Equal(
            new ArcaFiscalIssue(10041, "Primera observación"),
            new ArcaFiscalIssue(10042, "Segunda observación"));
    }

    [Fact]
    public async Task AuthorizeAsync_RejectedDetailAndHeaderErrors_AreReturnedNotThrown()
    {
        var harness = new WsfeHarness()
            .EnqueueTree(Fixture("fecaesolicitar-rejected-detail.response.tree.json"))
            .EnqueueTree(Fixture("fecaesolicitar-rejected-header-errors.response.tree.json"));

        var detail = await harness.Client.AuthorizeAsync(WsfeVouchers.FacturaB(), cancellationToken: Ct);
        detail.Details[0].Result.Should().Be(WsfeResult.Rejected);
        detail.Details[0].Cae.Should().BeNull();
        detail.Details[0].Observations.Select(o => o.Code).Should().Equal(10016, 10017);

        var header = await harness.Client.AuthorizeAsync(WsfeVouchers.FacturaB(), cancellationToken: Ct);
        header.Header!.Result.Should().Be(WsfeResult.Rejected);
        header.Details.Should().BeEmpty();
        header.Errors.Should().Equal(new ArcaFiscalIssue(10002, "CantReg inválido"), new ArcaFiscalIssue(1005, "Punto de venta inválido"));
    }

    [Fact]
    public async Task AuthorizeAsync_ContradictoryAndMultipleDetails_AreReturnedAsReceived()
    {
        var harness = new WsfeHarness()
            .EnqueueTree(Fixture("fecaesolicitar-indeterminate-contradictory.response.tree.json"))
            .EnqueueTree(Fixture("fecaesolicitar-detail-as-array.response.tree.json"));

        var contradictory = await harness.Client.AuthorizeAsync(WsfeVouchers.FacturaB(), cancellationToken: Ct);
        contradictory.Header!.Result.Should().Be(WsfeResult.Approved);
        contradictory.Details.Single().Result.Should().Be(WsfeResult.Rejected);
        contradictory.Details.Single().Cae.Should().Be("123");

        var array = await harness.Client.AuthorizeAsync(WsfeVouchers.FacturaB(), cancellationToken: Ct);
        array.Details.Should().ContainSingle().Which.Cae.Should().Be("123456789");
    }

    [Fact]
    public async Task AuthorizeAsync_AuthenticationErrorInResponse_IsReturnedAndNeverRetried()
    {
        var harness = new WsfeHarness().EnqueueTree(Fixture("fecaesolicitar-auth-rejected-600.response.tree.json"));

        var response = await harness.Client.AuthorizeAsync(WsfeVouchers.FacturaB(), cancellationToken: Ct);

        response.Errors.Should().ContainSingle().Which.Code.Should().Be(600);
        harness.WsfeRequests.Should().ContainSingle();
        harness.LoginCount.Should().Be(1);
    }

    [Fact]
    public async Task AuthorizeAsync_EmptyResult_ParsesToEmptyResponse()
    {
        var harness = new WsfeHarness().EnqueueXml(Fixture("fe-caesolicitar-empty-result.response.xml"));

        var response = await harness.Client.AuthorizeAsync(WsfeVouchers.FacturaB(), cancellationToken: Ct);

        response.Header.Should().BeNull();
        response.Details.Should().BeEmpty();
        response.Errors.Should().BeEmpty();
        response.Events.Should().BeEmpty();
    }

    [Fact]
    public async Task AuthorizeAsync_EventsAndProcessingFields_AreParsed()
    {
        const string Result = "<FeCabResp><Cuit>20304050607</Cuit><PtoVta>1</PtoVta><CbteTipo>6</CbteTipo><FchProceso>20260501101500</FchProceso><CantReg>1</CantReg><Resultado>a</Resultado><Reproceso>N</Reproceso></FeCabResp><Events><Evt><Code>39</Code><Msg>Mantenimiento</Msg></Evt></Events>";
        var harness = new WsfeHarness().EnqueueXml($"<soap12:Envelope xmlns:soap12=\"http://www.w3.org/2003/05/soap-envelope\"><soap12:Body><FECAESolicitarResponse xmlns=\"{WsfeHarness.Namespace}\"><FECAESolicitarResult>{Result}</FECAESolicitarResult></FECAESolicitarResponse></soap12:Body></soap12:Envelope>");

        var response = await harness.Client.AuthorizeAsync(WsfeVouchers.FacturaB(), cancellationToken: Ct);

        response.Header.Should().Be(new WsfeAuthorizationHeader(20304050607, 1, 6, "20260501101500", 1, WsfeResult.Approved, "N"));
        response.Events.Should().Equal(new ArcaFiscalIssue(39, "Mantenimiento"));
    }

    // Un código ausente o no numérico no descarta la respuesta: el CAE otorgado se conserva y el issue queda con código 0.
    [Theory]
    [InlineData("<Code>abc</Code><Msg>Observación sin código numérico</Msg>")]
    [InlineData("<Msg>Observación sin código numérico</Msg>")]
    [InlineData("<Code>-5</Code><Msg>Observación sin código numérico</Msg>")]
    public async Task AuthorizeAsync_ObservationWithMissingOrNonNumericCode_KeepsCaeAndUsesCodeZero(string observation)
    {
        var result = $"<FeCabResp><Resultado>A</Resultado></FeCabResp><FeDetResp><FECAEDetResponse><Resultado>A</Resultado><CAE>123456789</CAE><CAEFchVto>20260501</CAEFchVto><Observaciones><Obs>{observation}</Obs></Observaciones></FECAEDetResponse></FeDetResp>";
        var harness = new WsfeHarness().EnqueueXml($"<soap12:Envelope xmlns:soap12=\"http://www.w3.org/2003/05/soap-envelope\"><soap12:Body><FECAESolicitarResponse xmlns=\"{WsfeHarness.Namespace}\"><FECAESolicitarResult>{result}</FECAESolicitarResult></FECAESolicitarResponse></soap12:Body></soap12:Envelope>");

        var response = await harness.Client.AuthorizeAsync(WsfeVouchers.FacturaB(), cancellationToken: Ct);

        var detail = response.Details.Should().ContainSingle().Subject;
        detail.Cae.Should().Be("123456789");
        detail.Observations.Should().Equal(new ArcaFiscalIssue(0, "Observación sin código numérico"));
    }

    [Fact]
    public async Task AuthorizeAsync_ErrorAndEventWithoutNumericCode_AreKeptWithCodeZero()
    {
        const string Result = "<FeCabResp><Resultado>A</Resultado></FeCabResp><Errors><Err><Code>x</Code><Msg>Error</Msg></Err></Errors><Events><Evt><Msg>Evento</Msg></Evt></Events>";
        var harness = new WsfeHarness().EnqueueXml($"<soap12:Envelope xmlns:soap12=\"http://www.w3.org/2003/05/soap-envelope\"><soap12:Body><FECAESolicitarResponse xmlns=\"{WsfeHarness.Namespace}\"><FECAESolicitarResult>{Result}</FECAESolicitarResult></FECAESolicitarResponse></soap12:Body></soap12:Envelope>");

        var response = await harness.Client.AuthorizeAsync(WsfeVouchers.FacturaB(), cancellationToken: Ct);

        response.Errors.Should().Equal(new ArcaFiscalIssue(0, "Error"));
        response.Events.Should().Equal(new ArcaFiscalIssue(0, "Evento"));
    }

    [Fact]
    public async Task AuthorizeAsync_TransportFailure_IsNotRetried()
    {
        var harness = new WsfeHarness().Enqueue(_ => FakeHttpHandler.Response("Bad Gateway", 502, "text/plain"));

        var act = () => harness.Client.AuthorizeAsync(WsfeVouchers.FacturaB(), cancellationToken: Ct);

        (await act.Should().ThrowAsync<ArcaTransportException>()).Which.RequestMayHaveBeenSent.Should().BeTrue();
        harness.WsfeRequests.Should().ContainSingle();
    }

    [Fact]
    public async Task AuthorizeAsync_SoapFault_IsNotRetried()
    {
        var harness = new WsfeHarness().Enqueue(_ => FakeHttpHandler.Response(Fixture("soap-fault-1.1.response.xml"), 500));

        var act = () => harness.Client.AuthorizeAsync(WsfeVouchers.FacturaB(), cancellationToken: Ct);

        (await act.Should().ThrowAsync<ArcaSoapFaultException>()).Which.FaultCode.Should().Be("soap:Server");
        harness.WsfeRequests.Should().ContainSingle();
    }

    [Fact]
    public async Task AuthorizeAsync_NoJsonNumbersLeakIntoWire_AmountsHaveTwoDecimals()
    {
        var harness = new WsfeHarness().EnqueueXml(Fixture("fe-caesolicitar-empty-result.response.xml"));
        var voucher = WsfeVouchers.FacturaB() with { TotalAmount = 30, NetAmount = 30, VatAmount = 0, VatRates = null, CurrencyId = "DOL", ExchangeRate = 1095.500000m };

        await harness.Client.AuthorizeAsync(voucher, cancellationToken: Ct);

        var detail = harness.WsfeOperation().Descendants().Single(e => e.Name.LocalName == "FECAEDetRequest");
        detail.Elements().Where(e => e.Name.LocalName.StartsWith("Imp", StringComparison.Ordinal)).Select(e => e.Value)
            .Should().Equal("0.30", "0.00", "0.30", "0.00", "0.00", "0.00");
        detail.Elements().Single(e => e.Name.LocalName == "MonCotiz").Value.Should().Be("1095.5");
    }
}

internal static class WsfeVouchers
{
    internal static WsfeVoucher FacturaB() => new()
    {
        SalesPoint = 1,
        VoucherType = 6,
        Concept = 1,
        DocumentType = 80,
        DocumentNumber = 30717329654,
        VoucherNumber = 26506,
        VoucherDate = new DateOnly(2026, 5, 1),
        TotalAmount = 12100,
        NonTaxableAmount = 0,
        NetAmount = 10000,
        ExemptAmount = 0,
        TaxAmount = 0,
        VatAmount = 2100,
        CurrencyId = "PES",
        ExchangeRate = 1m,
        ReceiverVatConditionId = 5,
        VatRates = [new WsfeVatRate(5, 10000, 2100)],
    };
}
