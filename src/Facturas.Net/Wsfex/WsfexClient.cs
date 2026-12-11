using System.Globalization;
using System.Xml.Linq;
using Facturas.Net.Internal;
using Microsoft.Extensions.Logging;

namespace Facturas.Net;

/// <summary>
/// Cliente crudo de WSFEXv1 (facturación electrónica de exportación, SOAP 1.1). Cada método corresponde a una operación del servicio y devuelve lo que
/// informa ARCA. Las lecturas se recuperan una vez de un rechazo de autenticación (reintento con un ticket nuevo); los fallos de transporte nunca se reintentan, y <see cref="AuthorizeAsync"/> tampoco.
/// </summary>
public sealed partial class WsfexClient
{
    private readonly WsaaClient _wsaa;
    private readonly ILogger _logger;
    private readonly SoapTransport _transport;
    private readonly Uri _url;
    private readonly long _taxId;

    /// <summary>Crea el cliente. Valida <paramref name="options"/> (y recorta sus espacios).</summary>
    /// <param name="httpClientFactory">Fábrica de clientes HTTP con la que se llama a WSFEX.</param>
    /// <param name="options">Configuración de ARCA; <see cref="ArcaOptions.TaxId"/> es el CUIT que se envía en <c>Auth</c>.</param>
    /// <param name="wsaa">Cliente de WSAA que provee los tickets.</param>
    /// <param name="timeProvider">Fuente de tiempo.</param>
    /// <param name="logger">Logger.</param>
    /// <exception cref="ArcaConfigurationException">Si la configuración es inválida.</exception>
    public WsfexClient(IHttpClientFactory httpClientFactory, ArcaOptions options, WsaaClient wsaa, TimeProvider timeProvider, ILogger<WsfexClient> logger)
    {
        ArgumentNullException.ThrowIfNull(httpClientFactory);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);
        options.Validate();
        _wsaa = wsaa ?? throw new ArgumentNullException(nameof(wsaa));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _transport = new SoapTransport(httpClientFactory, options.Timeout, logger);
        _url = ArcaEndpoints.GetUrl(ArcaService.Wsfex, options.Environment!.Value);
        _taxId = long.Parse(options.TaxId, CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Solicita el CAE de un comprobante (<c>FEXAuthorize</c>). Nunca se reintenta y no se recupera de errores de autenticación: reenviar el mismo
    /// <paramref name="requestId"/> es seguro porque ARCA responde un id repetido con su registro (<see cref="WsfexAuthorizationOutcome.Reprocessed"/>).
    /// Una respuesta de ARCA nunca se lanza: devuelve <see cref="WsfexAuthorizationOutcome.Authorized"/>, <see cref="WsfexAuthorizationOutcome.Rejected"/>
    /// o <see cref="WsfexAuthorizationOutcome.Indeterminate"/>, con los fallos de transporte, de SOAP y de lectura como indeterminados.
    /// </summary>
    /// <param name="voucher">Contenido del comprobante; los importes van en centavos.</param>
    /// <param name="requestId">Id del request (<c>Cmp.Id</c>), de 0 a 999.999.999.999.999.</param>
    /// <param name="number">Número de comprobante, de 1 a 99.999.999.</param>
    /// <param name="representedTaxId">CUIT representado para <c>Auth</c>; por defecto, el de la configuración.</param>
    /// <param name="forceRefresh">Si es <see langword="true"/>, pide un ticket nuevo.</param>
    /// <param name="cancellationToken">Cancelación del llamador; es lo único que se lanza después de validar.</param>
    /// <returns>El resultado clasificado, con el eco de lo que ARCA dice haber autorizado.</returns>
    /// <exception cref="ArcaValidationException">Si el comprobante no se puede serializar (no se llama a ARCA).</exception>
    public async Task<WsfexAuthorizationOutcome> AuthorizeAsync(WsfexVoucher voucher, long requestId, long number, long? representedTaxId = null, bool forceRefresh = false, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(voucher);
        var cmp = WsfexCmpBuilder.Build(voucher, requestId, number);
        try
        {
            var result = await CallAsync(WsfexCmpBuilder.AuthorizeOperation, forceRefresh, [], [cmp], cancellationToken, representedTaxId).ConfigureAwait(false);
            return WsfexAuthorizationClassifier.Classify(result);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            return WsfexAuthorizationClassifier.FromException(error);
        }
    }

    /// <summary>Devuelve el id de request más alto que ARCA recibió para el CUIT (<c>FEXGetLast_ID</c>).</summary>
    /// <param name="representedTaxId">CUIT representado; por defecto, el de la configuración.</param>
    /// <param name="forceRefresh">Si es <see langword="true"/>, pide un ticket nuevo.</param>
    /// <param name="cancellationToken">Cancelación del llamador.</param>
    /// <returns>El id, de 0 a 999.999.999.999.999.</returns>
    /// <exception cref="ArcaInvalidSoapResponseException">Si el id informado no es válido.</exception>
    /// <exception cref="ArcaServiceException">Si ARCA informa un error.</exception>
    /// <exception cref="ArcaAuthenticationException">Si ARCA rechaza el ticket incluso tras renovarlo.</exception>
    public Task<long> GetLastRequestIdAsync(long? representedTaxId = null, bool forceRefresh = false, CancellationToken cancellationToken = default) =>
        ReadAsync(
            WsfexRequestBuilder.LastRequestIdOperation,
            forceRefresh,
            [],
            [],
            result =>
            {
                WsfexResponseMapper.ThrowIfErrors(result, WsfexRequestBuilder.LastRequestIdOperation);
                return WsfexResponseMapper.LastRequestId(result);
            },
            cancellationToken,
            representedTaxId);

    /// <summary>Devuelve el número del último comprobante autorizado (<c>FEXGetLast_CMP</c>); 0 si nunca se autorizó uno.</summary>
    /// <param name="salesPoint">Punto de venta.</param>
    /// <param name="voucherType">Tipo de comprobante (19, 20 o 21).</param>
    /// <param name="representedTaxId">CUIT representado; por defecto, el de la configuración.</param>
    /// <param name="forceRefresh">Si es <see langword="true"/>, pide un ticket nuevo.</param>
    /// <param name="cancellationToken">Cancelación del llamador.</param>
    /// <returns>El número, de 0 a 99.999.999.</returns>
    /// <exception cref="ArcaInvalidSoapResponseException">Si el número informado no es válido.</exception>
    /// <exception cref="ArcaServiceException">Si ARCA informa un error.</exception>
    /// <exception cref="ArcaAuthenticationException">Si ARCA rechaza el ticket incluso tras renovarlo.</exception>
    public Task<long> GetLastVoucherNumberAsync(int salesPoint, int voucherType, long? representedTaxId = null, bool forceRefresh = false, CancellationToken cancellationToken = default) =>
        ReadAsync(
            WsfexRequestBuilder.LastVoucherOperation,
            forceRefresh,
            WsfexRequestBuilder.LastVoucherAuthExtras(salesPoint, voucherType),
            [],
            result =>
            {
                WsfexResponseMapper.ThrowIfErrors(result, WsfexRequestBuilder.LastVoucherOperation);
                return WsfexResponseMapper.LastVoucherNumber(result);
            },
            cancellationToken,
            representedTaxId);

    /// <summary>Consulta un comprobante (<c>FEXGetCMP</c>).</summary>
    /// <param name="salesPoint">Punto de venta.</param>
    /// <param name="voucherType">Tipo de comprobante (19, 20 o 21).</param>
    /// <param name="number">Número de comprobante.</param>
    /// <param name="representedTaxId">CUIT representado; por defecto, el de la configuración.</param>
    /// <param name="forceRefresh">Si es <see langword="true"/>, pide un ticket nuevo.</param>
    /// <param name="cancellationToken">Cancelación del llamador.</param>
    /// <returns>El comprobante, o <see langword="null"/> si ARCA informa que no existe (el único error es 1020).</returns>
    /// <exception cref="ArcaServiceException">Si ARCA informa otros errores o no devuelve el comprobante.</exception>
    /// <exception cref="ArcaInvalidSoapResponseException">Si algún campo obligatorio de la respuesta es inválido.</exception>
    /// <exception cref="ArcaAuthenticationException">Si ARCA rechaza el ticket incluso tras renovarlo.</exception>
    public Task<WsfexVoucherInfo?> LookupVoucherAsync(int salesPoint, int voucherType, long number, long? representedTaxId = null, bool forceRefresh = false, CancellationToken cancellationToken = default) =>
        ReadAsync(
            WsfexRequestBuilder.VoucherQueryOperation,
            forceRefresh,
            [],
            [WsfexRequestBuilder.VoucherQuery(salesPoint, voucherType, number)],
            result =>
            {
                var errors = WsfexResponseMapper.Errors(result);
                if (WsfexResponseMapper.AreAllNotFound(errors))
                {
                    return null;
                }

                if (errors.Count > 0)
                {
                    throw WsfexResponseMapper.ServiceError(WsfexRequestBuilder.VoucherQueryOperation, errors);
                }

                return WsfexResponseMapper.Voucher(result)
                    ?? throw new ArcaServiceException("WSFEX did not return the consulted voucher", null, ArcaService.Wsfex, WsfexRequestBuilder.VoucherQueryOperation, []);
            },
            cancellationToken,
            representedTaxId);

    /// <summary>Lista los puntos de venta habilitados para WSFEX (<c>FEXGetPARAM_PtoVenta</c>).</summary>
    /// <param name="representedTaxId">CUIT representado; por defecto, el de la configuración.</param>
    /// <param name="forceRefresh">Si es <see langword="true"/>, pide un ticket nuevo.</param>
    /// <param name="cancellationToken">Cancelación del llamador.</param>
    /// <returns>Los puntos de venta; un número fuera de 1 a 99.999 invalida toda la lista.</returns>
    public Task<IReadOnlyList<WsfexSalesPoint>> GetSalesPointsAsync(long? representedTaxId = null, bool forceRefresh = false, CancellationToken cancellationToken = default) =>
        CatalogReadAsync(WsfexRequestBuilder.SalesPointsOperation, WsfexResponseMapper.SalesPoints, cancellationToken, representedTaxId, forceRefresh);

    /// <summary>Lista los países de destino (<c>FEXGetPARAM_DST_pais</c>), el valor de <c>Dst_cmp</c>.</summary>
    /// <param name="representedTaxId">CUIT representado; por defecto, el de la configuración.</param>
    /// <param name="forceRefresh">Si es <see langword="true"/>, pide un ticket nuevo.</param>
    /// <param name="cancellationToken">Cancelación del llamador.</param>
    /// <returns>El catálogo.</returns>
    public Task<IReadOnlyList<WsfexCatalogEntry>> GetCountriesAsync(long? representedTaxId = null, bool forceRefresh = false, CancellationToken cancellationToken = default) =>
        CatalogReadAsync(WsfexRequestBuilder.CountriesOperation, result => WsfexResponseMapper.Catalog(result, "ClsFEXResponse_DST_pais", "DST_Codigo", "DST_Ds"), cancellationToken, representedTaxId, forceRefresh);

    /// <summary>Lista los CUIT de países de destino (<c>FEXGetPARAM_DST_CUIT</c>), el valor de <c>Cuit_pais_cliente</c>.</summary>
    /// <param name="representedTaxId">CUIT representado; por defecto, el de la configuración.</param>
    /// <param name="forceRefresh">Si es <see langword="true"/>, pide un ticket nuevo.</param>
    /// <param name="cancellationToken">Cancelación del llamador.</param>
    /// <returns>El catálogo.</returns>
    public Task<IReadOnlyList<WsfexCountryTaxId>> GetCountryTaxIdsAsync(long? representedTaxId = null, bool forceRefresh = false, CancellationToken cancellationToken = default) =>
        CatalogReadAsync(WsfexRequestBuilder.CountryTaxIdsOperation, WsfexResponseMapper.CountryTaxIds, cancellationToken, representedTaxId, forceRefresh);

    /// <summary>Lista las monedas (<c>FEXGetPARAM_MON</c>); los ids son de ARCA (por ejemplo <c>DOL</c>), no ISO 4217.</summary>
    /// <param name="representedTaxId">CUIT representado; por defecto, el de la configuración.</param>
    /// <param name="forceRefresh">Si es <see langword="true"/>, pide un ticket nuevo.</param>
    /// <param name="cancellationToken">Cancelación del llamador.</param>
    /// <returns>El catálogo.</returns>
    public Task<IReadOnlyList<WsfexCatalogEntry>> GetCurrenciesAsync(long? representedTaxId = null, bool forceRefresh = false, CancellationToken cancellationToken = default) =>
        CatalogReadAsync(WsfexRequestBuilder.CurrenciesOperation, result => WsfexResponseMapper.Catalog(result, "ClsFEXResponse_Mon", "Mon_Id", "Mon_Ds"), cancellationToken, representedTaxId, forceRefresh);

    /// <summary>Lista los incoterms (<c>FEXGetPARAM_Incoterms</c>).</summary>
    /// <param name="representedTaxId">CUIT representado; por defecto, el de la configuración.</param>
    /// <param name="forceRefresh">Si es <see langword="true"/>, pide un ticket nuevo.</param>
    /// <param name="cancellationToken">Cancelación del llamador.</param>
    /// <returns>El catálogo.</returns>
    public Task<IReadOnlyList<WsfexCatalogEntry>> GetIncotermsAsync(long? representedTaxId = null, bool forceRefresh = false, CancellationToken cancellationToken = default) =>
        CatalogReadAsync(WsfexRequestBuilder.IncotermsOperation, result => WsfexResponseMapper.Catalog(result, "ClsFEXResponse_Inc", "Inc_Id", "Inc_Ds"), cancellationToken, representedTaxId, forceRefresh);

    /// <summary>Lista las unidades de medida (<c>FEXGetPARAM_UMed</c>).</summary>
    /// <param name="representedTaxId">CUIT representado; por defecto, el de la configuración.</param>
    /// <param name="forceRefresh">Si es <see langword="true"/>, pide un ticket nuevo.</param>
    /// <param name="cancellationToken">Cancelación del llamador.</param>
    /// <returns>El catálogo.</returns>
    public Task<IReadOnlyList<WsfexCatalogEntry>> GetUnitsAsync(long? representedTaxId = null, bool forceRefresh = false, CancellationToken cancellationToken = default) =>
        CatalogReadAsync(WsfexRequestBuilder.UnitsOperation, result => WsfexResponseMapper.Catalog(result, "ClsFEXResponse_UMed", "Umed_Id", "Umed_Ds"), cancellationToken, representedTaxId, forceRefresh);

    /// <summary>Lista los idiomas del comprobante (<c>FEXGetPARAM_Idiomas</c>).</summary>
    /// <param name="representedTaxId">CUIT representado; por defecto, el de la configuración.</param>
    /// <param name="forceRefresh">Si es <see langword="true"/>, pide un ticket nuevo.</param>
    /// <param name="cancellationToken">Cancelación del llamador.</param>
    /// <returns>El catálogo.</returns>
    public Task<IReadOnlyList<WsfexCatalogEntry>> GetLanguagesAsync(long? representedTaxId = null, bool forceRefresh = false, CancellationToken cancellationToken = default) =>
        CatalogReadAsync(WsfexRequestBuilder.LanguagesOperation, result => WsfexResponseMapper.Catalog(result, "ClsFEXResponse_Idi", "Idi_Id", "Idi_Ds"), cancellationToken, representedTaxId, forceRefresh);

    /// <summary>Lista los tipos de comprobante de exportación (<c>FEXGetPARAM_Cbte_Tipo</c>).</summary>
    /// <param name="representedTaxId">CUIT representado; por defecto, el de la configuración.</param>
    /// <param name="forceRefresh">Si es <see langword="true"/>, pide un ticket nuevo.</param>
    /// <param name="cancellationToken">Cancelación del llamador.</param>
    /// <returns>El catálogo.</returns>
    public Task<IReadOnlyList<WsfexCatalogEntry>> GetVoucherTypesAsync(long? representedTaxId = null, bool forceRefresh = false, CancellationToken cancellationToken = default) =>
        CatalogReadAsync(WsfexRequestBuilder.VoucherTypesOperation, result => WsfexResponseMapper.Catalog(result, "ClsFEXResponse_Cbte_Tipo", "Cbte_Id", "Cbte_Ds"), cancellationToken, representedTaxId, forceRefresh);

    /// <summary>Lista los tipos de exportación (<c>FEXGetPARAM_Tipo_Expo</c>).</summary>
    /// <param name="representedTaxId">CUIT representado; por defecto, el de la configuración.</param>
    /// <param name="forceRefresh">Si es <see langword="true"/>, pide un ticket nuevo.</param>
    /// <param name="cancellationToken">Cancelación del llamador.</param>
    /// <returns>El catálogo.</returns>
    public Task<IReadOnlyList<WsfexCatalogEntry>> GetExportTypesAsync(long? representedTaxId = null, bool forceRefresh = false, CancellationToken cancellationToken = default) =>
        CatalogReadAsync(WsfexRequestBuilder.ExportTypesOperation, result => WsfexResponseMapper.Catalog(result, "ClsFEXResponse_Tex", "Tex_Id", "Tex_Ds"), cancellationToken, representedTaxId, forceRefresh);

    /// <summary>Lista las actividades del emisor (<c>FEXGetPARAM_Actividades</c>); los ids vienen con 6 dígitos.</summary>
    /// <param name="representedTaxId">CUIT representado; por defecto, el de la configuración.</param>
    /// <param name="forceRefresh">Si es <see langword="true"/>, pide un ticket nuevo.</param>
    /// <param name="cancellationToken">Cancelación del llamador.</param>
    /// <returns>El catálogo.</returns>
    public Task<IReadOnlyList<WsfexCatalogEntry>> GetActivitiesAsync(long? representedTaxId = null, bool forceRefresh = false, CancellationToken cancellationToken = default) =>
        CatalogReadAsync(WsfexRequestBuilder.ActivitiesOperation, WsfexResponseMapper.Activities, cancellationToken, representedTaxId, forceRefresh);

    /// <summary>Consulta la cotización de una moneda (<c>FEXGetPARAM_Ctz</c>). En homologación ARCA responde una cotización de prueba.</summary>
    /// <param name="currencyId">Id de moneda de ARCA (por ejemplo <c>DOL</c>).</param>
    /// <param name="date">Fecha de la cotización; si se omite, ARCA informa la última.</param>
    /// <param name="representedTaxId">CUIT representado; por defecto, el de la configuración.</param>
    /// <param name="forceRefresh">Si es <see langword="true"/>, pide un ticket nuevo.</param>
    /// <param name="cancellationToken">Cancelación del llamador.</param>
    /// <returns>La cotización exacta y su fecha.</returns>
    /// <exception cref="ArgumentException">Si <paramref name="currencyId"/> está vacío (no se llama a ARCA).</exception>
    /// <exception cref="ArcaInvalidSoapResponseException">Si la cotización o su fecha no son válidas.</exception>
    public Task<WsfexExchangeRate> GetExchangeRateAsync(string currencyId, DateOnly? date = null, long? representedTaxId = null, bool forceRefresh = false, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(currencyId);
        return ReadAsync(
            WsfexRequestBuilder.ExchangeRateOperation,
            forceRefresh,
            [],
            WsfexRequestBuilder.ExchangeRate(currencyId, date),
            result =>
            {
                WsfexResponseMapper.ThrowIfErrors(result, WsfexRequestBuilder.ExchangeRateOperation);
                return WsfexResponseMapper.ExchangeRate(result, currencyId);
            },
            cancellationToken,
            representedTaxId);
    }

    /// <summary>Consulta si existe un permiso de embarque para un destino (<c>FEXCheck_Permiso</c>).</summary>
    /// <param name="permitId">Id del permiso.</param>
    /// <param name="destination">Código de país de destino de la mercadería.</param>
    /// <param name="representedTaxId">CUIT representado; por defecto, el de la configuración.</param>
    /// <param name="forceRefresh">Si es <see langword="true"/>, pide un ticket nuevo.</param>
    /// <param name="cancellationToken">Cancelación del llamador.</param>
    /// <returns><see langword="true"/> si ARCA responde <c>OK</c>; <see langword="false"/> si responde <c>NO</c>.</returns>
    /// <exception cref="ArgumentException">Si <paramref name="permitId"/> está vacío (no se llama a ARCA).</exception>
    /// <exception cref="ArcaInvalidSoapResponseException">Si el estado informado no es <c>OK</c> ni <c>NO</c>.</exception>
    public Task<bool> CheckPermitAsync(string permitId, int destination, long? representedTaxId = null, bool forceRefresh = false, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(permitId);
        return ReadAsync(
            WsfexRequestBuilder.PermitCheckOperation,
            forceRefresh,
            [],
            WsfexRequestBuilder.PermitCheck(permitId, destination),
            result =>
            {
                WsfexResponseMapper.ThrowIfErrors(result, WsfexRequestBuilder.PermitCheckOperation);
                return WsfexResponseMapper.PermitStatus(result);
            },
            cancellationToken,
            representedTaxId);
    }

    private Task<IReadOnlyList<T>> CatalogReadAsync<T>(string operation, Func<XElement, IReadOnlyList<T>> map, CancellationToken cancellationToken, long? taxId, bool forceRefresh) =>
        ReadAsync(
            operation,
            forceRefresh,
            [],
            [],
            result =>
            {
                WsfexResponseMapper.ThrowIfErrors(result, operation);
                return map(result);
            },
            cancellationToken,
            taxId);

    // Lectura autenticada: ante un rechazo de autenticación (1000/1001 o su texto) se repite UNA vez con un ticket nuevo.
    private Task<T> ReadAsync<T>(string operation, bool forceRefresh, XElement[] authExtras, object?[] content, Func<XElement, T> map, CancellationToken cancellationToken, long? taxId) =>
        ArcaAuthentication.ExecuteWithRecoveryAsync(
            ArcaService.Wsfex,
            operation,
            forceRefresh,
            async force =>
            {
                if (force && !forceRefresh)
                {
                    LogRetry(_logger, operation);
                }

                return map(await CallAsync(operation, force, authExtras, content, cancellationToken, taxId).ConfigureAwait(false));
            });

    // Punto de entrada común de toda operación autenticada: arma Auth, envía y desenvuelve {op}Result (la autorización lo reutiliza).
    private async Task<XElement> CallAsync(string operation, bool forceRefresh, XElement[] authExtras, object?[] content, CancellationToken cancellationToken, long? taxId)
    {
        var ticket = await _wsaa.GetTicketAsync(ArcaService.Wsfex, forceRefresh, cancellationToken).ConfigureAwait(false);
        var request = WsfexRequestBuilder.Operation(operation, ticket, taxId ?? _taxId, authExtras, content);
        var response = await _transport.PostAsync(_url, ArcaService.Wsfex, request, cancellationToken).ConfigureAwait(false);
        return WsfexResponseMapper.Result(response, operation);
    }

    [LoggerMessage(EventId = 22, Level = LogLevel.Warning, Message = "Retrying WSFEX read {Operation} once with a fresh ticket after an authentication rejection")]
    private static partial void LogRetry(ILogger logger, string operation);
}
