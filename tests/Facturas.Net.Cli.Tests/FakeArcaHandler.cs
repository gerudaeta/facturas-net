using System.Globalization;
using System.Net;
using System.Text;
using System.Xml.Linq;

namespace Facturas.Net.Cli.Tests;

/// <summary>ARCA simulado (WSAA + WSFE) para <c>check</c> e <c>issue</c>: sin red, con lo justo para que el SDK real corra de punta a punta.</summary>
internal sealed class FakeArcaHandler : HttpMessageHandler
{
    private static readonly XNamespace _ns = "http://ar.gov.afip.dif.FEV1/";
    private static readonly XNamespace _soap = "http://www.w3.org/2003/05/soap-envelope";

    private readonly List<string> _operations = [];
    private int _logins;

    public int Logins => Volatile.Read(ref _logins);

    public IReadOnlyList<string> Operations => _operations;

    public string Token { get; set; } = "token";

    public string Sign { get; set; } = "sign";

    /// <summary>Si está, WSAA responde con una falta SOAP con este código y este mensaje.</summary>
    public (string Code, string Message)? LoginFault { get; set; }

    /// <summary>WSAA no responde.</summary>
    public bool LoginUnreachable { get; set; }

    public (string App, string Db, string Auth) Status { get; set; } = ("OK", "OK", "OK");

    public List<(int Number, bool Blocked, string Type)> SalesPoints { get; } = [];

    /// <summary>Error global de <c>FEParamGetPtosVenta</c>.</summary>
    public (int Code, string Message)? SalesPointsError { get; set; }

    /// <summary>Error global de <c>FECompUltimoAutorizado</c>.</summary>
    public (int Code, string Message)? LastAuthorizedError { get; set; }

    public long Last { get; set; } = 6;

    /// <summary>Rechaza la autorización con este código.</summary>
    public int? RejectWith { get; set; }

    /// <summary>La autorización se pierde en el transporte.</summary>
    public bool LoseAuthorization { get; set; }

    public List<XElement> Authorizations { get; } = [];

    public int CallCount(string operation) => _operations.Count(o => o == operation);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.RequestUri!.Host.Contains("wsaa", StringComparison.Ordinal))
        {
            Interlocked.Increment(ref _logins);
            return Login();
        }

        var action = request.Content!.Headers.ContentType!.Parameters.Single(p => p.Name == "action").Value!.Trim('"');
        var operation = action[_ns.NamespaceName.Length..];
        var body = XDocument.Parse(await request.Content.ReadAsStringAsync(cancellationToken)).Root!.Elements().Single().Elements().Single();
        _operations.Add(operation);
        return operation switch
        {
            "FEDummy" => Soap("FEDummy", new XElement(_ns + "AppServer", Status.App), new XElement(_ns + "DbServer", Status.Db), new XElement(_ns + "AuthServer", Status.Auth)),
            "FEParamGetPtosVenta" => SalesPointsResponse(),
            "FECompUltimoAutorizado" => LastAuthorizedError is { } error
                ? Errors("FECompUltimoAutorizado", error.Code, error.Message)
                : Soap("FECompUltimoAutorizado", new XElement(_ns + "CbteNro", Last)),
            "FECompConsultar" => Errors("FECompConsultar", 602, "No existen datos"),
            "FECAESolicitar" => Authorize(body),
            _ => throw new InvalidOperationException($"Unexpected operation {operation}."),
        };
    }

    private static HttpResponseMessage Errors(string operation, int code, string message) =>
        Soap(operation, new XElement(_ns + "Errors", new XElement(_ns + "Err", new XElement(_ns + "Code", code), new XElement(_ns + "Msg", message))));

    private static HttpResponseMessage Soap(string operation, params object[] result) =>
        Raw(
            new XDocument(
                new XElement(
                    _soap + "Envelope",
                    new XElement(_soap + "Body", new XElement(_ns + $"{operation}Response", new XElement(_ns + $"{operation}Result", result))))).ToString(SaveOptions.DisableFormatting),
            "application/soap+xml");

    private static HttpResponseMessage Raw(string body, string contentType) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, contentType) };

    private HttpResponseMessage Login()
    {
        if (LoginUnreachable)
        {
            throw new HttpRequestException("sin red", null, HttpStatusCode.ServiceUnavailable);
        }

        if (LoginFault is { } fault)
        {
            return Raw(
                $"""<soap:Envelope xmlns:soap="http://schemas.xmlsoap.org/soap/envelope/"><soap:Body><soap:Fault><faultcode>{fault.Code}</faultcode><faultstring>{fault.Message}</faultstring></soap:Fault></soap:Body></soap:Envelope>""",
                "text/xml");
        }

        var ticket = $"""<?xml version="1.0" encoding="UTF-8"?><loginTicketResponse><header><expirationTime>2099-01-01T00:00:00Z</expirationTime></header><credentials><token>{Token}</token><sign>{Sign}</sign></credentials></loginTicketResponse>""";
        return Raw(
            $"""<?xml version="1.0" encoding="utf-8"?><soap:Envelope xmlns:soap="http://schemas.xmlsoap.org/soap/envelope/"><soap:Body><loginCmsResponse xmlns="http://wsaa.view.sua.dvadac.desein.afip.gov"><loginCmsReturn><![CDATA[{ticket}]]></loginCmsReturn></loginCmsResponse></soap:Body></soap:Envelope>""",
            "text/xml");
    }

    private HttpResponseMessage SalesPointsResponse()
    {
        if (SalesPointsError is { } error)
        {
            return Errors("FEParamGetPtosVenta", error.Code, error.Message);
        }

        if (SalesPoints.Count == 0)
        {
            // Como homologación: una lista vacía llega como "602 sin resultados".
            return Errors("FEParamGetPtosVenta", 602, "No existen datos");
        }

        return Soap(
            "FEParamGetPtosVenta",
            new XElement(
                _ns + "ResultGet",
                SalesPoints.Select(p => new XElement(
                    _ns + "PtoVenta",
                    new XElement(_ns + "Nro", p.Number),
                    new XElement(_ns + "EmisionTipo", p.Type),
                    new XElement(_ns + "Bloqueado", p.Blocked ? "S" : "N"),
                    new XElement(_ns + "FchBaja", "NULL")))));
    }

    private HttpResponseMessage Authorize(XElement operation)
    {
        Authorizations.Add(operation);
        if (LoseAuthorization)
        {
            throw new HttpRequestException("response lost", null, HttpStatusCode.BadGateway);
        }

        var detail = operation.Descendants(_ns + "FECAEDetRequest").Single();
        var number = long.Parse(detail.Element(_ns + "CbteDesde")!.Value, CultureInfo.InvariantCulture);
        if (RejectWith is { } code)
        {
            return Soap(
                "FECAESolicitar",
                new XElement(_ns + "FeCabResp", new XElement(_ns + "Resultado", "R")),
                new XElement(
                    _ns + "FeDetResp",
                    new XElement(
                        _ns + "FECAEDetResponse",
                        new XElement(_ns + "Resultado", "R"),
                        new XElement(_ns + "Observaciones", new XElement(_ns + "Obs", new XElement(_ns + "Code", code), new XElement(_ns + "Msg", "rechazado"))))));
        }

        return Soap(
            "FECAESolicitar",
            new XElement(_ns + "FeCabResp", new XElement(_ns + "Resultado", "A")),
            new XElement(
                _ns + "FeDetResp",
                new XElement(
                    _ns + "FECAEDetResponse",
                    new XElement(_ns + "Resultado", "A"),
                    new XElement(_ns + "CAE", "74123456789012"),
                    new XElement(_ns + "CAEFchVto", "20260916"),
                    new XElement(_ns + "CbteDesde", number),
                    new XElement(_ns + "CbteHasta", number))));
    }
}
