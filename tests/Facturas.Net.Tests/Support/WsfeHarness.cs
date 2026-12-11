using System.Text.Json;
using System.Xml.Linq;
using Facturas.Net.Tests.Support;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace Facturas.Net.Tests.Support;

/// <summary>Arma un <see cref="WsfeClient"/> real sobre un handler fake: responde WSAA con el ticket de prueba y WSFE con lo que decida el test.</summary>
internal sealed class WsfeHarness
{
    internal const string Namespace = "http://ar.gov.afip.dif.FEV1/";
    private static readonly Lazy<TestCertificate> _certificate = new(() => new TestCertificate());
    private static readonly XNamespace _soap12 = "http://www.w3.org/2003/05/soap-envelope";
    private readonly Queue<Func<string, HttpResponseMessage>> _responses = new();
    private readonly FakeHttpHandler _handler;

    public WsfeHarness(ArcaEnvironment environment = ArcaEnvironment.Test)
    {
        _handler = new FakeHttpHandler((request, _) => Task.FromResult(Respond(request)));
        Options = new ArcaOptions
        {
            TaxId = "20304050607",
            Environment = environment,
            CertificatePem = _certificate.Value.CertificatePem,
            PrivateKeyPem = _certificate.Value.PrivateKeyPem,
        };
        HttpFactory = new FakeHttpClientFactory(_handler);
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 3, 4, 12, 0, 0, TimeSpan.Zero));
        Wsaa = new WsaaClient(HttpFactory, Options, new InMemoryTokenCache(), time, new TypedLogger<WsaaClient>());
        Client = new WsfeClient(HttpFactory, Options, Wsaa, time, new TypedLogger<WsfeClient>());
    }

    public FakeHttpClientFactory HttpFactory { get; }

    public ArcaOptions Options { get; }

    public WsaaClient Wsaa { get; }

    public WsfeClient Client { get; }

    public int LoginCount => _handler.Requests.Count(r => r.Uri!.Host.Contains("wsaa", StringComparison.Ordinal));

    /// <summary>Requests enviados a WSFE, en orden.</summary>
    public IReadOnlyList<CapturedRequest> WsfeRequests =>
        [.. _handler.Requests.Where(r => !r.Uri!.Host.Contains("wsaa", StringComparison.Ordinal))];

    /// <summary>Encola la respuesta de la próxima llamada a WSFE (recibe el nombre de la operación).</summary>
    public WsfeHarness Enqueue(Func<string, HttpResponseMessage> response)
    {
        _responses.Enqueue(response);
        return this;
    }

    public WsfeHarness EnqueueXml(string soapBody, int status = 200) =>
        Enqueue(_ => FakeHttpHandler.Response(soapBody, status, "application/soap+xml"));

    /// <summary>Encola un árbol <c>*.response.tree.json</c> convertido a la respuesta SOAP 1.2 real (todo texto, con namespace).</summary>
    public WsfeHarness EnqueueTree(string treeJson) => EnqueueXml(TreeToSoap(treeJson));

    public static string TreeToSoap(string treeJson)
    {
        using var document = JsonDocument.Parse(treeJson);
        var ns = XNamespace.Get(Namespace);
        var body = new XElement(_soap12 + "Body");
        foreach (var property in document.RootElement.EnumerateObject())
        {
            body.Add(ToElements(property.Name, property.Value, ns));
        }

        return new XDocument(new XElement(_soap12 + "Envelope", body)).ToString(SaveOptions.DisableFormatting);
    }

    /// <summary>Cuerpo SOAP del request WSFE número <paramref name="index"/>.</summary>
    public string WsfeBody(int index = 0) => WsfeRequests[index].Body;

    /// <summary>Elemento de la operación dentro del <c>Body</c> del request WSFE.</summary>
    public XElement WsfeOperation(int index = 0) =>
        XDocument.Parse(WsfeBody(index)).Root!.Elements().Single().Elements().Single();

    private static IEnumerable<XElement> ToElements(string name, JsonElement value, XNamespace ns)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Array:
                return value.EnumerateArray().SelectMany(item => ToElements(name, item, ns));
            case JsonValueKind.Object:
                return [new XElement(ns + name, value.EnumerateObject().SelectMany(p => ToElements(p.Name, p.Value, ns)))];
            case JsonValueKind.String:
                return [new XElement(ns + name, value.GetString())];
            case JsonValueKind.Null:
                return [new XElement(ns + name)];
            default:
                return [new XElement(ns + name, value.GetRawText())];
        }
    }

    private HttpResponseMessage Respond(HttpRequestMessage request)
    {
        if (request.RequestUri!.Host.Contains("wsaa", StringComparison.Ordinal))
        {
            return FakeHttpHandler.Response(Fixtures.Read("Wsaa/login-cms.response.xml"));
        }

        var action = request.Content!.Headers.ContentType!.Parameters.Single(p => p.Name == "action").Value!.Trim('"');
        var operation = action[Namespace.Length..];
        return _responses.Dequeue()(operation);
    }

    private sealed class TypedLogger<T> : ILogger<T>
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => false;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
        }
    }
}
