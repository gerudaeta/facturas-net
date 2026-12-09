using System.Globalization;
using System.Xml.Linq;

namespace Facturas.Net.Tests.Support;

/// <summary>
/// ARCA simulado (WSAA + WSFE) sobre un <see cref="HttpMessageHandler"/>: lleva el último número autorizado por numeración y los comprobantes
/// autorizados, y rechaza con 10016 un número que no es el siguiente. Cada test puede interceptar una operación una sola vez con <see cref="Once"/>
/// (para perder la respuesta, caer por transporte, retener la llamada, etc.); si el hook devuelve <see langword="null"/> corre el comportamiento normal.
/// </summary>
internal sealed class FakeArca : HttpMessageHandler
{
    internal const string Authorize = "FECAESolicitar";
    internal const string LastAuthorized = "FECompUltimoAutorizado";
    internal const string Query = "FECompConsultar";
    internal const string Cae = "74123456789012";
    internal const string CaeExpiry = "20260314";

    private static readonly XNamespace _ns = WsfeHarness.Namespace;
    private static readonly XNamespace _soap = "http://www.w3.org/2003/05/soap-envelope";
    private static readonly Lazy<TestCertificate> _certificate = new(() => new TestCertificate());

    private readonly object _gate = new();
    private readonly List<(string Operation, XElement Body)> _calls = [];
    private readonly Dictionary<string, Queue<Func<XElement, Task<HttpResponseMessage?>>>> _once = [];
    private readonly Dictionary<(int SalesPoint, int Type), long> _last = [];
    private readonly Dictionary<(int SalesPoint, int Type, long Number), XElement> _vouchers = [];
    private readonly HashSet<string> _forbidden = [];
    private readonly List<string> _violations = [];
    private int _logins;

    internal static TestCertificate Certificate => _certificate.Value;

    public int LoginCount => Volatile.Read(ref _logins);

    /// <summary>Cantidad de llamadas a WSFE de la operación indicada.</summary>
    public int CallCount(string operation)
    {
        lock (_gate)
        {
            return _calls.Count(c => c.Operation == operation);
        }
    }

    /// <summary>Cantidad total de llamadas a WSFE.</summary>
    public int TotalCalls
    {
        get
        {
            lock (_gate)
            {
                return _calls.Count;
            }
        }
    }

    /// <summary>Elementos de operación de las llamadas a WSFE de la operación indicada, en orden.</summary>
    public IReadOnlyList<XElement> Calls(string operation)
    {
        lock (_gate)
        {
            return [.. _calls.Where(c => c.Operation == operation).Select(c => c.Body)];
        }
    }

    /// <summary>
    /// Prohíbe una operación: si se la llama, <see cref="VerifyForbidden"/> falla. Las excepciones del handler las absorbe el SDK (una falla de
    /// transporte es un resultado indeterminado), así que la violación se registra y se verifica al final del test.
    /// </summary>
    public void Forbid(string operation)
    {
        lock (_gate)
        {
            _forbidden.Add(operation);
        }
    }

    /// <summary>Falla si se llamó a una operación prohibida con <see cref="Forbid"/>.</summary>
    public void VerifyForbidden()
    {
        lock (_gate)
        {
            if (_violations.Count > 0)
            {
                throw new InvalidOperationException($"Forbidden ARCA operation called: {string.Join(", ", _violations)}.");
            }
        }
    }

    /// <summary>Fija el último número autorizado de una numeración.</summary>
    public void SetLast(int salesPoint, int voucherType, long number)
    {
        lock (_gate)
        {
            _last[(salesPoint, voucherType)] = number;
        }
    }

    /// <summary>Comprobante autorizado en esas coordenadas, o <see langword="null"/>.</summary>
    public XElement? Voucher(int salesPoint, int voucherType, long number)
    {
        lock (_gate)
        {
            return _vouchers.GetValueOrDefault((salesPoint, voucherType, number));
        }
    }

    /// <summary>Intercepta la próxima llamada de <paramref name="operation"/>; el hook recibe el elemento de operación del request.</summary>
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

    /// <summary>Intercepta la próxima llamada con una respuesta fija.</summary>
    public void Once(string operation, HttpResponseMessage response) => Once(operation, _ => Task.FromResult<HttpResponseMessage?>(response));

    /// <summary>Intercepta la próxima llamada con una falla de transporte (la respuesta se perdió).</summary>
    public void OnceFail(string operation) =>
        Once(operation, _ => throw new HttpRequestException("connection reset", null, System.Net.HttpStatusCode.ServiceUnavailable));

    /// <summary>Intercepta la próxima llamada con un timeout del cliente HTTP.</summary>
    public void OnceTimeout(string operation) => Once(operation, _ => throw new TaskCanceledException("timeout"));

    /// <summary>El comprobante queda autorizado en ARCA y la respuesta se pierde.</summary>
    public void OnceLoseResponse() =>
        Once(Authorize, body =>
        {
            Commit(body);
            throw new HttpRequestException("response lost", null, System.Net.HttpStatusCode.BadGateway);
        });

    /// <summary>CAE que devuelven las próximas autorizaciones en lugar de <see cref="Cae"/>; sirve para probar un CAE que el QR no puede codificar.</summary>
    public string? CaeOverride { get; set; }

    /// <summary>La próxima autorización responde un rechazo con el código indicado, sin autorizar nada.</summary>
    public void OnceReject(int code) => Once(Authorize, Reject(code));

    /// <summary>La próxima lectura del último autorizado devuelve ese número, aunque haya otros más nuevos (lectura vieja).</summary>
    public void OnceStaleLast(long number) => Once(LastAuthorized, Soap(LastAuthorizedResponse(number)));

    /// <summary>Autoriza el comprobante del request (registra el voucher y avanza el último número) y devuelve la respuesta de aprobación.</summary>
    public HttpResponseMessage Commit(XElement operation)
    {
        var (salesPoint, voucherType, detail) = Parse(operation);
        var number = long.Parse(detail.Element(_ns + "CbteDesde")!.Value, CultureInfo.InvariantCulture);
        var cae = CaeOverride ?? Cae;
        var result = new XElement(_ns + "ResultGet", detail.Elements());
        result.Add(new XElement(_ns + "PtoVta", salesPoint), new XElement(_ns + "CbteTipo", voucherType));
        result.Add(new XElement(_ns + "Resultado", "A"), new XElement(_ns + "CodAutorizacion", cae), new XElement(_ns + "FchVto", CaeExpiry));
        lock (_gate)
        {
            _vouchers[(salesPoint, voucherType, number)] = result;
            _last[(salesPoint, voucherType)] = Math.Max(_last.GetValueOrDefault((salesPoint, voucherType)), number);
        }

        return Soap(
            new XElement(
                _ns + "FECAESolicitarResponse",
                new XElement(
                    _ns + "FECAESolicitarResult",
                    new XElement(_ns + "FeCabResp", new XElement(_ns + "Resultado", "A")),
                    new XElement(
                        _ns + "FeDetResp",
                        new XElement(
                            _ns + "FECAEDetResponse",
                            new XElement(_ns + "Resultado", "A"),
                            new XElement(_ns + "CAE", cae),
                            new XElement(_ns + "CAEFchVto", CaeExpiry),
                            new XElement(_ns + "CbteDesde", number),
                            new XElement(_ns + "CbteHasta", number))))));
    }

    /// <summary>Rechazo de detalle con una observación.</summary>
    public static HttpResponseMessage Reject(int code) =>
        Soap(
            new XElement(
                _ns + "FECAESolicitarResponse",
                new XElement(
                    _ns + "FECAESolicitarResult",
                    new XElement(_ns + "FeCabResp", new XElement(_ns + "Resultado", "R")),
                    new XElement(
                        _ns + "FeDetResp",
                        new XElement(
                            _ns + "FECAEDetResponse",
                            new XElement(_ns + "Resultado", "R"),
                            new XElement(_ns + "Observaciones", new XElement(_ns + "Obs", new XElement(_ns + "Code", code), new XElement(_ns + "Msg", "rechazado"))))))));

    /// <summary>Respuesta de <c>FECAESolicitar</c> con un error global (por ejemplo, 600 = token inválido).</summary>
    public static HttpResponseMessage GlobalError(int code, string message) =>
        Soap(
            new XElement(
                _ns + "FECAESolicitarResponse",
                new XElement(
                    _ns + "FECAESolicitarResult",
                    new XElement(_ns + "Errors", new XElement(_ns + "Err", new XElement(_ns + "Code", code), new XElement(_ns + "Msg", message))))));

    /// <summary>Respuesta de <c>FECompConsultar</c> de un número sin comprobante (error 602).</summary>
    public static HttpResponseMessage Absent() =>
        Soap(
            new XElement(
                _ns + "FECompConsultarResponse",
                new XElement(
                    _ns + "FECompConsultarResult",
                    new XElement(_ns + "Errors", new XElement(_ns + "Err", new XElement(_ns + "Code", 602), new XElement(_ns + "Msg", "No existen datos"))))));

    /// <summary>Respuesta de <c>FECompConsultar</c> con el comprobante dado.</summary>
    public static HttpResponseMessage Found(XElement resultGet) =>
        Soap(new XElement(_ns + "FECompConsultarResponse", new XElement(_ns + "FECompConsultarResult", resultGet)));

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.RequestUri!.Host.Contains("wsaa", StringComparison.Ordinal))
        {
            Interlocked.Increment(ref _logins);
            return Raw(Fixtures.Read("Wsaa/login-cms.response.xml"), "text/xml");
        }

        var action = request.Content!.Headers.ContentType!.Parameters.Single(p => p.Name == "action").Value!.Trim('"');
        var operation = action[WsfeHarness.Namespace.Length..];
        var xml = await request.Content.ReadAsStringAsync(cancellationToken);
        var body = XDocument.Parse(xml).Root!.Elements().Single().Elements().Single();
        Func<XElement, Task<HttpResponseMessage?>>? hook = null;
        lock (_gate)
        {
            _calls.Add((operation, body));
            if (_forbidden.Contains(operation))
            {
                _violations.Add(operation);
            }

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

    private static (int SalesPoint, int VoucherType, XElement Detail) Parse(XElement operation)
    {
        var header = operation.Descendants(_ns + "FeCabReq").Single();
        return (
            int.Parse(header.Element(_ns + "PtoVta")!.Value, CultureInfo.InvariantCulture),
            int.Parse(header.Element(_ns + "CbteTipo")!.Value, CultureInfo.InvariantCulture),
            operation.Descendants(_ns + "FECAEDetRequest").Single());
    }

    private HttpResponseMessage Process(XElement operation)
    {
        var (salesPoint, voucherType, detail) = Parse(operation);
        var number = long.Parse(detail.Element(_ns + "CbteDesde")!.Value, CultureInfo.InvariantCulture);
        long last;
        lock (_gate)
        {
            last = _last.GetValueOrDefault((salesPoint, voucherType));
        }

        return number == last + 1 ? Commit(operation) : Reject(10016);
    }

    private HttpResponseMessage LastAuthorizedFor(XElement operation)
    {
        var salesPoint = int.Parse(operation.Element(_ns + "PtoVta")!.Value, CultureInfo.InvariantCulture);
        var voucherType = int.Parse(operation.Element(_ns + "CbteTipo")!.Value, CultureInfo.InvariantCulture);
        lock (_gate)
        {
            return Soap(LastAuthorizedResponse(_last.GetValueOrDefault((salesPoint, voucherType))));
        }
    }

    private HttpResponseMessage QueryFor(XElement operation)
    {
        var query = operation.Element(_ns + "FeCompConsReq")!;
        var key = (
            int.Parse(query.Element(_ns + "PtoVta")!.Value, CultureInfo.InvariantCulture),
            int.Parse(query.Element(_ns + "CbteTipo")!.Value, CultureInfo.InvariantCulture),
            long.Parse(query.Element(_ns + "CbteNro")!.Value, CultureInfo.InvariantCulture));
        XElement? found;
        lock (_gate)
        {
            found = _vouchers.GetValueOrDefault(key);
        }

        return found is not null ? Found(found) : Absent();
    }

    private static XElement LastAuthorizedResponse(long number) =>
        new(_ns + "FECompUltimoAutorizadoResponse", new XElement(_ns + "FECompUltimoAutorizadoResult", new XElement(_ns + "CbteNro", number)));

    private static HttpResponseMessage Soap(XElement payload) =>
        Raw(
            new XDocument(new XElement(_soap + "Envelope", new XElement(_soap + "Body", payload))).ToString(SaveOptions.DisableFormatting),
            "application/soap+xml");

    private static HttpResponseMessage Raw(string body, string contentType) => FakeHttpHandler.Response(body, 200, contentType);
}
