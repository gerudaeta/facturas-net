using System.Globalization;
using System.Xml.Linq;
using Facturas.Net.Internal;
using Microsoft.Extensions.Logging;

namespace Facturas.Net;

/// <summary>
/// Cliente crudo de WSMTXCA (facturación electrónica con detalle de ítems, SOAP 1.1). Cada método corresponde a una operación del servicio y devuelve
/// lo que informa ARCA. Las lecturas se recuperan una vez de un rechazo de autenticación (reintento con un ticket nuevo); <see cref="AuthorizeAsync"/>
/// y los fallos de transporte nunca se reintentan.
/// </summary>
public sealed partial class WsmtxcaClient
{
    private readonly WsaaClient _wsaa;
    private readonly ILogger _logger;
    private readonly SoapTransport _transport;
    private readonly Uri _url;
    private readonly long _taxId;

    /// <summary>Crea el cliente. Valida <paramref name="options"/> (y recorta sus espacios).</summary>
    /// <param name="httpClientFactory">Fábrica de clientes HTTP con la que se llama a WSMTXCA.</param>
    /// <param name="options">Configuración de ARCA; <see cref="ArcaOptions.TaxId"/> es el CUIT que se envía en <c>authRequest</c>.</param>
    /// <param name="wsaa">Cliente de WSAA que provee los tickets.</param>
    /// <param name="timeProvider">Fuente de tiempo.</param>
    /// <param name="logger">Logger.</param>
    /// <exception cref="ArcaConfigurationException">Si la configuración es inválida.</exception>
    public WsmtxcaClient(IHttpClientFactory httpClientFactory, ArcaOptions options, WsaaClient wsaa, TimeProvider timeProvider, ILogger<WsmtxcaClient> logger)
    {
        ArgumentNullException.ThrowIfNull(httpClientFactory);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);
        options.Validate();
        _wsaa = wsaa ?? throw new ArgumentNullException(nameof(wsaa));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _transport = new SoapTransport(httpClientFactory, options.Timeout, logger);
        _url = ArcaEndpoints.GetUrl(ArcaService.Wsmtxca, options.Environment!.Value);
        _taxId = long.Parse(options.TaxId, CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Solicita el CAE de un comprobante (<c>autorizarComprobante</c>). Nunca se reintenta y no se recupera de errores de autenticación.
    /// Devuelve la respuesta tal como la informa ARCA: los rechazos y los errores viajan en los datos.
    /// </summary>
    /// <param name="voucher">Comprobante; los importes van en centavos.</param>
    /// <param name="representedTaxId">CUIT representado para <c>authRequest</c>; por defecto, el de la configuración.</param>
    /// <param name="forceRefresh">Si es <see langword="true"/>, pide un ticket nuevo.</param>
    /// <param name="cancellationToken">Cancelación del llamador.</param>
    /// <returns>La respuesta parseada.</returns>
    /// <exception cref="ArcaValidationException">Si el comprobante no se puede serializar (no se llama a ARCA).</exception>
    /// <exception cref="ArcaTransportException">Si falla el transporte; <see cref="ArcaTransportException.RequestMayHaveBeenSent"/> indica si ARCA pudo recibirlo.</exception>
    /// <exception cref="ArcaSoapFaultException">Si ARCA responde con un fault.</exception>
    /// <exception cref="ArcaInvalidSoapResponseException">Si la respuesta no se puede interpretar.</exception>
    public async Task<WsmtxcaAuthorizationResponse> AuthorizeAsync(WsmtxcaVoucher voucher, long? representedTaxId = null, bool forceRefresh = false, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(voucher);
        var body = WsmtxcaRequestBuilder.Voucher(voucher);
        var raw = await CallAsync(WsmtxcaRequestBuilder.AuthorizeOperation, forceRefresh, [body], cancellationToken, representedTaxId).ConfigureAwait(false);
        return WsmtxcaResponseMapper.Authorization(raw);
    }

    /// <summary>Devuelve el número del último comprobante autorizado (<c>consultarUltimoComprobanteAutorizado</c>); 0 si nunca se autorizó uno (error 1502).</summary>
    /// <param name="salesPoint">Punto de venta.</param>
    /// <param name="voucherType">Tipo de comprobante.</param>
    /// <param name="representedTaxId">CUIT representado; por defecto, el de la configuración.</param>
    /// <param name="forceRefresh">Si es <see langword="true"/>, pide un ticket nuevo.</param>
    /// <param name="cancellationToken">Cancelación del llamador.</param>
    /// <returns>El número, de 0 a 99.999.999.</returns>
    /// <exception cref="ArcaInvalidSoapResponseException">Si el número informado no es un entero válido.</exception>
    /// <exception cref="ArcaServiceException">Si ARCA informa otros errores.</exception>
    /// <exception cref="ArcaAuthenticationException">Si ARCA rechaza el ticket incluso tras renovarlo.</exception>
    public Task<long> GetLastAuthorizedVoucherAsync(int salesPoint, int voucherType, long? representedTaxId = null, bool forceRefresh = false, CancellationToken cancellationToken = default) =>
        ReadAsync(
            WsmtxcaRequestBuilder.LastAuthorizedOperation,
            forceRefresh,
            [WsmtxcaRequestBuilder.LastAuthorized(salesPoint, voucherType)],
            WsmtxcaResponseMapper.LastAuthorized,
            cancellationToken,
            representedTaxId);

    /// <summary>Consulta un comprobante (<c>consultarComprobante</c>).</summary>
    /// <param name="salesPoint">Punto de venta.</param>
    /// <param name="voucherType">Tipo de comprobante.</param>
    /// <param name="number">Número de comprobante.</param>
    /// <param name="representedTaxId">CUIT representado; por defecto, el de la configuración.</param>
    /// <param name="forceRefresh">Si es <see langword="true"/>, pide un ticket nuevo.</param>
    /// <param name="cancellationToken">Cancelación del llamador.</param>
    /// <returns>El comprobante, o <see langword="null"/> si ARCA informa que no existe (todos los errores son 1503).</returns>
    /// <exception cref="ArcaServiceException">Si ARCA informa otros errores o no devuelve el comprobante.</exception>
    /// <exception cref="ArcaInvalidSoapResponseException">Si los identificadores de la respuesta son inválidos.</exception>
    public Task<WsmtxcaVoucherInfo?> LookupVoucherAsync(int salesPoint, int voucherType, long number, long? representedTaxId = null, bool forceRefresh = false, CancellationToken cancellationToken = default) =>
        ReadAsync(
            WsmtxcaRequestBuilder.QueryOperation,
            forceRefresh,
            [WsmtxcaRequestBuilder.Query(salesPoint, voucherType, number)],
            WsmtxcaResponseMapper.Voucher,
            cancellationToken,
            representedTaxId);

    /// <summary>Lista los puntos de venta habilitados para WSMTXCA (<c>consultarPuntosVenta</c>).</summary>
    /// <param name="representedTaxId">CUIT representado; por defecto, el de la configuración.</param>
    /// <param name="forceRefresh">Si es <see langword="true"/>, pide un ticket nuevo.</param>
    /// <param name="cancellationToken">Cancelación del llamador.</param>
    /// <returns>Los puntos de venta; un número fuera de 1 a 99.999 invalida toda la lista.</returns>
    public Task<IReadOnlyList<WsmtxcaSalesPoint>> GetSalesPointsAsync(long? representedTaxId = null, bool forceRefresh = false, CancellationToken cancellationToken = default) =>
        ReadAsync(WsmtxcaRequestBuilder.SalesPointsOperation, forceRefresh, [], WsmtxcaResponseMapper.SalesPoints, cancellationToken, representedTaxId);

    // Lectura autenticada: ante un rechazo de autenticación (por el texto del fault o del error) se repite UNA vez con un ticket nuevo.
    private Task<T> ReadAsync<T>(string operation, bool forceRefresh, XElement[] parameters, Func<XElement, T> map, CancellationToken cancellationToken, long? taxId) =>
        ArcaAuthentication.ExecuteWithRecoveryAsync(
            ArcaService.Wsmtxca,
            operation,
            forceRefresh,
            async force =>
            {
                if (force && !forceRefresh)
                {
                    LogRetry(_logger, operation);
                }

                return map(await CallAsync(operation, force, parameters, cancellationToken, taxId).ConfigureAwait(false));
            });

    private async Task<XElement> CallAsync(string operation, bool forceRefresh, XElement[] parameters, CancellationToken cancellationToken, long? taxId)
    {
        var ticket = await _wsaa.GetTicketAsync(ArcaService.Wsmtxca, forceRefresh, cancellationToken).ConfigureAwait(false);
        var request = WsmtxcaRequestBuilder.Operation(operation, ticket, taxId ?? _taxId, parameters);
        var response = await _transport.PostAsync(_url, ArcaService.Wsmtxca, request, cancellationToken, operation).ConfigureAwait(false);
        return WsmtxcaResponseMapper.Unwrap(response, operation);
    }

    [LoggerMessage(EventId = 21, Level = LogLevel.Warning, Message = "Retrying WSMTXCA read {Operation} once with a fresh ticket after an authentication rejection")]
    private static partial void LogRetry(ILogger logger, string operation);
}
