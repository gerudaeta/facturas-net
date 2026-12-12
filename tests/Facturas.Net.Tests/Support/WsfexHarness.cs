using System.Xml.Linq;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Facturas.Net.Tests.Support;

/// <summary>Arma un <see cref="WsfexClient"/> real sobre un handler fake: WSAA responde con el ticket de prueba y WSFEX con lo que decida el test.</summary>
internal sealed class WsfexHarness
{
    internal const string Namespace = "http://ar.gov.afip.dif.fexv1/";
    internal const string OkError = "<FEXErr><ErrCode>0</ErrCode><ErrMsg>OK</ErrMsg></FEXErr>";
    private const string Soap11Namespace = "http://schemas.xmlsoap.org/soap/envelope/";
    private static readonly Lazy<TestCertificate> _certificate = new(() => new TestCertificate());
    private readonly Queue<Func<HttpResponseMessage>> _responses = new();
    private readonly FakeHttpHandler _handler;

    public WsfexHarness()
    {
        _handler = new FakeHttpHandler((request, _) => Task.FromResult(Respond(request)));
        Options = new ArcaOptions
        {
            TaxId = "20123456786",
            Environment = ArcaEnvironment.Test,
            CertificatePem = _certificate.Value.CertificatePem,
            PrivateKeyPem = _certificate.Value.PrivateKeyPem,
        };
        var http = new FakeHttpClientFactory(_handler);
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 3, 4, 12, 0, 0, TimeSpan.Zero));
        Wsaa = new WsaaClient(http, Options, new InMemoryTokenCache(), time, NullLogger<WsaaClient>.Instance);
        Client = new WsfexClient(http, Options, Wsaa, time, NullLogger<WsfexClient>.Instance);
    }

    public ArcaOptions Options { get; }

    public WsaaClient Wsaa { get; }

    public WsfexClient Client { get; }

    public int LoginCount => _handler.Requests.Count(r => IsWsaa(r.Uri!));

    /// <summary>Requests enviados a WSFEX, en orden.</summary>
    public IReadOnlyList<CapturedRequest> WsfexRequests => [.. _handler.Requests.Where(r => !IsWsaa(r.Uri!))];

    /// <summary>Encola la respuesta de una operación: <paramref name="resultXml"/> es el contenido de <c>{op}Result</c>; sus hijos heredan el namespace del servicio.</summary>
    public WsfexHarness EnqueueResult(string operation, string resultXml) =>
        Enqueue(() => FakeHttpHandler.Response(
            $"<soap:Envelope xmlns:soap=\"{Soap11Namespace}\"><soap:Body><{operation}Response xmlns=\"{Namespace}\"><{operation}Result>{resultXml}</{operation}Result></{operation}Response></soap:Body></soap:Envelope>",
            200,
            "text/xml"));

    /// <summary>Encola una respuesta sin errores: <paramref name="resultXml"/> seguido de <c>FEXErr</c> con código 0.</summary>
    public WsfexHarness EnqueueOk(string operation, string resultXml) => EnqueueResult(operation, resultXml + OkError);

    /// <summary>Encola una respuesta con un error de ARCA (<c>FEXErr</c>) y sin resultado.</summary>
    public WsfexHarness EnqueueError(string operation, string code, string message, string errMsgElement = "ErrMsg") =>
        EnqueueResult(operation, $"<FEXErr><ErrCode>{code}</ErrCode><{errMsgElement}>{message}</{errMsgElement}></FEXErr>");

    public WsfexHarness Enqueue(Func<HttpResponseMessage> response)
    {
        _responses.Enqueue(response);
        return this;
    }

    /// <summary>Request completo (<c>Envelope</c>) número <paramref name="index"/> a WSFEX.</summary>
    public XElement Envelope(int index = 0) => XDocument.Parse(WsfexRequests[index].Body).Root!;

    /// <summary>Elemento de la operación dentro del <c>Body</c> del request número <paramref name="index"/>.</summary>
    public XElement Operation(int index = 0) => Envelope(index).Elements().Single().Elements().Single();

    private static bool IsWsaa(Uri uri) => uri.Host.Contains("wsaa", StringComparison.Ordinal);

    private HttpResponseMessage Respond(HttpRequestMessage request) =>
        IsWsaa(request.RequestUri!) ? FakeHttpHandler.Response(Fixtures.Read("Wsaa/login-cms.response.xml")) : _responses.Dequeue()();
}
