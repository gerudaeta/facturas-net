using System.Globalization;
using System.Xml.Linq;

namespace Facturas.Net.Tests.Support;

/// <summary>
/// ARCA simulado (WSAA + WSMTXCA, SOAP 1.1) sobre un <see cref="HttpMessageHandler"/>: lleva el último número autorizado por numeración y los comprobantes
/// autorizados (que devuelve tal como se enviaron, más el CAE), igual que el transporte del original en <c>issuance-complete.test.ts</c>.
/// Cada test puede interceptar una operación una sola vez con <see cref="Once"/>; cualquier llamada que no sea de WSAA ni de WSMTXCA se registra como violación.
/// </summary>
internal sealed class FakeMtxca : HttpMessageHandler
{
    internal const string Authorize = "autorizarComprobante";
    internal const string LastAuthorized = "consultarUltimoComprobanteAutorizado";
    internal const string Query = "consultarComprobante";
    internal const string Cae = "74123456789012";
    internal const string CaeExpiry = "2026-03-14";

    private static readonly XNamespace _ns = WsmtxcaHarness.Namespace;
    private static readonly XNamespace _soap = "http://schemas.xmlsoap.org/soap/envelope/";

    private readonly object _gate = new();
    private readonly List<(string Operation, XElement Body)> _calls = [];
    private readonly Dictionary<string, Queue<Func<XElement, Task<HttpResponseMessage?>>>> _once = [];
    private readonly Dictionary<(int SalesPoint, int Type), long> _last = [];
    private readonly Dictionary<(int SalesPoint, int Type, long Number), XElement> _vouchers = [];
    private readonly List<string> _violations = [];

    /// <summary>Operaciones de WSMTXCA llamadas, en orden.</summary>
    public IReadOnlyList<string> Operations
    {
        get
        {
            lock (_gate)
            {
                return [.. _calls.Select(c => c.Operation)];
            }
        }
    }

    public int CallCount(string operation) => Operations.Count(o => o == operation);

    public int TotalCalls => Operations.Count;

    /// <summary>Elementos de operación de las llamadas de <paramref name="operation"/>, en orden.</summary>
    public IReadOnlyList<XElement> Calls(string operation)
    {
        lock (_gate)
        {
            return [.. _calls.Where(c => c.Operation == operation).Select(c => c.Body)];
        }
    }

    /// <summary>Falla si alguna llamada no fue ni de WSAA ni de WSMTXCA.</summary>
    public void VerifyOnlyWsmtxca()
    {
        lock (_gate)
        {
            if (_violations.Count > 0)
            {
                throw new InvalidOperationException($"Unexpected non-WSMTXCA calls: {string.Join(", ", _violations)}.");
            }
        }
    }

    public void SetLast(int salesPoint, int voucherType, long number)
    {
        lock (_gate)
        {
            _last[(salesPoint, voucherType)] = number;
        }
    }

    /// <summary>El comprobante autorizado en esas coordenadas tal como lo devolvería <c>consultarComprobante</c>, o <see langword="null"/>.</summary>
    public XElement? Voucher(int salesPoint, int voucherType, long number)
    {
        lock (_gate)
        {
            return _vouchers.GetValueOrDefault((salesPoint, voucherType, number));
        }
    }

    /// <summary>Instala (o reemplaza) un comprobante, por ejemplo uno ajeno que ocupa un número.</summary>
    public void Put(int salesPoint, int voucherType, long number, XElement voucher)
    {
        lock (_gate)
        {
            _vouchers[(salesPoint, voucherType, number)] = voucher;
        }
    }

    public void Once(string operation, Func<XElement, Task<HttpResponseMessage?>> hook)
    {
        lock (_gate)
        {
            if (!_once.TryGetValue(operation, out var queue))
            {
                _once[operation] = queue = new();
            }

            queue.Enqueue(hook);
        }
    }

    public void Once(string operation, HttpResponseMessage response) => Once(operation, _ => Task.FromResult<HttpResponseMessage?>(response));

    public void OnceFail(string operation) =>
        Once(operation, _ => throw new HttpRequestException("connection reset", null, System.Net.HttpStatusCode.ServiceUnavailable));

    /// <summary>El comprobante queda autorizado en ARCA y la respuesta se pierde.</summary>
    public void OnceLoseResponse() =>
        Once(Authorize, body =>
        {
            Commit(body);
            throw new HttpRequestException("response lost", null, System.Net.HttpStatusCode.BadGateway);
        });

    /// <summary>Respuesta de rechazo (<c>R</c>) con un error.</summary>
    public static HttpResponseMessage Reject(int code = 2000, string message = "Rejected request") =>
        Soap(new XElement(_ns + "autorizarComprobanteResponse", new XElement("resultado", "R"), Errors(code, message)));

    /// <summary>Autoriza el comprobante del request y devuelve la respuesta de aprobación.</summary>
    public HttpResponseMessage Commit(XElement operation)
    {
        var request = operation.Element("comprobanteCAERequest")!;
        var salesPoint = Int(request, "numeroPuntoVenta");
        var type = Int(request, "codigoTipoComprobante");
        var number = long.Parse(request.Element("numeroComprobante")!.Value, CultureInfo.InvariantCulture);
        var stored = Stored(operation);
        lock (_gate)
        {
            _vouchers[(salesPoint, type, number)] = stored;
            _last[(salesPoint, type)] = Math.Max(_last.GetValueOrDefault((salesPoint, type)), number);
        }

        return Soap(
            new XElement(
                _ns + "autorizarComprobanteResponse",
                new XElement("resultado", "A"),
                new XElement("comprobanteResponse", new XElement("CAE", Cae), new XElement("fechaVencimientoCAE", "20260314"), new XElement("numeroComprobante", number))));
    }

    /// <summary>El comprobante autorizado que corresponde a un request de <c>autorizarComprobante</c>: lo enviado más el CAE.</summary>
    public static XElement Stored(XElement operation) =>
        new("comprobante", operation.Element("comprobanteCAERequest")!.Elements().Select(e => new XElement(e)), new XElement("codigoAutorizacion", Cae), new XElement("fechaVencimiento", CaeExpiry));

    /// <summary>Respuesta de aprobación de <c>autorizarComprobante</c> para un número, sin registrar nada.</summary>
    public static HttpResponseMessage Approved(long number) =>
        Soap(
            new XElement(
                _ns + "autorizarComprobanteResponse",
                new XElement("resultado", "A"),
                new XElement("comprobanteResponse", new XElement("CAE", Cae), new XElement("fechaVencimientoCAE", "20260314"), new XElement("numeroComprobante", number))));

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.AbsolutePath;
        if (request.RequestUri.Host.Contains("wsaa", StringComparison.Ordinal))
        {
            return FakeHttpHandler.Response(Fixtures.Read("Wsaa/login-cms.response.xml"));
        }

        if (!path.Contains("wsmtxca", StringComparison.Ordinal))
        {
            lock (_gate)
            {
                _violations.Add(request.RequestUri.ToString());
            }

            throw new InvalidOperationException($"Unexpected call to {request.RequestUri}.");
        }

        var xml = await request.Content!.ReadAsStringAsync(cancellationToken);
        var body = XDocument.Parse(xml).Root!.Elements().Single().Elements().Single();
        var operation = body.Name.LocalName[..^"Request".Length];
        Func<XElement, Task<HttpResponseMessage?>>? hook = null;
        lock (_gate)
        {
            _calls.Add((operation, body));
            if (_once.TryGetValue(operation, out var queue) && queue.Count > 0)
            {
                hook = queue.Dequeue();
            }
        }

        if (hook is not null && await hook(body) is { } intercepted)
        {
            return intercepted;
        }

        return operation switch
        {
            Authorize => Process(body),
            LastAuthorized => LastAuthorizedFor(body),
            Query => QueryFor(body),
            _ => throw new InvalidOperationException($"Unexpected operation {operation}."),
        };
    }

    private static int Int(XElement parent, string name) => int.Parse(parent.Element(name)!.Value, CultureInfo.InvariantCulture);

    private HttpResponseMessage Process(XElement operation)
    {
        var request = operation.Element("comprobanteCAERequest")!;
        var key = (Int(request, "numeroPuntoVenta"), Int(request, "codigoTipoComprobante"));
        var number = long.Parse(request.Element("numeroComprobante")!.Value, CultureInfo.InvariantCulture);
        long last;
        lock (_gate)
        {
            last = _last.GetValueOrDefault(key);
        }

        return number == last + 1 ? Commit(operation) : Reject(1010, "El numero de comprobante no es el siguiente");
    }

    private HttpResponseMessage LastAuthorizedFor(XElement operation)
    {
        var query = operation.Element("consultaUltimoComprobanteAutorizadoRequest")!;
        long last;
        lock (_gate)
        {
            last = _last.GetValueOrDefault((Int(query, "numeroPuntoVenta"), Int(query, "codigoTipoComprobante")));
        }

        return last == 0
            ? Soap(new XElement(_ns + "consultarUltimoComprobanteAutorizadoResponse", Errors(1502, "No existen comprobantes autorizados")))
            : Soap(new XElement(_ns + "consultarUltimoComprobanteAutorizadoResponse", new XElement("numeroComprobante", last)));
    }

    private HttpResponseMessage QueryFor(XElement operation)
    {
        var query = operation.Element("consultaComprobanteRequest")!;
        XElement? found;
        lock (_gate)
        {
            found = _vouchers.GetValueOrDefault((Int(query, "numeroPuntoVenta"), Int(query, "codigoTipoComprobante"), long.Parse(query.Element("numeroComprobante")!.Value, CultureInfo.InvariantCulture)));
        }

        return found is not null
            ? Soap(new XElement(_ns + "consultarComprobanteResponse", new XElement(found)))
            : Soap(new XElement(_ns + "consultarComprobanteResponse", Errors(1503, "El comprobante debe existir")));
    }

    private static XElement Errors(int code, string message) =>
        new("arrayErrores", new XElement("codigoDescripcion", new XElement("codigo", code), new XElement("descripcion", message)));

    private static HttpResponseMessage Soap(XElement payload) =>
        FakeHttpHandler.Response(new XDocument(new XElement(_soap + "Envelope", new XElement(_soap + "Body", payload))).ToString(SaveOptions.DisableFormatting), 200, "text/xml");
}
