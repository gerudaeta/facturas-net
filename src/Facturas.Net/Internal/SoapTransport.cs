using System.Text;
using System.Xml;
using System.Xml.Linq;
using Microsoft.Extensions.Logging;

namespace Facturas.Net.Internal;

/// <summary>
/// Transporte SOAP 1.1 mínimo, usado por WSAA. Arma el sobre a mano, hace el POST y clasifica la respuesta.
/// </summary>
internal sealed partial class SoapTransport(HttpClient httpClient, TimeSpan timeout, ILogger logger)
{
    private const string EnvelopeDeclaration = "<?xml version=\"1.0\" encoding=\"utf-8\"?>";
    private const string XsiNamespace = "http://www.w3.org/2001/XMLSchema-instance";
    private const string XsdNamespace = "http://www.w3.org/2001/XMLSchema";
    private const string SoapNamespace = "http://schemas.xmlsoap.org/soap/envelope/";
    private const string ContentType = "text/xml; charset=\"utf-8\"";
    private const string EmptySoapAction = "\"\"";
    private const string AcceptValue = "text/xml, application/soap+xml";
    private const string EnvelopeName = "Envelope";
    private const string BodyName = "Body";
    private const string FaultName = "Fault";
    private const string FaultCodeName = "faultcode";
    private const string FaultStringName = "faultstring";
    private const string DefaultFaultMessage = "ARCA SOAP fault response";

    /// <summary>Envía la operación y devuelve el único elemento del <c>Body</c> de la respuesta.</summary>
    /// <param name="url">Endpoint del servicio.</param>
    /// <param name="service">Nombre del servicio, solo para logs.</param>
    /// <param name="operation">Elemento de la operación, ya con su namespace.</param>
    /// <param name="cancellationToken">Cancelación del llamador.</param>
    /// <returns>El elemento hijo del <c>Body</c>.</returns>
    internal async Task<XElement> PostAsync(Uri url, string service, XElement operation, CancellationToken cancellationToken)
    {
        var operationName = operation.Name.LocalName;
        LogSending(logger, service, operationName, url);

        using var request = BuildRequest(url, operation);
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
            LogFault(logger, service, operationName, url, ex.FaultCode);
            throw;
        }
        catch (ArcaInvalidSoapResponseException ex)
        {
            LogInvalid(logger, service, operationName, url, ex.Message);
            throw;
        }
    }

    private static HttpRequestMessage BuildRequest(Uri url, XElement operation)
    {
        var soap = XNamespace.Get(SoapNamespace);
        var envelope = new XElement(
            soap + EnvelopeName,
            new XAttribute(XNamespace.Xmlns + "xsi", XsiNamespace),
            new XAttribute(XNamespace.Xmlns + "xsd", XsdNamespace),
            new XAttribute(XNamespace.Xmlns + "soap", SoapNamespace),
            new XElement(soap + BodyName, operation));
        var xml = EnvelopeDeclaration + envelope.ToString(SaveOptions.DisableFormatting);

        var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new ByteArrayContent(new UTF8Encoding(false).GetBytes(xml)),
        };
        request.Content.Headers.TryAddWithoutValidation("Content-Type", ContentType);
        request.Headers.TryAddWithoutValidation("SOAPAction", EmptySoapAction);
        request.Headers.TryAddWithoutValidation("Accept", AcceptValue);
        return request;
    }

    private async Task<(int Status, string? ContentType, string Body)> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout);
        try
        {
            using var response = await httpClient.SendAsync(request, timeoutSource.Token).ConfigureAwait(false);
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
            throw new ArcaTransportException("ARCA HTTP request failed", ex);
        }
    }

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
            var message = Child(fault, FaultStringName)?.Value.Trim();
            throw new ArcaSoapFaultException(
                string.IsNullOrEmpty(message) ? DefaultFaultMessage : message,
                Child(fault, FaultCodeName)?.Value.Trim());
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
