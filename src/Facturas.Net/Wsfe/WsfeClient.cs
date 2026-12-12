using System.Globalization;
using System.Xml.Linq;
using Facturas.Net.Internal;
using Microsoft.Extensions.Logging;

namespace Facturas.Net;

/// <summary>
/// Cliente crudo de WSFEv1 (facturación electrónica, SOAP 1.2). Cada método corresponde a una operación del servicio y devuelve lo que
/// informa ARCA sin clasificar resultados fiscales. Las lecturas se recuperan una vez de un rechazo de autenticación (reintento con un
/// ticket nuevo); <see cref="AuthorizeAsync"/> y los fallos de transporte nunca se reintentan.
/// </summary>
public sealed partial class WsfeClient
{
    private const string FeDummy = "FEDummy";
    internal const string LastAuthorized = "FECompUltimoAutorizado";
    internal const string VoucherQuery = "FECompConsultar";
    private const string SalesPointsOperation = "FEParamGetPtosVenta";
    private const string VoucherTypesOperation = "FEParamGetTiposCbte";
    private const string DocumentTypesOperation = "FEParamGetTiposDoc";
    private const string ConceptTypesOperation = "FEParamGetTiposConcepto";
    private const string CurrencyTypesOperation = "FEParamGetTiposMonedas";
    private const string VatRatesOperation = "FEParamGetTiposIva";
    private const string TaxTypesOperation = "FEParamGetTiposTributos";
    private const string OptionalTypesOperation = "FEParamGetTiposOpcional";
    private const string ActivitiesOperation = "FEParamGetActividades";
    private const string ReceiverVatConditionsOperation = "FEParamGetCondicionIvaReceptor";
    private const string QuotationOperation = "FEParamGetCotizacion";
    private const string AuthorizeOperation = "FECAESolicitar";

    private readonly WsaaClient _wsaa;
    private readonly ILogger _logger;
    private readonly SoapTransport _transport;
    private readonly Uri _url;
    private readonly long _taxId;

    /// <summary>Crea el cliente. Valida <paramref name="options"/> (y recorta sus espacios).</summary>
    /// <param name="httpClientFactory">Fábrica de clientes HTTP con la que se llama a WSFE.</param>
    /// <param name="options">Configuración de ARCA; <see cref="ArcaOptions.TaxId"/> es el CUIT que se envía en <c>Auth</c>.</param>
    /// <param name="wsaa">Cliente de WSAA que provee los tickets.</param>
    /// <param name="timeProvider">Fuente de tiempo.</param>
    /// <param name="logger">Logger.</param>
    /// <exception cref="ArcaConfigurationException">Si la configuración es inválida.</exception>
    public WsfeClient(IHttpClientFactory httpClientFactory, ArcaOptions options, WsaaClient wsaa, TimeProvider timeProvider, ILogger<WsfeClient> logger)
    {
        ArgumentNullException.ThrowIfNull(httpClientFactory);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);
        options.Validate();
        _wsaa = wsaa ?? throw new ArgumentNullException(nameof(wsaa));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _transport = new SoapTransport(httpClientFactory, options.Timeout, logger);
        _url = ArcaEndpoints.GetUrl(ArcaService.Wsfe, options.Environment!.Value);
        _taxId = long.Parse(options.TaxId, CultureInfo.InvariantCulture);
    }

    /// <summary>Consulta el estado de los servidores (<c>FEDummy</c>). No requiere autenticación.</summary>
    /// <param name="cancellationToken">Cancelación del llamador.</param>
    /// <returns>El estado de aplicación, base de datos y autenticación.</returns>
    /// <exception cref="ArcaTransportException">Si falla el transporte.</exception>
    public async Task<WsfeServerStatus> GetServerStatusAsync(CancellationToken cancellationToken = default)
    {
        var result = await CallAsync(FeDummy, forceRefresh: false, authenticated: false, [], cancellationToken).ConfigureAwait(false);
        return WsfeResponseMapper.ServerStatus(result);
    }

    /// <summary>Devuelve el próximo número de comprobante: el último autorizado (<c>FECompUltimoAutorizado</c>) más uno.</summary>
    /// <param name="salesPoint">Punto de venta.</param>
    /// <param name="voucherType">Tipo de comprobante.</param>
    /// <param name="forceRefresh">Si es <see langword="true"/>, pide un ticket nuevo.</param>
    /// <param name="cancellationToken">Cancelación del llamador.</param>
    /// <returns>El número siguiente al último autorizado.</returns>
    /// <exception cref="ArcaInvalidSoapResponseException">Si el número informado no es un entero válido.</exception>
    /// <exception cref="ArcaServiceException">Si ARCA informa errores.</exception>
    /// <exception cref="ArcaAuthenticationException">Si ARCA rechaza el ticket incluso tras renovarlo.</exception>
    public Task<long> GetNextVoucherNumberAsync(int salesPoint, int voucherType, bool forceRefresh = false, CancellationToken cancellationToken = default) =>
        NextVoucherNumberAsync(salesPoint, voucherType, null, forceRefresh, cancellationToken);

    // Igual que la pública, pero con el CUIT del Auth indicado (el representado) en lugar del del cliente.
    internal Task<long> NextVoucherNumberAsync(int salesPoint, int voucherType, long? representedTaxId, bool forceRefresh, CancellationToken cancellationToken) =>
        ReadAsync(
            LastAuthorized,
            forceRefresh,
            [WsfeRequestBuilder.Element("PtoVta", salesPoint), WsfeRequestBuilder.Element("CbteTipo", voucherType)],
            result =>
            {
                WsfeResponseMapper.ThrowIfErrors(result, LastAuthorized);
                return WsfeResponseMapper.NextVoucherNumber(result);
            },
            cancellationToken,
            representedTaxId);

    /// <summary>Consulta un comprobante (<c>FECompConsultar</c>).</summary>
    /// <param name="salesPoint">Punto de venta.</param>
    /// <param name="voucherType">Tipo de comprobante.</param>
    /// <param name="number">Número de comprobante.</param>
    /// <param name="forceRefresh">Si es <see langword="true"/>, pide un ticket nuevo.</param>
    /// <param name="cancellationToken">Cancelación del llamador.</param>
    /// <returns>El comprobante, o <see langword="null"/> si ARCA informa que no existe (todos los errores son 602).</returns>
    /// <exception cref="ArcaServiceException">Si ARCA informa otros errores o no devuelve el comprobante.</exception>
    /// <exception cref="ArcaInvalidSoapResponseException">Si los números de la respuesta son inválidos.</exception>
    public Task<WsfeVoucherInfo?> LookupVoucherAsync(int salesPoint, int voucherType, long number, bool forceRefresh = false, CancellationToken cancellationToken = default) =>
        QueryVoucherAsync(salesPoint, voucherType, number, null, forceRefresh, cancellationToken);

    // Igual que la pública, pero con el CUIT del Auth indicado (el representado) en lugar del del cliente.
    internal Task<WsfeVoucherInfo?> QueryVoucherAsync(int salesPoint, int voucherType, long number, long? representedTaxId, bool forceRefresh, CancellationToken cancellationToken) =>
        ReadAsync(
            VoucherQuery,
            forceRefresh,
            [WsfeRequestBuilder.VoucherQuery(salesPoint, voucherType, number)],
            result =>
            {
                var errors = WsfeResponseMapper.Errors(result);
                if (WsfeResponseMapper.AreAllNotFound(errors))
                {
                    return null;
                }

                if (errors.Count > 0)
                {
                    throw WsfeResponseMapper.ServiceError(VoucherQuery, errors);
                }

                return WsfeResponseMapper.Voucher(SoapTransport.Child(result, "ResultGet"))
                    ?? throw new ArcaServiceException("WSFE did not return the consulted voucher", null, ArcaService.Wsfe, VoucherQuery, []);
            },
            cancellationToken,
            representedTaxId);

    /// <summary>Lista los puntos de venta habilitados (<c>FEParamGetPtosVenta</c>). El error 602 (sin resultados) es una lista vacía.</summary>
    /// <param name="forceRefresh">Si es <see langword="true"/>, pide un ticket nuevo.</param>
    /// <param name="cancellationToken">Cancelación del llamador.</param>
    /// <returns>Los puntos de venta.</returns>
    public Task<IReadOnlyList<WsfeSalesPoint>> GetSalesPointsAsync(bool forceRefresh = false, CancellationToken cancellationToken = default) =>
        ReadAsync(
            SalesPointsOperation,
            forceRefresh,
            [],
            result =>
            {
                var errors = WsfeResponseMapper.Errors(result);
                if (WsfeResponseMapper.AreAllNotFound(errors))
                {
                    return [];
                }

                WsfeResponseMapper.ThrowIfErrors(result, SalesPointsOperation);
                return WsfeResponseMapper.SalesPoints(result);
            },
            cancellationToken);

    /// <summary>Lista los tipos de comprobante (<c>FEParamGetTiposCbte</c>).</summary>
    /// <param name="forceRefresh">Si es <see langword="true"/>, pide un ticket nuevo.</param>
    /// <param name="cancellationToken">Cancelación del llamador.</param>
    /// <returns>El catálogo.</returns>
    public Task<IReadOnlyList<WsfeCatalogEntry>> GetVoucherTypesAsync(bool forceRefresh = false, CancellationToken cancellationToken = default) =>
        CatalogAsync(VoucherTypesOperation, "CbteTipo", forceRefresh, cancellationToken);

    /// <summary>Lista los tipos de documento (<c>FEParamGetTiposDoc</c>).</summary>
    /// <param name="forceRefresh">Si es <see langword="true"/>, pide un ticket nuevo.</param>
    /// <param name="cancellationToken">Cancelación del llamador.</param>
    /// <returns>El catálogo.</returns>
    public Task<IReadOnlyList<WsfeCatalogEntry>> GetDocumentTypesAsync(bool forceRefresh = false, CancellationToken cancellationToken = default) =>
        CatalogAsync(DocumentTypesOperation, "DocTipo", forceRefresh, cancellationToken);

    /// <summary>Lista los tipos de concepto (<c>FEParamGetTiposConcepto</c>).</summary>
    /// <param name="forceRefresh">Si es <see langword="true"/>, pide un ticket nuevo.</param>
    /// <param name="cancellationToken">Cancelación del llamador.</param>
    /// <returns>El catálogo.</returns>
    public Task<IReadOnlyList<WsfeCatalogEntry>> GetConceptTypesAsync(bool forceRefresh = false, CancellationToken cancellationToken = default) =>
        CatalogAsync(ConceptTypesOperation, "ConceptoTipo", forceRefresh, cancellationToken);

    /// <summary>Lista las alícuotas de IVA (<c>FEParamGetTiposIva</c>).</summary>
    /// <param name="forceRefresh">Si es <see langword="true"/>, pide un ticket nuevo.</param>
    /// <param name="cancellationToken">Cancelación del llamador.</param>
    /// <returns>El catálogo.</returns>
    public Task<IReadOnlyList<WsfeCatalogEntry>> GetVatRatesAsync(bool forceRefresh = false, CancellationToken cancellationToken = default) =>
        CatalogAsync(VatRatesOperation, "IvaTipo", forceRefresh, cancellationToken);

    /// <summary>Lista los tipos de tributo (<c>FEParamGetTiposTributos</c>).</summary>
    /// <param name="forceRefresh">Si es <see langword="true"/>, pide un ticket nuevo.</param>
    /// <param name="cancellationToken">Cancelación del llamador.</param>
    /// <returns>El catálogo.</returns>
    public Task<IReadOnlyList<WsfeCatalogEntry>> GetTaxTypesAsync(bool forceRefresh = false, CancellationToken cancellationToken = default) =>
        CatalogAsync(TaxTypesOperation, "TributoTipo", forceRefresh, cancellationToken);

    /// <summary>Lista los tipos de campos opcionales (<c>FEParamGetTiposOpcional</c>).</summary>
    /// <param name="forceRefresh">Si es <see langword="true"/>, pide un ticket nuevo.</param>
    /// <param name="cancellationToken">Cancelación del llamador.</param>
    /// <returns>El catálogo.</returns>
    public Task<IReadOnlyList<WsfeCatalogEntry>> GetOptionalTypesAsync(bool forceRefresh = false, CancellationToken cancellationToken = default) =>
        CatalogAsync(OptionalTypesOperation, "OpcionalTipo", forceRefresh, cancellationToken);

    /// <summary>Lista las monedas (<c>FEParamGetTiposMonedas</c>).</summary>
    /// <param name="forceRefresh">Si es <see langword="true"/>, pide un ticket nuevo.</param>
    /// <param name="cancellationToken">Cancelación del llamador.</param>
    /// <returns>Las monedas, con ids de ARCA.</returns>
    public Task<IReadOnlyList<WsfeCurrencyType>> GetCurrencyTypesAsync(bool forceRefresh = false, CancellationToken cancellationToken = default) =>
        ReadAsync(
            CurrencyTypesOperation,
            forceRefresh,
            [],
            result =>
            {
                WsfeResponseMapper.ThrowIfErrors(result, CurrencyTypesOperation);
                return WsfeResponseMapper.Currencies(result);
            },
            cancellationToken);

    /// <summary>Lista las actividades del emisor (<c>FEParamGetActividades</c>).</summary>
    /// <param name="forceRefresh">Si es <see langword="true"/>, pide un ticket nuevo.</param>
    /// <param name="cancellationToken">Cancelación del llamador.</param>
    /// <returns>Las actividades.</returns>
    public Task<IReadOnlyList<WsfeActivityType>> GetActivitiesAsync(bool forceRefresh = false, CancellationToken cancellationToken = default) =>
        ReadAsync(
            ActivitiesOperation,
            forceRefresh,
            [],
            result =>
            {
                WsfeResponseMapper.ThrowIfErrors(result, ActivitiesOperation);
                return WsfeResponseMapper.Activities(result);
            },
            cancellationToken);

    /// <summary>Lista las condiciones frente al IVA del receptor (<c>FEParamGetCondicionIvaReceptor</c>).</summary>
    /// <param name="voucherClass">Clase de comprobante (<c>A</c>, <c>B</c>, <c>C</c>) para filtrar; <see langword="null"/> las trae todas.</param>
    /// <param name="forceRefresh">Si es <see langword="true"/>, pide un ticket nuevo.</param>
    /// <param name="cancellationToken">Cancelación del llamador.</param>
    /// <returns>Las condiciones.</returns>
    public Task<IReadOnlyList<WsfeReceiverVatCondition>> GetReceiverVatConditionsAsync(string? voucherClass = null, bool forceRefresh = false, CancellationToken cancellationToken = default) =>
        ReadAsync(
            ReceiverVatConditionsOperation,
            forceRefresh,
            voucherClass is null ? [] : [WsfeRequestBuilder.Element("ClaseCmp", voucherClass)],
            result =>
            {
                WsfeResponseMapper.ThrowIfErrors(result, ReceiverVatConditionsOperation);
                return WsfeResponseMapper.ReceiverVatConditions(result);
            },
            cancellationToken);

    /// <summary>Consulta la cotización de una moneda (<c>FEParamGetCotizacion</c>).</summary>
    /// <param name="currencyId">Id de moneda de ARCA (por ejemplo <c>DOL</c>).</param>
    /// <param name="forceRefresh">Si es <see langword="true"/>, pide un ticket nuevo.</param>
    /// <param name="cancellationToken">Cancelación del llamador.</param>
    /// <returns>La cotización.</returns>
    public Task<WsfeQuotation> GetQuotationAsync(string currencyId, bool forceRefresh = false, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(currencyId);
        return ReadAsync(
            QuotationOperation,
            forceRefresh,
            [WsfeRequestBuilder.Element("MonId", currencyId)],
            result =>
            {
                WsfeResponseMapper.ThrowIfErrors(result, QuotationOperation);
                return WsfeResponseMapper.Quotation(result);
            },
            cancellationToken);
    }

    /// <summary>
    /// Solicita el CAE de un comprobante (<c>FECAESolicitar</c>). Nunca se reintenta y no se recupera de errores de autenticación.
    /// Devuelve la respuesta tal como la informa ARCA: los rechazos y los errores viajan en los datos.
    /// </summary>
    /// <param name="voucher">Comprobante; los importes van en centavos.</param>
    /// <param name="forceRefresh">Si es <see langword="true"/>, pide un ticket nuevo.</param>
    /// <param name="cancellationToken">Cancelación del llamador.</param>
    /// <returns>La respuesta parseada.</returns>
    /// <exception cref="ArcaTransportException">Si falla el transporte; <see cref="ArcaTransportException.RequestMayHaveBeenSent"/> indica si ARCA pudo recibirlo.</exception>
    /// <exception cref="ArcaSoapFaultException">Si ARCA responde con un fault.</exception>
    /// <exception cref="ArcaInvalidSoapResponseException">Si la respuesta no se puede interpretar.</exception>
    public Task<WsfeAuthorizationResponse> AuthorizeAsync(WsfeVoucher voucher, bool forceRefresh = false, CancellationToken cancellationToken = default) =>
        RequestAuthorizationAsync(voucher, null, forceRefresh, cancellationToken);

    // Igual que la pública, pero con el CUIT del Auth indicado (el representado) en lugar del del cliente.
    internal async Task<WsfeAuthorizationResponse> RequestAuthorizationAsync(WsfeVoucher voucher, long? representedTaxId, bool forceRefresh, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(voucher);
        var result = await CallAsync(AuthorizeOperation, forceRefresh, authenticated: true, [WsfeRequestBuilder.AuthorizeRequest(voucher)], cancellationToken, representedTaxId).ConfigureAwait(false);
        return WsfeResponseMapper.Authorization(result);
    }

    private Task<IReadOnlyList<WsfeCatalogEntry>> CatalogAsync(string operation, string itemName, bool forceRefresh, CancellationToken cancellationToken) =>
        ReadAsync(
            operation,
            forceRefresh,
            [],
            result =>
            {
                WsfeResponseMapper.ThrowIfErrors(result, operation);
                return WsfeResponseMapper.Catalog(result, itemName);
            },
            cancellationToken);

    // Lectura autenticada: ante un rechazo de autenticación (600/601 o su texto) se repite UNA vez con un ticket nuevo.
    private Task<T> ReadAsync<T>(string operation, bool forceRefresh, XElement[] parameters, Func<XElement, T> map, CancellationToken cancellationToken, long? taxId = null) =>
        ArcaAuthentication.ExecuteWithRecoveryAsync(
            ArcaService.Wsfe,
            operation,
            forceRefresh,
            async force =>
            {
                if (force && !forceRefresh)
                {
                    LogRetry(_logger, operation);
                }

                var result = await CallAsync(operation, force, authenticated: true, parameters, cancellationToken, taxId).ConfigureAwait(false);
                return map(result);
            });

    private async Task<XElement> CallAsync(string operation, bool forceRefresh, bool authenticated, XElement[] parameters, CancellationToken cancellationToken, long? taxId = null)
    {
        var content = new List<object>(parameters.Length + 1);
        if (authenticated)
        {
            var ticket = await _wsaa.GetTicketAsync(ArcaService.Wsfe, forceRefresh, cancellationToken).ConfigureAwait(false);
            content.Add(WsfeRequestBuilder.Auth(ticket, taxId ?? _taxId));
        }

        content.AddRange(parameters);
        var response = await _transport.PostAsync(_url, ArcaService.Wsfe, WsfeRequestBuilder.Operation(operation, [.. content]), cancellationToken).ConfigureAwait(false);
        return WsfeResponseMapper.Result(response, operation);
    }

    [LoggerMessage(EventId = 20, Level = LogLevel.Warning, Message = "Retrying WSFE read {Operation} once with a fresh ticket after an authentication rejection")]
    private static partial void LogRetry(ILogger logger, string operation);
}
