using System.Diagnostics;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Microsoft.Extensions.Logging;

namespace Facturas.Net.Internal;

/// <summary>
/// Transporte SOAP (1.1 y 1.2) mínimo. Arma el sobre a mano, hace el POST y clasifica la respuesta.
/// </summary>
internal sealed partial class SoapTransport(IHttpClientFactory httpClientFactory, TimeSpan timeout, ILogger logger)
{
    private const string EnvelopeDeclaration = "<?xml version=\"1.0\" encoding=\"utf-8\"?>";
    private const string XsiNamespace = "http://www.w3.org/2001/XMLSchema-instance";
    private const string XsdNamespace = "http://www.w3.org/2001/XMLSchema";
    private const string Soap11Namespace = "http://schemas.xmlsoap.org/soap/envelope/";
    private const string Soap12Namespace = "http://www.w3.org/2003/05/soap-envelope";
    private const string Soap11Prefix = "soap";
    private const string Soap12Prefix = "soap12";
    private const string Soap11ContentType = "text/xml; charset=\"utf-8\"";
    private const string SoapActionHeader = "SOAPAction";
    private const string AcceptValue = "text/xml, application/soap+xml";
    private const string EnvelopeName = "Envelope";
    private const string BodyName = "Body";
    private const string FaultName = "Fault";
    private const string FaultCodeName = "faultcode";
    private const string FaultStringName = "faultstring";
    private const string FaultCode12Name = "Code";
    private const string FaultCodeValueName = "Value";
    private const string FaultReasonName = "Reason";
    private const string FaultReasonTextName = "Text";
    private const string DefaultFaultMessage = "ARCA SOAP fault response";

    /// <summary>Envía la operación y devuelve el único elemento del <c>Body</c> de la respuesta.</summary>
    /// <param name="url">Endpoint del servicio.</param>
    /// <param name="service">Servicio de destino; define la versión de SOAP, el namespace y la acción.</param>
    /// <param name="operation">Elemento de la operación, ya con su namespace.</param>
    /// <param name="cancellationToken">Cancelación del llamador.</param>
    /// <param name="operationName">Nombre de la operación para la acción SOAP y los logs, si el elemento se llama distinto (WSMTXCA envía <c>{op}Request</c>).</param>
    /// <returns>El elemento hijo del <c>Body</c>.</returns>
    internal async Task<XElement> PostAsync(Uri url, ArcaService service, XElement operation, CancellationToken cancellationToken, string? operationName = null)
    {
        var profile = ArcaServiceProfiles.Get(service);
        operationName ??= operation.Name.LocalName;
        using var activity = ArcaInstrumentation.Source.StartActivity($"{profile.LogName} {operationName}", ActivityKind.Client);
        activity?.SetTag(ArcaInstrumentation.ServiceTag, profile.LogName);
        activity?.SetTag(ArcaInstrumentation.OperationTag, operationName);
        activity?.SetTag(ArcaInstrumentation.ServerAddressTag, url.Host);
        var started = Stopwatch.GetTimestamp();
        string? errorType = null;
        try
        {
            return await PostCoreAsync(url, profile, operation, operationName, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            errorType = ArcaInstrumentation.Fail(activity, ex);
            throw;
        }
        finally
        {
            var tags = new TagList { { ArcaInstrumentation.ServiceTag, profile.LogName }, { ArcaInstrumentation.OperationTag, operationName } };
            if (errorType is not null)
            {
                tags.Add(ArcaInstrumentation.ErrorTypeTag, errorType);
            }

            ArcaInstrumentation.SoapDuration.Record(Stopwatch.GetElapsedTime(started).TotalSeconds, tags);
        }
    }

    private async Task<XElement> PostCoreAsync(Uri url, ArcaServiceProfile profile, XElement operation, string operationName, CancellationToken cancellationToken)
    {
        // Cancelar antes de enviar es decisión del llamador, no una falla de transporte: nada salió.
        cancellationToken.ThrowIfCancellationRequested();

        LogSending(logger, profile.LogName, operationName, url);

        using var request = BuildRequest(url, profile, operation, operationName);
        var (status, contentType, body) = await SendAsync(request, cancellationToken).ConfigureAwait(false);

        var context = new ResponseContext(status, contentType, body);
        try
        {
            if (status is < 200 or >= 300 && !IsXmlLike(body, contentType))
            {
                throw new ArcaTransportException(
                    $"ARCA HTTP request failed with status {status}",
                    statusCode: status,
                    contentType: contentType,
                    responseBodyLength: body.Length,
                    responseBodyPreview: body);
            }

            return ParseBody(context);
        }
        catch (ArcaSoapFaultException ex)
        {
            LogFault(logger, profile.LogName, operationName, url, ex.FaultCode);
            throw;
        }
        catch (ArcaInvalidSoapResponseException ex)
        {
            LogInvalid(logger, profile.LogName, operationName, url, ex.Message);
            throw;
        }
    }

    private static HttpRequestMessage BuildRequest(Uri url, ArcaServiceProfile profile, XElement operation, string operationName)
    {
        var soap12 = profile.Version == SoapVersion.Soap12;
        var prefix = soap12 ? Soap12Prefix : Soap11Prefix;
        var soapNamespace = soap12 ? Soap12Namespace : Soap11Namespace;
        var soap = XNamespace.Get(soapNamespace);
        var envelope = new XElement(
            soap + EnvelopeName,
            new XAttribute(XNamespace.Xmlns + "xsi", XsiNamespace),
            new XAttribute(XNamespace.Xmlns + "xsd", XsdNamespace),
            new XAttribute(XNamespace.Xmlns + prefix, soapNamespace),
            new XElement(soap + BodyName, operation));
        var xml = EnvelopeDeclaration + envelope.ToString(SaveOptions.DisableFormatting);

        var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new ByteArrayContent(new UTF8Encoding(false).GetBytes(xml)),
        };
        var action = profile.ActionBase is null ? "" : profile.ActionBase + operationName;
        if (soap12)
        {
            request.Content.Headers.TryAddWithoutValidation("Content-Type", $"application/soap+xml; charset=utf-8; action=\"{action}\"");
        }
        else
        {
            request.Content.Headers.TryAddWithoutValidation("Content-Type", Soap11ContentType);
            request.Headers.TryAddWithoutValidation(SoapActionHeader, $"\"{action}\"");
        }

        request.Headers.TryAddWithoutValidation("Accept", AcceptValue);
        return request;
    }

    private async Task<(int Status, string? ContentType, string Body)> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout);
        try
        {
            var client = httpClientFactory.CreateClient(ArcaClient.HttpClientName);
            // La fábrica entrega una instancia nueva por llamada (y administra sus handlers, por eso no se libera): el plazo lo aplica `timeout` por request, no el de 100 s por defecto.
            client.Timeout = Timeout.InfiniteTimeSpan;
            using var response = await client.SendAsync(request, timeoutSource.Token).ConfigureAwait(false);
            var bytes = await response.Content.ReadAsByteArrayAsync(timeoutSource.Token).ConfigureAwait(false);
            return ((int)response.StatusCode, response.Content.Headers.ContentType?.ToString(), Encoding.UTF8.GetString(bytes));
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            var message = $"ARCA HTTP request timed out after {(long)timeout.TotalMilliseconds}ms";
            throw new ArcaTransportException(message, ex);
        }
        catch (HttpRequestException ex)
        {
            throw new ArcaTransportException("ARCA HTTP request failed", ex, requestMayHaveBeenSent: !NeverSent(ex.HttpRequestError));
        }
        catch (IOException ex)
        {
            throw new ArcaTransportException("ARCA HTTP request failed", ex);
        }
    }

    // Solo estos errores garantizan que el request no llegó a salir: DNS, conexión rechazada y handshake TLS.
    private static bool NeverSent(HttpRequestError error) =>
        error is HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError or HttpRequestError.SecureConnectionError;

    private static bool IsXmlLike(string body, string? contentType) =>
        (contentType is not null
            && (contentType.Contains("xml", StringComparison.OrdinalIgnoreCase)
                || contentType.Contains("soap", StringComparison.OrdinalIgnoreCase)))
        || body.TrimStart().StartsWith('<');

    private static XElement ParseBody(ResponseContext context)
    {
        XDocument document;
        try
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
            using var stringReader = new StringReader(context.Body);
            using var reader = XmlReader.Create(stringReader, settings);
            document = XDocument.Load(reader);
        }
        catch (XmlException)
        {
            throw context.Invalid("Invalid SOAP response: XML parse failed");
        }

        var body = document.Root is { } root && root.Name.LocalName == EnvelopeName
            ? Child(root, BodyName)
            : null;
        if (body is null)
        {
            throw context.Invalid("Invalid SOAP response: missing body");
        }

        if (Child(body, FaultName) is { } fault)
        {
            // SOAP 1.1: faultcode/faultstring. SOAP 1.2: Code/Value y Reason/Text. El detalle nunca se conserva.
            var message = (Child(fault, FaultStringName) ?? Descendant(fault, FaultReasonName, FaultReasonTextName))?.Value.Trim();
            var code = (Child(fault, FaultCodeName) ?? Descendant(fault, FaultCode12Name, FaultCodeValueName))?.Value.Trim();
            throw new ArcaSoapFaultException(string.IsNullOrEmpty(message) ? DefaultFaultMessage : message, code);
        }

        var entries = body.Elements().ToList();
        if (entries.Count != 1)
        {
            throw context.Invalid($"Invalid SOAP response: expected a single body entry, got {entries.Count}");
        }

        return entries[0];
    }

    /// <summary>Busca un hijo directo por nombre local, sin importar el namespace.</summary>
    internal static XElement? Child(XElement parent, string localName) =>
        parent.Elements().FirstOrDefault(e => e.Name.LocalName == localName);

    private static XElement? Descendant(XElement parent, string first, string second) =>
        Child(parent, first) is { } middle ? Child(middle, second) : null;

    [LoggerMessage(EventId = 1, Level = LogLevel.Debug, Message = "Sending ARCA SOAP request {Service} {Operation} {Url}")]
    private static partial void LogSending(ILogger logger, string service, string operation, Uri url);

    [LoggerMessage(EventId = 2, Level = LogLevel.Error, Message = "ARCA SOAP fault response {Service} {Operation} {Url} faultCode={FaultCode}")]
    private static partial void LogFault(ILogger logger, string service, string operation, Uri url, string? faultCode);

    [LoggerMessage(EventId = 3, Level = LogLevel.Error, Message = "ARCA invalid SOAP response {Service} {Operation} {Url}: {Reason}")]
    private static partial void LogInvalid(ILogger logger, string service, string operation, Uri url, string reason);

    private sealed record ResponseContext(int Status, string? ContentType, string Body)
    {
        internal ArcaInvalidSoapResponseException Invalid(string message) =>
            new(message, Status, ContentType, Body.Length, Body);
    }
}
