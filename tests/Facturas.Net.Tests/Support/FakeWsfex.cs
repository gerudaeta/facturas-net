using System.Globalization;
using System.Xml.Linq;

namespace Facturas.Net.Tests.Support;

/// <summary>
/// ARCA simulado (WSAA + WSFEX, SOAP 1.1) sobre un <see cref="HttpMessageHandler"/>: lleva el último id de request, el último número por numeración, los
/// requests aprobados por id y los comprobantes por coordenadas, igual que el <c>arca()</c> de <c>issuance-wsfex.test.ts</c> del original. Un id repetido
/// responde el registro guardado con <c>Reproceso</c>, y <c>Incoterms_Ds</c> se guarda como <c>0</c> cuando no se envió, como hace ARCA.
/// Cada test puede interceptar una operación una sola vez con <see cref="Once(string, Func{XElement, Task{HttpResponseMessage?}})"/>.
/// </summary>
internal sealed class FakeWsfex : HttpMessageHandler
{
    internal const string Authorize = "FEXAuthorize";
    internal const string LastId = "FEXGetLast_ID";
    internal const string LastVoucher = "FEXGetLast_CMP";
    internal const string Query = "FEXGetCMP";
    internal const string Cae = "75123456789012";
    internal const string CaeExpiry = "20261012";
    internal const string TaxId = "20123456786";

    private static readonly XNamespace _ns = WsfexHarness.Namespace;
    private static readonly XNamespace _soap = "http://schemas.xmlsoap.org/soap/envelope/";

    private readonly object _gate = new();
    private readonly List<(string Operation, XElement Body)> _calls = [];
    private readonly Dictionary<string, Queue<Func<XElement, Task<HttpResponseMessage?>>>> _once = [];
    private readonly Dictionary<long, XElement> _byId = [];
    private readonly Dictionary<(int SalesPoint, int Type, long Number), XElement> _vouchers = [];
    private readonly Dictionary<(int SalesPoint, int Type), long> _last = [];
    private readonly List<string> _violations = [];
    private readonly Queue<Action> _onLogin = [];
    private long _lastId = 40;
    private int _logins;

    /// <summary>Operaciones de WSFEX llamadas, en orden.</summary>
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

    /// <summary>Cantidad de logins de WSAA.</summary>
    public int Logins
    {
        get
        {
            lock (_gate)
            {
                return _logins;
            }
        }
    }

    /// <summary>Último id de request que ARCA recibió.</summary>
    public long CurrentLastId
    {
        get
        {
            lock (_gate)
            {
                return _lastId;
            }
        }
    }

    public int CallCount(string operation) => Operations.Count(o => o == operation);

    /// <summary>Elementos de operación de las llamadas de <paramref name="operation"/>, en orden.</summary>
    public IReadOnlyList<XElement> Calls(string operation)
    {
        lock (_gate)
        {
            return [.. _calls.Where(c => c.Operation == operation).Select(c => c.Body)];
        }
    }

    /// <summary>Los pares (id, número) de los <c>FEXAuthorize</c> enviados, en orden.</summary>
    public IReadOnlyList<(long Id, long Number)> Sent() =>
        [.. Calls(Authorize).Select(call => (Long(call.Element(_ns + "Cmp")!, "Id"), Long(call.Element(_ns + "Cmp")!, "Cbte_nro")))];

    /// <summary>Falla si alguna llamada no fue ni de WSAA ni de WSFEX.</summary>
    public void VerifyOnlyWsfex()
    {
        lock (_gate)
        {
            if (_violations.Count > 0)
            {
                throw new InvalidOperationException($"Unexpected non-WSFEX calls: {string.Join(", ", _violations)}.");
            }
        }
    }

    /// <summary>Fija el último id de request que ARCA dice haber recibido.</summary>
    public void SetLastId(long id)
    {
        lock (_gate)
        {
            _lastId = id;
        }
    }

    /// <summary>El comprobante en esas coordenadas tal como lo devolvería <c>FEXGetCMP</c>, o <see langword="null"/>.</summary>
    public XElement? Voucher(int salesPoint, int voucherType, long number)
    {
        lock (_gate)
        {
            return _vouchers.GetValueOrDefault((salesPoint, voucherType, number));
        }
    }

    /// <summary>Reemplaza un comprobante guardado (por ejemplo para quitarle el CAE).</summary>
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

    public void Respond(string operation, Func<XElement, HttpResponseMessage?> hook) => Once(operation, body => Task.FromResult(hook(body)));

    public void Once(string operation, HttpResponseMessage response) => Respond(operation, _ => response);

    /// <summary>Corre <paramref name="hook"/> en el próximo login de WSAA, antes de contestarlo.</summary>
    public void OnceLogin(Action hook)
    {
        lock (_gate)
        {
            _onLogin.Enqueue(hook);
        }
    }

    /// <summary>El próximo <c>FEXAuthorize</c> nunca llega a ARCA: falla el transporte antes de guardar nada.</summary>
    public void OnceUnanswered() =>
        Respond(Authorize, _ => throw new HttpRequestException("connection reset", null, System.Net.HttpStatusCode.ServiceUnavailable));

    /// <summary>El próximo <c>FEXAuthorize</c> queda guardado en ARCA y la respuesta se pierde.</summary>
    public void OnceLoseResponse() =>
        Respond(Authorize, body =>
        {
            Approve(body);
            throw new HttpRequestException("response lost", null, System.Net.HttpStatusCode.BadGateway);
        });

    /// <summary>
    /// El próximo <c>FEXAuthorize</c> queda guardado en ARCA con el cambio de <paramref name="edit"/> aplicado (otro receptor, otra cotización...)
    /// y la respuesta se pierde: lo que ARCA tiene en ese id y número no es lo que se envió.
    /// </summary>
    public void OnceStoreEditedAndLoseResponse(Func<XElement, XElement> edit) =>
        Respond(Authorize, body =>
        {
            Approve(edit(body));
            throw new HttpRequestException("response lost", null, System.Net.HttpStatusCode.BadGateway);
        });

    /// <summary>Aprueba el <c>FEXAuthorize</c> dado: guarda el request por id y el comprobante por coordenadas, y avanza el id y el número.</summary>
    public void Approve(XElement operation)
    {
        var cmp = operation.Element(_ns + "Cmp")!;
        var salesPoint = Int(cmp, "Punto_vta");
        var type = Int(cmp, "Cbte_Tipo");
        var number = Long(cmp, "Cbte_nro");
        var id = Long(cmp, "Id");
        lock (_gate)
        {
            _byId[id] = cmp;
            _lastId = Math.Max(_lastId, id);
            _last[(salesPoint, type)] = Math.Max(_last.GetValueOrDefault((salesPoint, type)), number);
            _vouchers[(salesPoint, type, number)] = Stored(cmp);
        }
    }

    /// <summary>Copia del <c>FEXAuthorize</c> con el campo de <c>Cmp</c> cambiado (o agregado).</summary>
    public static XElement With(XElement operation, string field, string value)
    {
        var copy = new XElement(operation);
        var cmp = copy.Element(_ns + "Cmp")!;
        var existing = cmp.Element(_ns + field);
        if (existing is null)
        {
            cmp.Add(new XElement(_ns + field, value));
        }
        else
        {
            existing.Value = value;
        }

        return copy;
    }

    /// <summary>Copia del <c>FEXAuthorize</c> con el campo de la primera línea (<c>Item</c>) cambiado.</summary>
    public static XElement WithItemField(XElement operation, string field, string value)
    {
        var copy = new XElement(operation);
        copy.Element(_ns + "Cmp")!.Element(_ns + "Items")!.Element(_ns + "Item")!.Element(_ns + field)!.Value = value;
        return copy;
    }

    /// <summary>Respuesta de aprobación de <c>FEXAuthorize</c> para un id y un número, sin guardar nada.</summary>
    public static HttpResponseMessage Authorized(long id, int salesPoint, int voucherType, long number, bool reprocessed = false, string cae = Cae) =>
        Result(
            Authorize,
            new XElement(
                _ns + "FEXResultAuth",
                new XElement(_ns + "Id", id),
                new XElement(_ns + "Cuit", TaxId),
                new XElement(_ns + "Cbte_tipo", voucherType),
                new XElement(_ns + "Punto_vta", salesPoint),
                new XElement(_ns + "Cbte_nro", number),
                new XElement(_ns + "Cae", cae),
                new XElement(_ns + "Fch_venc_Cae", CaeExpiry),
                new XElement(_ns + "Fch_cbte", "20261002"),
                new XElement(_ns + "Resultado", "A"),
                new XElement(_ns + "Reproceso", reprocessed ? "S" : "N"),
                new XElement(_ns + "Motivos_Obs")));

    /// <summary>Respuesta de <c>FEXAuthorize</c> con un solo error de ARCA y sin resultado (rechazo de negocio con 1510, ticket rechazado con 1000...).</summary>
    public static HttpResponseMessage Failed(int code, string message) => Result(Authorize, Error(code, message));

    /// <summary>Respuesta de <c>FEXGetLast_CMP</c> con ese último número.</summary>
    public static HttpResponseMessage LastNumber(long number) => Result(LastVoucher, new XElement(_ns + "FEXResult_LastCMP", new XElement(_ns + "Cbte_nro", number)));

    /// <summary>El <c>FEXAuthorize</c> de un request que ARCA contestó con el comprobante de otro id (reproceso) en otras coordenadas.</summary>
    public static HttpResponseMessage Collision(long id) => Authorized(id, 2, 19, 7, reprocessed: true, cae: "75000000000000");

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.RequestUri!.Host.Contains("wsaa", StringComparison.Ordinal))
        {
            Action? onLogin;
            lock (_gate)
            {
                _logins++;
                _onLogin.TryDequeue(out onLogin);
            }

            onLogin?.Invoke();
            return FakeHttpHandler.Response(Fixtures.Read("Wsaa/login-cms.response.xml"));
        }

        if (!request.RequestUri.AbsolutePath.Contains("wsfex", StringComparison.Ordinal))
        {
            lock (_gate)
            {
                _violations.Add(request.RequestUri.ToString());
            }

            throw new InvalidOperationException($"Unexpected call to {request.RequestUri}.");
        }

        var xml = await request.Content!.ReadAsStringAsync(cancellationToken);
        var body = XDocument.Parse(xml).Root!.Elements().Single().Elements().Single();
        var operation = body.Name.LocalName;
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
            LastId => Result(operation, new XElement(_ns + "FEXResultGet", new XElement(_ns + "Id", CurrentLastId)), Ok()),
            LastVoucher => LastVoucherFor(body),
            Query => QueryFor(body),
            _ => throw new InvalidOperationException($"Unexpected operation {operation}."),
        };
    }

    private static XElement Stored(XElement cmp)
    {
        var voucher = new XElement(_ns + "FEXResultGet");
        foreach (var field in cmp.Elements())
        {
            voucher.Add(field.Name.LocalName switch
            {
                "Cbte_Tipo" => new XElement(_ns + "Cbte_tipo", field.Value),
                "Incoterms_Ds" when field.Value.Length == 0 => new XElement(_ns + "Incoterms_Ds", "0"),
                _ => new XElement(field),
            });
        }

        if (cmp.Element(_ns + "Incoterms") is not null && cmp.Element(_ns + "Incoterms_Ds") is null)
        {
            voucher.Add(new XElement(_ns + "Incoterms_Ds", "0"));
        }

        voucher.Add(new XElement(_ns + "Fecha_cbte_cae", "20261002"), new XElement(_ns + "Fch_venc_Cae", CaeExpiry), new XElement(_ns + "Cae", Cae), new XElement(_ns + "Resultado", "A"));
        return voucher;
    }

    private HttpResponseMessage Process(XElement operation)
    {
        var cmp = operation.Element(_ns + "Cmp")!;
        XElement? stored;
        long last;
        lock (_gate)
        {
            stored = _byId.GetValueOrDefault(Long(cmp, "Id"));
            last = _last.GetValueOrDefault((Int(cmp, "Punto_vta"), Int(cmp, "Cbte_Tipo")));
        }

        if (stored is not null)
        {
            return Authorized(Long(stored, "Id"), Int(stored, "Punto_vta"), Int(stored, "Cbte_Tipo"), Long(stored, "Cbte_nro"), reprocessed: true);
        }

        if (Long(cmp, "Cbte_nro") != last + 1)
        {
            return Failed(1535, "Comprobante fuera de secuencia");
        }

        Approve(operation);
        return Authorized(Long(cmp, "Id"), Int(cmp, "Punto_vta"), Int(cmp, "Cbte_Tipo"), Long(cmp, "Cbte_nro"));
    }

    private HttpResponseMessage LastVoucherFor(XElement operation)
    {
        var auth = operation.Element(_ns + "Auth")!;
        long last;
        lock (_gate)
        {
            last = _last.GetValueOrDefault((Int(auth, "Pto_venta"), Int(auth, "Cbte_Tipo")));
        }

        return Result(operation.Name.LocalName, new XElement(_ns + "FEXResult_LastCMP", new XElement(_ns + "Cbte_nro", last)), Ok());
    }

    private HttpResponseMessage QueryFor(XElement operation)
    {
        var cmp = operation.Element(_ns + "Cmp")!;
        XElement? found;
        lock (_gate)
        {
            found = _vouchers.GetValueOrDefault((Int(cmp, "Punto_vta"), Int(cmp, "Cbte_tipo"), Long(cmp, "Cbte_nro")));
        }

        return found is null
            ? Result(operation.Name.LocalName, Error(1020, "Comprobante inexistente"))
            : Result(operation.Name.LocalName, new XElement(found), Ok());
    }

    private static int Int(XElement parent, string name) => int.Parse(parent.Element(_ns + name)!.Value, CultureInfo.InvariantCulture);

    private static long Long(XElement parent, string name) => long.Parse(parent.Element(_ns + name)!.Value, CultureInfo.InvariantCulture);

    private static XElement Ok() => new(_ns + "FEXErr", new XElement(_ns + "ErrCode", 0), new XElement(_ns + "ErrMsg", "OK"));

    private static XElement Error(int code, string message) => new(_ns + "FEXErr", new XElement(_ns + "ErrCode", code), new XElement(_ns + "ErrMsg", message));

    private static HttpResponseMessage Result(string operation, params object[] content)
    {
        var result = new XElement(_ns + $"{operation}Result", content);
        if (result.Element(_ns + "FEXErr") is null)
        {
            result.Add(Ok());
        }

        var response = new XElement(_ns + $"{operation}Response", result);
        return FakeHttpHandler.Response(new XDocument(new XElement(_soap + "Envelope", new XElement(_soap + "Body", response))).ToString(SaveOptions.DisableFormatting), 200, "text/xml");
    }
}
