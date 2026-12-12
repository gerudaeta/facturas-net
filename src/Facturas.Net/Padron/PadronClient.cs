using System.Globalization;
using System.Xml.Linq;
using Facturas.Net.Internal;
using Microsoft.Extensions.Logging;

namespace Facturas.Net;

/// <summary>
/// Cliente del padrón de contribuyentes de ARCA (SOAP 1.1): la constancia de inscripción (A5) y la búsqueda de CUITs por documento
/// (A13). Cada servicio usa su propio ticket de WSAA. El CUIT representado es siempre el de la configuración. A diferencia de las
/// lecturas de WSFE, un rechazo de autenticación no se reintenta.
/// </summary>
public sealed class PadronClient
{
    // La heurística del original: un fault que dice "no existe" significa que no hay tal persona. Es frágil, pero no hay un código documentado.
    private const string NotFoundFaultFragment = "no existe";
    private const long MinTaxId = 10_000_000_000;
    private const long MaxTaxId = 99_999_999_999;

    private readonly WsaaClient _wsaa;
    private readonly SoapTransport _transport;
    private readonly Uri _a5Url;
    private readonly Uri _a13Url;
    private readonly long _representedTaxId;

    /// <summary>Crea el cliente. Valida <paramref name="options"/> (y recorta sus espacios).</summary>
    /// <param name="httpClientFactory">Fábrica de clientes HTTP con la que se llama al padrón.</param>
    /// <param name="options">Configuración de ARCA; <see cref="ArcaOptions.TaxId"/> es el CUIT representado.</param>
    /// <param name="wsaa">Cliente de WSAA que provee los tickets.</param>
    /// <param name="timeProvider">Fuente de tiempo.</param>
    /// <param name="logger">Logger.</param>
    /// <exception cref="ArcaConfigurationException">Si la configuración es inválida.</exception>
    public PadronClient(IHttpClientFactory httpClientFactory, ArcaOptions options, WsaaClient wsaa, TimeProvider timeProvider, ILogger<PadronClient> logger)
    {
        ArgumentNullException.ThrowIfNull(httpClientFactory);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);
        options.Validate();
        _wsaa = wsaa ?? throw new ArgumentNullException(nameof(wsaa));
        ArgumentNullException.ThrowIfNull(logger);
        _transport = new SoapTransport(httpClientFactory, options.Timeout, logger);
        _a5Url = ArcaEndpoints.GetUrl(ArcaService.PadronA5, options.Environment!.Value);
        _a13Url = ArcaEndpoints.GetUrl(ArcaService.PadronA13, options.Environment!.Value);
        _representedTaxId = long.Parse(options.TaxId, CultureInfo.InvariantCulture);
    }

    /// <summary>Consulta la constancia de inscripción de un contribuyente (A5, <c>getPersona_v2</c>).</summary>
    /// <param name="taxId">CUIT de 11 dígitos.</param>
    /// <param name="forceRefresh">Si es <see langword="true"/>, pide un ticket nuevo.</param>
    /// <param name="cancellationToken">Cancelación del llamador.</param>
    /// <returns>El contribuyente, o <see langword="null"/> si no existe.</returns>
    /// <exception cref="ArcaValidationException">Si <paramref name="taxId"/> no tiene 11 dígitos (no se llama a ARCA).</exception>
    /// <exception cref="ArcaAuthenticationException">Si ARCA rechaza la autenticación.</exception>
    /// <exception cref="ArcaSoapFaultException">Si ARCA responde con otro fault.</exception>
    public async Task<PadronTaxpayer?> GetTaxpayerDetailsAsync(long taxId, bool forceRefresh = false, CancellationToken cancellationToken = default)
    {
        if (taxId is < MinTaxId or > MaxTaxId)
        {
            throw ValidationErrors.InvalidValue(nameof(taxId), "an 11-digit CUIT");
        }

        var record = await CallAsync(
            ArcaService.PadronA5,
            _a5Url,
            PadronRequestBuilder.TaxpayerOperation,
            PadronParser.TaxpayerResultName,
            ticket => PadronRequestBuilder.Taxpayer(ticket, _representedTaxId, taxId),
            forceRefresh,
            cancellationToken).ConfigureAwait(false);
        return record is null ? null : PadronParser.Taxpayer(record, taxId);
    }

    /// <summary>Busca los CUITs asociados a un número de documento (A13, <c>getIdPersonaListByDocumento</c>).</summary>
    /// <param name="documentNumber">Número de documento, positivo.</param>
    /// <param name="forceRefresh">Si es <see langword="true"/>, pide un ticket nuevo.</param>
    /// <param name="cancellationToken">Cancelación del llamador.</param>
    /// <returns>Los CUITs, o <see langword="null"/> si no hay resultado.</returns>
    /// <exception cref="ArcaValidationException">Si <paramref name="documentNumber"/> no es positivo (no se llama a ARCA).</exception>
    /// <exception cref="ArcaAuthenticationException">Si ARCA rechaza la autenticación.</exception>
    /// <exception cref="ArcaSoapFaultException">Si ARCA responde con otro fault.</exception>
    public async Task<PadronTaxIdLookup?> GetTaxIdByDocumentAsync(long documentNumber, bool forceRefresh = false, CancellationToken cancellationToken = default)
    {
        if (documentNumber <= 0)
        {
            throw ValidationErrors.InvalidValue(nameof(documentNumber), "a positive integer");
        }

        var list = await CallAsync(
            ArcaService.PadronA13,
            _a13Url,
            PadronRequestBuilder.TaxIdByDocumentOperation,
            PadronParser.TaxIdListResultName,
            ticket => PadronRequestBuilder.TaxIdByDocument(ticket, _representedTaxId, documentNumber),
            forceRefresh,
            cancellationToken).ConfigureAwait(false);
        return list is null ? null : PadronParser.TaxIds(list);
    }

    private async Task<XElement?> CallAsync(
        ArcaService service,
        Uri url,
        string operation,
        string resultName,
        Func<WsaaTicket, XElement> build,
        bool forceRefresh,
        CancellationToken cancellationToken)
    {
        WsaaTicket ticket;
        try
        {
            ticket = await _wsaa.GetTicketAsync(service, forceRefresh, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ArcaAuthentication.ClassifyException(ex, service, operation) is { } authentication && !ReferenceEquals(authentication, ex))
        {
            throw authentication;
        }

        try
        {
            var response = await _transport.PostAsync(url, service, build(ticket), cancellationToken).ConfigureAwait(false);
            return PadronParser.Result(response, resultName);
        }
        catch (ArcaSoapFaultException ex) when (ex.Message.Contains(NotFoundFaultFragment, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        catch (Exception ex) when (ArcaAuthentication.ClassifyException(ex, service, operation) is { } authentication && !ReferenceEquals(authentication, ex))
        {
            throw authentication;
        }
    }
}
