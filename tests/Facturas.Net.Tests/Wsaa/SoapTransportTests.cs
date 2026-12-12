using System.Xml.Linq;
using AwesomeAssertions;
using Facturas.Net.Internal;
using Facturas.Net.Tests.Support;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Facturas.Net.Tests.Wsaa;

public class SoapTransportTests
{
    private const string WsaaNamespace = "http://wsaa.view.sua.dvadac.desein.afip.gov";
    private static readonly Uri _url = new("https://wsaahomo.afip.gov.ar/ws/services/LoginCms");

    private static XElement LoginCms(string cms = "BASE64CMS") =>
        new(XName.Get("loginCms", WsaaNamespace), new XElement(XName.Get("in0", WsaaNamespace), cms));

    private static SoapTransport Create(FakeHttpHandler handler, TimeSpan? timeout = null, ILogger? logger = null) =>
        new(new FakeHttpClientFactory(handler), timeout ?? TimeSpan.FromSeconds(30), logger ?? NullLogger.Instance);

    [Fact]
    public async Task PostAsync_BuildsExactEnvelopeAndHeaders()
    {
        var handler = FakeHttpHandler.Returning(Fixtures.Read("Wsaa/login-cms.response.xml"));

        await Create(handler).PostAsync(_url, ArcaService.Wsaa, LoginCms(), TestContext.Current.CancellationToken);

        var request = handler.Requests.Should().ContainSingle().Subject;
        request.Method.Should().Be(HttpMethod.Post);
        request.Uri.Should().Be(_url);
        request.Body.Should().Be(
            "<?xml version=\"1.0\" encoding=\"utf-8\"?><soap:Envelope xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\" xmlns:xsd=\"http://www.w3.org/2001/XMLSchema\" xmlns:soap=\"http://schemas.xmlsoap.org/soap/envelope/\"><soap:Body><loginCms xmlns=\"http://wsaa.view.sua.dvadac.desein.afip.gov\"><in0>BASE64CMS</in0></loginCms></soap:Body></soap:Envelope>");
        request.ContentHeaders["Content-Type"].Should().Be("text/xml; charset=\"utf-8\"");
        request.Headers["SOAPAction"].Should().Be("\"\"");
        request.Headers["Accept"].Should().Be("text/xml, application/soap+xml");
    }

    [Fact]
    public async Task PostAsync_Success_ReturnsSingleBodyEntry()
    {
        var handler = FakeHttpHandler.Returning(Fixtures.Read("Wsaa/login-cms.response.xml"));

        var entry = await Create(handler).PostAsync(_url, ArcaService.Wsaa, LoginCms(), TestContext.Current.CancellationToken);

        entry.Name.LocalName.Should().Be("loginCmsResponse");
    }

    [Fact]
    public async Task PostAsync_NonSuccessWithFault_ThrowsSoapFaultWithoutDetail()
    {
        var handler = FakeHttpHandler.Returning(Fixtures.Read("Wsaa/login-cms-fault-with-detail.response.xml"), status: 500);

        var act = () => Create(handler).PostAsync(_url, ArcaService.Wsaa, LoginCms(), TestContext.Current.CancellationToken);

        var fault = (await act.Should().ThrowAsync<ArcaSoapFaultException>()).Which;
        fault.FaultCode.Should().Be("soap:Server");
        fault.Message.Should().Be("Rejected");
        fault.ToString().Should().NotContain("token-value").And.NotContain("sign-value");
    }

    [Fact]
    public async Task PostAsync_NonSuccessWithoutXml_ThrowsTransportWithRedactedDiagnostics()
    {
        var handler = FakeHttpHandler.Returning("Bad Gateway", status: 502, contentType: "text/plain");

        var act = () => Create(handler).PostAsync(_url, ArcaService.Wsaa, LoginCms(), TestContext.Current.CancellationToken);

        var error = (await act.Should().ThrowAsync<ArcaTransportException>()).Which;
        error.Message.Should().Be("ARCA HTTP request failed with status 502");
        error.StatusCode.Should().Be(502);
        error.ContentType.Should().StartWith("text/plain");
        error.ResponseBodyLength.Should().Be("Bad Gateway".Length);
        error.ResponseBodyPreview.Should().Be("Bad Gateway");
    }

    [Fact]
    public async Task PostAsync_NonSuccessWithXmlLookingBody_IsParsedEvenWithoutXmlContentType()
    {
        var handler = FakeHttpHandler.Returning(Fixtures.Read("Wsaa/login-cms-already-authenticated.response.xml"), status: 500, contentType: "text/plain");

        var act = () => Create(handler).PostAsync(_url, ArcaService.Wsaa, LoginCms(), TestContext.Current.CancellationToken);

        (await act.Should().ThrowAsync<ArcaSoapFaultException>()).Which.FaultCode.Should().Be("ns1:coe.alreadyAuthenticated");
    }

    [Fact]
    public async Task PostAsync_InvalidXml_ThrowsInvalidResponse()
    {
        var handler = FakeHttpHandler.Returning("<not-closed>");

        var act = () => Create(handler).PostAsync(_url, ArcaService.Wsaa, LoginCms(), TestContext.Current.CancellationToken);

        (await act.Should().ThrowAsync<ArcaInvalidSoapResponseException>())
            .Which.Message.Should().Be("Invalid SOAP response: XML parse failed");
    }

    [Fact]
    public async Task PostAsync_DtdIsRejected()
    {
        var handler = FakeHttpHandler.Returning("<!DOCTYPE x [<!ENTITY e \"boom\">]><x>&e;</x>");

        var act = () => Create(handler).PostAsync(_url, ArcaService.Wsaa, LoginCms(), TestContext.Current.CancellationToken);

        (await act.Should().ThrowAsync<ArcaInvalidSoapResponseException>())
            .Which.Message.Should().Be("Invalid SOAP response: XML parse failed");
    }

    [Fact]
    public async Task PostAsync_MissingBody_ThrowsInvalidResponse()
    {
        var handler = FakeHttpHandler.Returning("<soap:Envelope xmlns:soap=\"http://schemas.xmlsoap.org/soap/envelope/\"><soap:Header/></soap:Envelope>");

        var act = () => Create(handler).PostAsync(_url, ArcaService.Wsaa, LoginCms(), TestContext.Current.CancellationToken);

        (await act.Should().ThrowAsync<ArcaInvalidSoapResponseException>())
            .Which.Message.Should().Be("Invalid SOAP response: missing body");
    }

    [Fact]
    public async Task PostAsync_TwoBodyEntries_ThrowsInvalidResponse()
    {
        var handler = FakeHttpHandler.Returning("<s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\"><s:Body><a/><b/></s:Body></s:Envelope>");

        var act = () => Create(handler).PostAsync(_url, ArcaService.Wsaa, LoginCms(), TestContext.Current.CancellationToken);

        (await act.Should().ThrowAsync<ArcaInvalidSoapResponseException>())
            .Which.Message.Should().Be("Invalid SOAP response: expected a single body entry, got 2");
    }

    [Fact]
    public async Task PostAsync_Timeout_ThrowsTransport()
    {
        var handler = new FakeHttpHandler(async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return FakeHttpHandler.Response("");
        });

        var act = () => Create(handler, TimeSpan.FromMilliseconds(50))
            .PostAsync(_url, ArcaService.Wsaa, LoginCms(), TestContext.Current.CancellationToken);

        (await act.Should().ThrowAsync<ArcaTransportException>())
            .Which.Message.Should().Be("ARCA HTTP request timed out after 50ms");
    }

    [Fact]
    public async Task PostAsync_CallerCancelledBeforeSending_ThrowsOperationCanceledWithoutSending()
    {
        var handler = FakeHttpHandler.Returning("");
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var act = () => Create(handler).PostAsync(_url, ArcaService.Wsaa, LoginCms(), cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        handler.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task PostAsync_CallerCancelledInFlight_ThrowsOperationCanceled()
    {
        using var cts = new CancellationTokenSource();
        var handler = new FakeHttpHandler(async (_, ct) =>
        {
            await cts.CancelAsync();
            await Task.Delay(Timeout.Infinite, ct);
            return FakeHttpHandler.Response("");
        });

        var act = () => Create(handler).PostAsync(_url, ArcaService.Wsaa, LoginCms(), cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task PostAsync_NetworkFailure_ThrowsTransportWithInner()
    {
        var handler = new FakeHttpHandler((_, _) => throw new HttpRequestException("boom"));

        var act = () => Create(handler).PostAsync(_url, ArcaService.Wsaa, LoginCms(), TestContext.Current.CancellationToken);

        var error = (await act.Should().ThrowAsync<ArcaTransportException>()).Which;
        error.Message.Should().Be("ARCA HTTP request failed");
        error.InnerException.Should().BeOfType<HttpRequestException>();
    }

    [Theory]
    [InlineData(HttpRequestError.NameResolutionError, false)]
    [InlineData(HttpRequestError.ConnectionError, false)]
    [InlineData(HttpRequestError.SecureConnectionError, false)]
    [InlineData(HttpRequestError.ResponseEnded, true)]
    [InlineData(HttpRequestError.InvalidResponse, true)]
    [InlineData(HttpRequestError.Unknown, true)]
    public async Task PostAsync_NetworkFailure_ClassifiesWhetherRequestMayHaveBeenSent(HttpRequestError reason, bool mayHaveBeenSent)
    {
        var handler = new FakeHttpHandler((_, _) => throw new HttpRequestException(reason, "boom"));

        var act = () => Create(handler).PostAsync(_url, ArcaService.Wsaa, LoginCms(), TestContext.Current.CancellationToken);

        (await act.Should().ThrowAsync<ArcaTransportException>()).Which.RequestMayHaveBeenSent.Should().Be(mayHaveBeenSent);
    }

    [Fact]
    public async Task PostAsync_ConnectionClosedWhileReadingBody_MayHaveBeenSent()
    {
        var handler = new FakeHttpHandler((_, _) => throw new IOException("closed"));

        var act = () => Create(handler).PostAsync(_url, ArcaService.Wsaa, LoginCms(), TestContext.Current.CancellationToken);

        (await act.Should().ThrowAsync<ArcaTransportException>()).Which.RequestMayHaveBeenSent.Should().BeTrue();
    }

    [Fact]
    public async Task PostAsync_TimeoutAndHttpErrorWithoutXml_MayHaveBeenSent()
    {
        var slow = new FakeHttpHandler(async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return FakeHttpHandler.Response("");
        });
        var timeout = () => Create(slow, TimeSpan.FromMilliseconds(50)).PostAsync(_url, ArcaService.Wsaa, LoginCms(), TestContext.Current.CancellationToken);
        (await timeout.Should().ThrowAsync<ArcaTransportException>()).Which.RequestMayHaveBeenSent.Should().BeTrue();

        var bad = FakeHttpHandler.Returning("Bad Gateway", status: 502, contentType: "text/plain");
        var http = () => Create(bad).PostAsync(_url, ArcaService.Wsaa, LoginCms(), TestContext.Current.CancellationToken);
        (await http.Should().ThrowAsync<ArcaTransportException>()).Which.RequestMayHaveBeenSent.Should().BeTrue();
    }

    [Fact]
    public async Task PostAsync_Logs_SendDebugAndFaultErrorWithoutSecrets()
    {
        var logger = new ListLogger();
        var handler = FakeHttpHandler.Returning(Fixtures.Read("Wsaa/login-cms-fault-with-detail.response.xml"), status: 500);

        var act = () => Create(handler, logger: logger).PostAsync(_url, ArcaService.Wsaa, LoginCms("SECRETCMS"), TestContext.Current.CancellationToken);
        await act.Should().ThrowAsync<ArcaSoapFaultException>();

        logger.Entries.Should().Contain(e => e.Level == LogLevel.Debug && e.Message.Contains("Sending ARCA SOAP request"));
        logger.Entries.Should().Contain(e => e.Level == LogLevel.Error && e.Message.Contains("ARCA SOAP fault response"));
        logger.Entries.Should().NotContain(e => e.Message.Contains("token-value") || e.Message.Contains("sign-value") || e.Message.Contains("SECRETCMS"));
    }
}
