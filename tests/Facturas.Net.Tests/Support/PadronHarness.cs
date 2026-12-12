using System.Text.Json;
using System.Xml.Linq;
using Facturas.Net.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Facturas.Net.Tests.Support;

/// <summary>Arma un <see cref="PadronClient"/> real sobre un handler fake: WSAA responde con el ticket de prueba y el padrón con lo que decida el test.</summary>
internal sealed class PadronHarness
{
    internal const string A5Namespace = "http://a5.soap.ws.server.puc.sr/";
    internal const string A13Namespace = "http://a13.soap.ws.server.puc.sr/";
    internal const string A4Namespace = "http://a4.soap.ws.server.puc.sr/";
    internal const string A10Namespace = "http://a10.soap.ws.server.puc.sr/";
    internal const string A100Namespace = "http://a100.soap.ws.server.pucParam.sr/";
    private const string Soap11Namespace = "http://schemas.xmlsoap.org/soap/envelope/";
    private static readonly Lazy<TestCertificate> _certificate = new(() => new TestCertificate());
    private static readonly XNamespace _soap = Soap11Namespace;
    private readonly Queue<Func<HttpResponseMessage>> _responses = new();
    private readonly Queue<Func<HttpResponseMessage>> _logins = new();
    private readonly FakeHttpHandler _handler;

    public PadronHarness()
    {
        _handler = new FakeHttpHandler((request, _) => Task.FromResult(Respond(request)));
        Options = new ArcaOptions
        {
            TaxId = "20304050607",
            Environment = ArcaEnvironment.Test,
            CertificatePem = _certificate.Value.CertificatePem,
            PrivateKeyPem = _certificate.Value.PrivateKeyPem,
        };
        var http = new FakeHttpClientFactory(_handler);
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 3, 4, 12, 0, 0, TimeSpan.Zero));
        Wsaa = new WsaaClient(http, Options, new InMemoryTokenCache(), time, NullLogger<WsaaClient>.Instance);
        Client = new PadronClient(http, Options, Wsaa, time, NullLogger<PadronClient>.Instance);
    }

    public ArcaOptions Options { get; }

    public WsaaClient Wsaa { get; }

    public PadronClient Client { get; }

    public int LoginCount => _handler.Requests.Count(r => IsWsaa(r.Uri!));

    /// <summary>Requests enviados al padrón (A5, A13, A4, A10 y A100), en orden.</summary>
    public IReadOnlyList<CapturedRequest> PadronRequests => [.. _handler.Requests.Where(r => !IsWsaa(r.Uri!))];

    public PadronHarness Enqueue(Func<HttpResponseMessage> response)
    {
        _responses.Enqueue(response);
        return this;
    }

    /// <summary>Encola la respuesta de un fault SOAP 1.1 (HTTP 500) del padrón.</summary>
    public PadronHarness EnqueueFault(string message, string? code = null) =>
        Enqueue(() => FaultResponse(message, code));

    /// <summary>La próxima llamada a WSAA responde con un fault SOAP 1.1.</summary>
    public PadronHarness FailNextLogin(string message, string? code = null)
    {
        _logins.Enqueue(() => FaultResponse(message, code));
        return this;
    }

    /// <summary>Encola un árbol <c>*.response.tree.json</c> como respuesta real: todo texto y los hijos sin namespace.</summary>
    public PadronHarness EnqueueTree(string operation, string ns, string treeJson) =>
        Enqueue(() => FakeHttpHandler.Response(TreeToSoap(operation, ns, treeJson), 200, "text/xml"));

    public static string TreeToSoap(string operation, string ns, string treeJson)
    {
        using var document = JsonDocument.Parse(treeJson);
        var response = new XElement(XName.Get(operation + "Response", ns));
        foreach (var property in document.RootElement.EnumerateObject())
        {
            response.Add(ToElements(property.Name, property.Value));
        }

        return new XDocument(new XElement(_soap + "Envelope", new XElement(_soap + "Body", response))).ToString(SaveOptions.DisableFormatting);
    }

    /// <summary>Elemento de la operación dentro del <c>Body</c> del request número <paramref name="index"/> al padrón.</summary>
    public XElement PadronOperation(int index = 0) =>
        XDocument.Parse(PadronRequests[index].Body).Root!.Elements().Single().Elements().Single();

    /// <summary>Convierte las claves de un árbol JSON (sin las que empiezan con <c>_</c>) en elementos XML sin namespace.</summary>
    internal static IEnumerable<XElement> ToElements(string name, JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Array:
                return value.EnumerateArray().SelectMany(item => ToElements(name, item));
            case JsonValueKind.Object:
                return [new XElement(name, value.EnumerateObject().Where(p => !p.Name.StartsWith('_')).SelectMany(p => ToElements(p.Name, p.Value)))];
            case JsonValueKind.String:
                return [new XElement(name, value.GetString())];
            case JsonValueKind.Null:
                return [new XElement(name)];
            default:
                return [new XElement(name, value.GetRawText())];
        }
    }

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
