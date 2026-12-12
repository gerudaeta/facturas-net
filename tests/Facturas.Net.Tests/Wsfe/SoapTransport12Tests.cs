using System.Xml.Linq;
using AwesomeAssertions;
using Facturas.Net.Internal;
using Facturas.Net.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace Facturas.Net.Tests.Wsfe;

public class SoapTransport12Tests
{
    private const string WsfeNamespace = "http://ar.gov.afip.dif.FEV1/";
    private static readonly Uri _url = new("https://servicios1.afip.gov.ar/wsfev1/service.asmx");

    private static XElement Operation() => new(XName.Get("FEParamGetPtosVenta", WsfeNamespace));

    private static SoapTransport Create(FakeHttpHandler handler) =>
        new(new FakeHttpClientFactory(handler), TimeSpan.FromSeconds(30), NullLogger.Instance);

    [Fact]
    public async Task PostAsync_Wsfe_BuildsSoap12EnvelopeAndHeaders()
    {
        var handler = FakeHttpHandler.Returning(Fixtures.Read("Wsfe/fe-param-get-ptos-venta.response.xml"));

        await Create(handler).PostAsync(_url, ArcaService.Wsfe, Operation(), TestContext.Current.CancellationToken);

        var request = handler.Requests.Should().ContainSingle().Subject;
        request.Body.Should().Be(
            "<?xml version=\"1.0\" encoding=\"utf-8\"?><soap12:Envelope xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\" xmlns:xsd=\"http://www.w3.org/2001/XMLSchema\" xmlns:soap12=\"http://www.w3.org/2003/05/soap-envelope\"><soap12:Body><FEParamGetPtosVenta xmlns=\"http://ar.gov.afip.dif.FEV1/\" /></soap12:Body></soap12:Envelope>");
        request.ContentHeaders["Content-Type"].Should().Be(
            "application/soap+xml; charset=utf-8; action=\"http://ar.gov.afip.dif.FEV1/FEParamGetPtosVenta\"");
        request.Headers.Should().NotContainKey("SOAPAction");
        request.Headers["Accept"].Should().Be("text/xml, application/soap+xml");
    }

    [Fact]
    public async Task PostAsync_Wsfe_ReturnsSingleBodyEntry()
    {
        var handler = FakeHttpHandler.Returning(Fixtures.Read("Wsfe/fe-param-get-ptos-venta.response.xml"));

        var entry = await Create(handler).PostAsync(_url, ArcaService.Wsfe, Operation(), TestContext.Current.CancellationToken);

        entry.Name.LocalName.Should().Be("FEParamGetPtosVentaResponse");
    }

    [Fact]
    public async Task PostAsync_Soap12Fault_ReadsCodeValueAndReasonText()
    {
        var handler = FakeHttpHandler.Returning(Fixtures.Read("Wsfe/soap-fault-1.2.response.xml"), status: 500, contentType: "application/soap+xml");

        var act = () => Create(handler).PostAsync(_url, ArcaService.Wsfe, Operation(), TestContext.Current.CancellationToken);

        var fault = (await act.Should().ThrowAsync<ArcaSoapFaultException>()).Which;
        fault.FaultCode.Should().Be("soap12:Sender");
        fault.Message.Should().Be("Bad request");
    }

    [Fact]
    public async Task PostAsync_Soap11FaultOnWsfe_StillParsedWithoutDetail()
    {
        var handler = FakeHttpHandler.Returning(Fixtures.Read("Wsfe/soap-fault-1.1-with-token-detail.response.xml"), status: 500);

        var act = () => Create(handler).PostAsync(_url, ArcaService.Wsfe, Operation(), TestContext.Current.CancellationToken);

        var fault = (await act.Should().ThrowAsync<ArcaSoapFaultException>()).Which;
        fault.FaultCode.Should().Be("soap:Server");
        fault.ToString().Should().NotContain("token-value").And.NotContain("sign-value");
    }

    [Fact]
    public async Task PostAsync_HtmlBody_ThrowsInvalidResponseWithRedactedPreview()
    {
        var handler = FakeHttpHandler.Returning(Fixtures.Read("Wsfe/invalid-body-html.response.txt"), contentType: "text/html");

        var act = () => Create(handler).PostAsync(_url, ArcaService.Wsfe, Operation(), TestContext.Current.CancellationToken);

        var error = (await act.Should().ThrowAsync<ArcaInvalidSoapResponseException>()).Which;
        error.ResponseBodyPreview.Should().Contain("<Token>[REDACTED]</Token>").And.Contain("<Sign>[REDACTED]</Sign>");
        error.ResponseBodyPreview.Should().NotContain("secret-token").And.NotContain("secret-sign");
    }

    [Fact]
    public void ServiceProfiles_DescribeWsaaAndWsfe()
    {
        var wsaa = ArcaServiceProfiles.Get(ArcaService.Wsaa);
        wsaa.Version.Should().Be(SoapVersion.Soap11);
        wsaa.Namespace.Should().Be("http://wsaa.view.sua.dvadac.desein.afip.gov");

        var wsfe = ArcaServiceProfiles.Get(ArcaService.Wsfe);
        wsfe.Version.Should().Be(SoapVersion.Soap12);
        wsfe.Namespace.Should().Be(WsfeNamespace);
        wsfe.ActionBase.Should().Be(WsfeNamespace);
    }
}
