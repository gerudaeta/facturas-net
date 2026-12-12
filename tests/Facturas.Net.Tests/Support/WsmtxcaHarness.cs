using System.Xml.Linq;
using Facturas.Net.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Facturas.Net.Tests.Support;

/// <summary>Arma un <see cref="WsmtxcaClient"/> real sobre un handler fake: WSAA responde con el ticket de prueba y WSMTXCA con lo que decida el test.</summary>
internal sealed class WsmtxcaHarness
{
    internal const string Namespace = "http://impl.service.wsmtxca.afip.gov.ar/service/";
    private const string Soap11Namespace = "http://schemas.xmlsoap.org/soap/envelope/";
    private static readonly Lazy<TestCertificate> _certificate = new(() => new TestCertificate());
    private readonly Queue<Func<HttpResponseMessage>> _responses = new();
    private readonly Queue<Func<HttpResponseMessage>> _logins = new();
    private readonly FakeHttpHandler _handler;

    public WsmtxcaHarness()
    {
        _handler = new FakeHttpHandler((request, _) => Task.FromResult(Respond(request)));
        Options = new ArcaOptions
        {
            TaxId = "20123456789",
            Environment = ArcaEnvironment.Test,
            CertificatePem = _certificate.Value.CertificatePem,
            PrivateKeyPem = _certificate.Value.PrivateKeyPem,
        };
        var http = new FakeHttpClientFactory(_handler);
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 3, 4, 12, 0, 0, TimeSpan.Zero));
        Wsaa = new WsaaClient(http, Options, new InMemoryTokenCache(), time, NullLogger<WsaaClient>.Instance);
        Client = new WsmtxcaClient(http, Options, Wsaa, time, NullLogger<WsmtxcaClient>.Instance);
    }

    public ArcaOptions Options { get; }

    public WsaaClient Wsaa { get; }

    public WsmtxcaClient Client { get; }

    public int LoginCount => _handler.Requests.Count(r => IsWsaa(r.Uri!));

    /// <summary>Requests enviados a WSMTXCA, en orden.</summary>
    public IReadOnlyList<CapturedRequest> WsmtxcaRequests => [.. _handler.Requests.Where(r => !IsWsaa(r.Uri!))];

    public WsmtxcaHarness Enqueue(Func<HttpResponseMessage> response)
    {
        _responses.Enqueue(response);
        return this;
    }

    /// <summary>Encola un <c>Body</c> literal (el elemento de la respuesta tal cual lo manda ARCA).</summary>
    public WsmtxcaHarness EnqueueBody(string bodyXml) =>
        Enqueue(() => FakeHttpHandler.Response($"<soap:Envelope xmlns:soap=\"{Soap11Namespace}\"><soap:Body>{bodyXml}</soap:Body></soap:Envelope>", 200, "text/xml"));

    /// <summary>Encola la respuesta de un fault SOAP 1.1 (HTTP 500).</summary>
    public WsmtxcaHarness EnqueueFault(string message, string? code = null) =>
        Enqueue(() => FaultResponse(message, code));

    /// <summary>La próxima llamada a WSAA responde con un fault SOAP 1.1.</summary>
    public WsmtxcaHarness FailNextLogin(string message, string? code = null)
    {
        _logins.Enqueue(() => FaultResponse(message, code));
        return this;
    }

    /// <summary>Encola un árbol <c>*.response.tree.json</c> como contenido de la respuesta: todo texto y los hijos sin namespace.</summary>
    public WsmtxcaHarness EnqueueTree(string operation, string treeJson) =>
        Enqueue(() => FakeHttpHandler.Response(TreeToSoap(operation, treeJson), 200, "text/xml"));

    public static string TreeToSoap(string operation, string treeJson)
    {
        var soap = XNamespace.Get(Soap11Namespace);
        var response = new XElement(XName.Get(operation + "Response", Namespace), TreeContent(treeJson));
        return new XDocument(new XElement(soap + "Envelope", new XElement(soap + "Body", response))).ToString(SaveOptions.DisableFormatting);
    }

    /// <summary>Los hijos del árbol como elementos sin namespace.</summary>
    public static IEnumerable<XElement> TreeContent(string treeJson)
    {
        using var document = System.Text.Json.JsonDocument.Parse(treeJson);
        return [.. document.RootElement.EnumerateObject().Where(p => !p.Name.StartsWith('_')).SelectMany(p => PadronHarness.ToElements(p.Name, p.Value))];
    }

    /// <summary>Request completo (<c>Envelope</c>) número <paramref name="index"/> a WSMTXCA.</summary>
    public XElement Envelope(int index = 0) => XDocument.Parse(WsmtxcaRequests[index].Body).Root!;

    /// <summary>Elemento de la operación (<c>tns:{op}Request</c>) dentro del <c>Body</c> del request número <paramref name="index"/>.</summary>
    public XElement Operation(int index = 0) => Envelope(index).Elements().Single().Elements().Single();

    private static bool IsWsaa(Uri uri) => uri.Host.Contains("wsaa", StringComparison.Ordinal);

    private static HttpResponseMessage FaultResponse(string message, string? code) =>
        FakeHttpHandler.Response(
            $"<soap:Envelope xmlns:soap=\"{Soap11Namespace}\"><soap:Body><soap:Fault><faultcode>{code ?? "soap:Server"}</faultcode><faultstring>{System.Security.SecurityElement.Escape(message)}</faultstring></soap:Fault></soap:Body></soap:Envelope>",
            500,
            "text/xml");

    private HttpResponseMessage Respond(HttpRequestMessage request)
    {
        if (IsWsaa(request.RequestUri!))
        {
            return _logins.Count > 0 ? _logins.Dequeue()() : FakeHttpHandler.Response(Fixtures.Read("Wsaa/login-cms.response.xml"));
        }

        return _responses.Dequeue()();
    }
}
