using Facturas.Net.Internal;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Facturas.Net;

/// <summary>
/// Punto de entrada del SDK: expone el cliente crudo de WSFE (<see cref="Wsfe"/>) y el de WSMTXCA (<see cref="Wsmtxca"/>), el de WSFEX (<see cref="Wsfex"/>), el padrón (<see cref="Padron"/>), la vista previa de una emisión
/// (<see cref="Preview(IssueRequest, IssuanceService)"/>), que no hace I/O, y la emisión (<see cref="IssueAsync(IssueRequest, IssueOptions?, CancellationToken)"/>) con sus consultas.
/// </summary>
public sealed class ArcaClient
{
    /// <summary>Nombre del <see cref="HttpClient"/> que se pide a la <see cref="IHttpClientFactory"/> en cada request a ARCA.</summary>
    public const string HttpClientName = "Facturas.Net";

    private readonly TimeProvider _timeProvider;
    private readonly IssueEngine _engine;
    private readonly ExportEngine _export;
    private readonly ILogger _logger;

    /// <summary>Crea el cliente. Valida <paramref name="options"/> (y recorta sus espacios).</summary>
    /// <param name="httpClientFactory">Fábrica de clientes HTTP con la que se llama a ARCA.</param>
    /// <param name="options">Configuración de ARCA.</param>
    /// <param name="timeProvider">Fuente de tiempo; por defecto, el reloj del sistema.</param>
    /// <param name="loggerFactory">Fábrica de loggers; por defecto, sin logging.</param>
    /// <param name="tokenCache">Caché de tickets de WSAA; por defecto, una en memoria.</param>
    /// <param name="store">Store de idempotencia; es obligatorio para emitir con <see cref="IssueOptions.IdempotencyKey"/>.</param>
    /// <exception cref="ArcaConfigurationException">Si la configuración es inválida.</exception>
    public ArcaClient(
        IHttpClientFactory httpClientFactory,
        ArcaOptions options,
        TimeProvider? timeProvider = null,
        ILoggerFactory? loggerFactory = null,
        ITokenCache? tokenCache = null,
        IIdempotencyStore? store = null)
        : this(httpClientFactory, options, timeProvider, loggerFactory, tokenCache, store, localState: null)
    {
    }

    // Costura interna: el estado en proceso del emisor sin store (lock y marcador de ids de WSFEX). Por defecto es compartido por todo el proceso; los tests pasan uno propio.
    internal ArcaClient(
        IHttpClientFactory httpClientFactory,
        ArcaOptions options,
        TimeProvider? timeProvider,
        ILoggerFactory? loggerFactory,
        ITokenCache? tokenCache,
        IIdempotencyStore? store,
        IIdempotencyStore? localState)
    {
        ArgumentNullException.ThrowIfNull(httpClientFactory);
        ArgumentNullException.ThrowIfNull(options);
        _timeProvider = timeProvider ?? TimeProvider.System;
        loggerFactory ??= NullLoggerFactory.Instance;
        _logger = loggerFactory.CreateLogger<ArcaClient>();
        var wsaa = new WsaaClient(httpClientFactory, options, tokenCache ?? new InMemoryTokenCache(), _timeProvider, loggerFactory.CreateLogger<WsaaClient>());
        Wsfe = new WsfeClient(httpClientFactory, options, wsaa, _timeProvider, loggerFactory.CreateLogger<WsfeClient>());
        Wsmtxca = new WsmtxcaClient(httpClientFactory, options, wsaa, _timeProvider, loggerFactory.CreateLogger<WsmtxcaClient>());
        Wsfex = new WsfexClient(httpClientFactory, options, wsaa, _timeProvider, loggerFactory.CreateLogger<WsfexClient>());
        Padron = new PadronClient(httpClientFactory, options, wsaa, _timeProvider, loggerFactory.CreateLogger<PadronClient>());
        _engine = new IssueEngine(Wsfe, Wsmtxca, store, options.Environment!.Value, options.TaxId, _timeProvider, loggerFactory.CreateLogger<IssueEngine>());
        _export = new ExportEngine(Wsfex, store, options.Environment!.Value, options.TaxId, _timeProvider, loggerFactory.CreateLogger<ExportEngine>(), localState);
    }

    /// <summary>Cliente crudo de WSFEv1.</summary>
    public WsfeClient Wsfe { get; }

    /// <summary>Cliente crudo de WSMTXCA (facturación con detalle de ítems); comparte los tickets de WSAA con el resto del cliente.</summary>
    public WsmtxcaClient Wsmtxca { get; }

    /// <summary>Cliente crudo de WSFEXv1 (facturación de exportación); siempre disponible y comparte los tickets de WSAA con el resto del cliente.</summary>
    public WsfexClient Wsfex { get; }

    /// <summary>Cliente del padrón de contribuyentes (A5 y A13); comparte los tickets de WSAA con el resto del cliente.</summary>
    public PadronClient Padron { get; }

    /// <summary>
    /// Calcula, sin ninguna llamada de red, el comprobante que se enviaría para <paramref name="request"/>: clase, tipo, importes y
    /// cabecera. Valida igual que la emisión, incluida la ventana de fechas de ARCA.
    /// </summary>
    /// <param name="request">Pedido de emisión.</param>
    /// <param name="service">Servicio por el que se emitiría; con WSMTXCA la vista previa incluye el request con sus líneas.</param>
    /// <returns>La vista previa; el número de comprobante queda en 0 porque se asigna al emitir.</returns>
    /// <exception cref="ArcaValidationException">Si el pedido es inválido.</exception>
    public IssuePreview Preview(IssueRequest request, IssuanceService service = IssuanceService.Wsfe)
    {
        ArgumentNullException.ThrowIfNull(request);
        var derived = _engine.PrepareInvoice(request, service);
        var voucher = derived.Voucher;
        return new IssuePreview(derived.VoucherClass, (VoucherType)voucher.VoucherType, voucher.VoucherDate, FiscalHeader.From(voucher), derived.Amounts, voucher)
        {
            Service = service,
            WsmtxcaRequest = derived.ToWsmtxca(),
        };
    }

    /// <summary>
    /// Calcula, sin ninguna llamada de red, la factura E que se enviaría a WSFEX para <paramref name="request"/>: tipo 19, importes y cabecera.
    /// Valida igual que la emisión, incluida la ventana de fechas de exportación. No admite opciones: el servicio es siempre WSFEX y el número
    /// se asigna al emitir.
    /// </summary>
    /// <param name="request">Pedido de factura E.</param>
    /// <returns>La vista previa, con el comprobante que se enviaría (sin id de request ni número).</returns>
    /// <exception cref="ArcaValidationException">Si el pedido es inválido o su fecha está fuera de la ventana.</exception>
    public ExportPreview Preview(ExportIssueRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var today = FiscalClock.Today(_timeProvider);
        var prepared = ExportDerivation.Derive(request, today);
        ExportDerivation.AssertWindow(prepared.Voucher, today);
        return ExportPreviews.From(prepared);
    }

    /// <summary>Ventana de fechas que ARCA acepta hoy (en Argentina) para un comprobante WSFE del <paramref name="concept"/> indicado.</summary>
    /// <param name="concept">Concepto; por defecto productos.</param>
    /// <exception cref="ArcaValidationException">Si el concepto no está definido.</exception>
    public VoucherDateWindow GetDateWindow(Concept concept = Concept.Products) =>
        VoucherDateWindow.For(concept, FiscalClock.Today(_timeProvider));

    /// <summary>Ventana de fechas que ARCA acepta hoy (en Argentina) para un tipo de comprobante concreto, que en WSFE se estrecha para las FCE.</summary>
    /// <param name="voucherType">Tipo de comprobante.</param>
    /// <param name="concept">Concepto; por defecto productos.</param>
    /// <param name="service">Servicio por el que se autoriza; por defecto WSFE.</param>
    /// <exception cref="ArcaValidationException">Si el tipo, el concepto o el servicio no son válidos.</exception>
    public VoucherDateWindow GetDateWindow(VoucherType voucherType, Concept concept = Concept.Products, IssuanceService service = IssuanceService.Wsfe) =>
        VoucherDateWindow.For(voucherType, concept, FiscalClock.Today(_timeProvider), service);

    /// <summary>
    /// Emite un comprobante por WSFE. Valida y deriva el comprobante antes de cualquier llamada que escriba en ARCA, lee el siguiente número,
    /// envía <c>FECAESolicitar</c> una sola vez (salvo un único reenvío tras un ticket rechazado) y, si la respuesta no es concluyente, la
    /// reconcilia consultando el número. Con <see cref="IssueOptions.IdempotencyKey"/> reserva el número en el store antes de enviar, así que
    /// repetir la llamada con la misma clave y el mismo pedido nunca autoriza dos veces.
    /// </summary>
    /// <param name="request">Pedido de emisión.</param>
    /// <param name="options">Opciones; por defecto, sin clave.</param>
    /// <param name="cancellationToken">
    /// Cancelación. Antes de despachar <c>FECAESolicitar</c> lanza <see cref="OperationCanceledException"/> y no reserva nada; después de despacharlo
    /// el resultado es <see cref="IssueResult.Indeterminate"/> con consulta <see cref="IndeterminateLookup.Aborted"/>.
    /// </param>
    /// <returns>El resultado fiscal: autorizado, rechazado, indeterminado o conflicto. Los resultados se devuelven, no se lanzan.</returns>
    /// <exception cref="ArcaValidationException">Si el pedido o las opciones son inválidos, o la clave se reusó con otro pedido (<see cref="ArcaValidationCodes.IdempotencyMismatch"/>).</exception>
    /// <exception cref="ArcaConfigurationException">Si hay clave pero no store, o el store falla o tiene un registro corrupto.</exception>
    /// <exception cref="ArcaLockTimeoutException">Si el lock de la numeración siguió tomado más allá del tiempo de espera.</exception>
    public Task<IssueResult> IssueAsync(IssueRequest request, IssueOptions? options = null, CancellationToken cancellationToken = default) =>
        ArcaInstrumentation.TraceAsync(_logger, () => _engine.IssueAsync(request, options, cancellationToken));

    /// <summary>
    /// Resuelve una reserva durable consultando ARCA. <b>Nunca</b> emite: no envía <c>FECAESolicitar</c> ni asigna un número, solo lee el número reservado
    /// con <c>FECompConsultar</c>. Toma el mismo lock de numeración que <see cref="IssueAsync(IssueRequest, IssueOptions?, CancellationToken)"/> para no leer una reserva que otra llamada está reescribiendo.
    /// </summary>
    /// <param name="idempotencyKey">Clave de idempotencia de la emisión (1 a 255 caracteres).</param>
    /// <param name="options">Opciones; por defecto, las del cliente.</param>
    /// <param name="cancellationToken">Cancelación; solo corta la espera del lock y la consulta (lanza <see cref="OperationCanceledException"/>).</param>
    /// <returns>
    /// <see cref="IssueResult.Authorized"/> (con <see cref="IssueResult.Authorized.RecoveredByMatch"/>) si el comprobante del número es el de la reserva;
    /// <see cref="IssueResult.Conflict"/> si es otro; <see cref="IssueResult.Indeterminate"/> si el número está vacío, la consulta falló o la clave fue
    /// desplazada. Nunca devuelve <see cref="IssueResult.Rejected"/>: un rechazo se informa como el estado del número en ARCA.
    /// </returns>
    /// <exception cref="ArcaValidationException">Si la clave u opciones son inválidas, no existe la reserva (<see cref="ArcaValidationCodes.ReservationNotFound"/>) o pertenece a otro contribuyente representado (<see cref="ArcaValidationCodes.IdempotencyMismatch"/>).</exception>
    /// <exception cref="ArcaConfigurationException">Si no hay store, o el store falla o tiene un registro corrupto.</exception>
    /// <exception cref="ArcaLockTimeoutException">Si el lock de la numeración siguió tomado más allá del tiempo de espera.</exception>
    public Task<IssueResult> RecoverAsync(string idempotencyKey, RecoverOptions? options = null, CancellationToken cancellationToken = default) =>
        ArcaInstrumentation.TraceAsync(_logger, () => _engine.RecoverAsync(idempotencyKey, options, cancellationToken));

    /// <summary>Consulta un comprobante (<c>FECompConsultar</c>).</summary>
    /// <param name="coordinates">Punto de venta, tipo y número.</param>
    /// <param name="options">Opciones; por defecto, el CUIT del cliente.</param>
    /// <param name="cancellationToken">Cancelación del llamador.</param>
    /// <returns>El comprobante, o <see langword="null"/> si ARCA no lo tiene.</returns>
    /// <exception cref="ArcaValidationException">Si las coordenadas o las opciones son inválidas.</exception>
    /// <exception cref="ArcaServiceException">Si ARCA informa errores o responde otras coordenadas.</exception>
    public Task<VoucherSummary?> LookupAsync(VoucherCoordinates coordinates, LookupOptions? options = null, CancellationToken cancellationToken = default) =>
        _engine.LookupAsync(coordinates, options, cancellationToken);

    /// <summary>
    /// Devuelve el número del último comprobante que ARCA autorizó para un punto de venta y un tipo. Los tipos 19, 20 y 21 (exportación) se consultan
    /// por WSFEX; el resto, por WSFE o WSMTXCA según <see cref="LookupOptions.Service"/>.
    /// </summary>
    /// <param name="salesPoint">Punto de venta.</param>
    /// <param name="voucherType">Tipo de comprobante.</param>
    /// <param name="options">Opciones; por defecto, el CUIT del cliente.</param>
    /// <param name="cancellationToken">Cancelación del llamador.</param>
    /// <returns>El número, o 0 si nunca se autorizó uno.</returns>
    /// <exception cref="ArcaValidationException">Si el punto de venta, el tipo o las opciones son inválidos.</exception>
    public Task<long> LastAuthorizedAsync(int salesPoint, VoucherType voucherType, LookupOptions? options = null, CancellationToken cancellationToken = default) =>
        ExportEngine.IsExportType((int)voucherType)
            ? _export.LastAuthorizedAsync(salesPoint, voucherType, options, cancellationToken)
            : _engine.LastAuthorizedAsync(salesPoint, voucherType, options, cancellationToken);

    /// <summary>
    /// Emite una factura de exportación (tipo 19) por WSFEX. Valida y deriva el comprobante antes de cualquier llamada que escriba en ARCA, lee el
    /// siguiente número y el siguiente id de request bajo un lock por emisor, envía <c>FEXAuthorize</c> una sola vez (salvo un único reenvío tras un
    /// ticket rechazado) y, si la respuesta no es concluyente, la reconcilia consultando el número. Con <see cref="IssueOptions.IdempotencyKey"/> reserva
    /// el id y el número en el store antes de enviar, así que repetir la llamada con la misma clave y el mismo pedido reenvía lo reservado y nunca
    /// autoriza dos veces.
    /// </summary>
    /// <param name="request">Pedido de factura E.</param>
    /// <param name="options">Opciones; <see cref="IssueOptions.Service"/> y <see cref="IssueOptions.Number"/> no se admiten en exportación.</param>
    /// <param name="cancellationToken">
    /// Cancelación. Antes de iniciar el envío de <c>FEXAuthorize</c> lanza <see cref="OperationCanceledException"/> y no envía nada. Una vez iniciado
    /// el envío, que incluye pedir el ticket de WSAA si no hay uno en caché, el resultado es <see cref="ExportIssueResult.Indeterminate"/> con consulta
    /// <see cref="IndeterminateLookup.Aborted"/>, aunque la cancelación llegue antes de que <c>FEXAuthorize</c> salga.
    /// </param>
    /// <returns>El resultado fiscal: autorizado, rechazado, indeterminado o conflicto. Los resultados se devuelven, no se lanzan.</returns>
    /// <exception cref="ArcaValidationException">Si el pedido o las opciones son inválidos, o la clave se reusó con otro pedido o para una emisión doméstica.</exception>
    /// <exception cref="ArcaConfigurationException">Si hay clave pero no store, el store falla o tiene un registro corrupto, o los ids de request se agotaron.</exception>
    /// <exception cref="ArcaLockTimeoutException">Si el lock del emisor siguió tomado más allá del tiempo de espera.</exception>
    public Task<ExportIssueResult> IssueAsync(ExportIssueRequest request, IssueOptions? options = null, CancellationToken cancellationToken = default) =>
        ArcaInstrumentation.TraceAsync(_logger, () => _export.IssueAsync(request, options, cancellationToken));

    /// <summary>
    /// Resuelve la reserva de una factura de exportación consultando ARCA. <b>Nunca</b> emite: no envía <c>FEXAuthorize</c> ni toma un número o un id,
    /// solo lee el número reservado con <c>FEXGetCMP</c>. Toma el mismo lock de emisor que <see cref="IssueAsync(ExportIssueRequest, IssueOptions?, CancellationToken)"/>.
    /// </summary>
    /// <param name="idempotencyKey">Clave de idempotencia de la emisión (1 a 255 caracteres).</param>
    /// <param name="options">Opciones; por defecto, las del cliente.</param>
    /// <param name="cancellationToken">Cancelación; solo corta la espera del lock y la consulta.</param>
    /// <returns>
    /// <see cref="ExportIssueResult.Authorized"/> (con <see cref="ExportIssueResult.Authorized.RecoveredByMatch"/>) si el comprobante del número es el de la reserva;
    /// <see cref="ExportIssueResult.Conflict"/> si es otro; <see cref="ExportIssueResult.Indeterminate"/> si el número está vacío o la consulta falló.
    /// Nunca devuelve <see cref="ExportIssueResult.Rejected"/>.
    /// </returns>
    /// <exception cref="ArcaValidationException">Si la clave u opciones son inválidas, no existe la reserva, pertenece a otro contribuyente representado o es de una emisión doméstica (use <see cref="RecoverAsync"/>).</exception>
    /// <exception cref="ArcaConfigurationException">Si no hay store, o el store falla o tiene un registro corrupto.</exception>
    /// <exception cref="ArcaLockTimeoutException">Si el lock del emisor siguió tomado más allá del tiempo de espera.</exception>
    public Task<ExportIssueResult> RecoverExportAsync(string idempotencyKey, RecoverOptions? options = null, CancellationToken cancellationToken = default) =>
        ArcaInstrumentation.TraceAsync(_logger, () => _export.RecoverAsync(idempotencyKey, options, cancellationToken));

    /// <summary>Consulta un comprobante de exportación (<c>FEXGetCMP</c>); los tipos domésticos se consultan con <see cref="LookupAsync"/>.</summary>
    /// <param name="coordinates">Punto de venta, tipo (19, 20 o 21) y número.</param>
    /// <param name="options">Opciones; por defecto, el CUIT del cliente.</param>
    /// <param name="cancellationToken">Cancelación del llamador.</param>
    /// <returns>El comprobante, o <see langword="null"/> si ARCA no lo tiene.</returns>
    /// <exception cref="ArcaValidationException">Si las coordenadas o las opciones son inválidas, o el tipo no es de exportación.</exception>
    /// <exception cref="ArcaServiceException">Si ARCA informa errores o responde otras coordenadas.</exception>
    public Task<ExportVoucherSummary?> LookupExportAsync(VoucherCoordinates coordinates, LookupOptions? options = null, CancellationToken cancellationToken = default) =>
        _export.LookupAsync(coordinates, options, cancellationToken);

    /// <summary>
    /// Emite una nota de crédito sobre uno o varios comprobantes autorizados. Lee cada original una sola vez, antes de numerar y de escribir en ARCA, y
    /// deriva la nota de ellos: clase, receptor, moneda y asociaciones. Con <see cref="IssueOptions.IdempotencyKey"/> repetir la llamada reenvía lo reservado
    /// sin volver a consultar los originales. El SDK no lleva la cuenta de las notas anteriores contra un original.
    /// </summary>
    /// <param name="request">La nota: originales y qué acredita.</param>
    /// <param name="options">Opciones; por defecto, sin clave.</param>
    /// <param name="cancellationToken">Cancelación; mismo contrato que <see cref="IssueAsync(IssueRequest, IssueOptions?, CancellationToken)"/>.</param>
    /// <returns>El resultado fiscal: autorizado, rechazado, indeterminado o conflicto.</returns>
    /// <exception cref="ArcaValidationException">Si el pedido es inválido, un original no existe o no admite la nota, o la clave se reusó con otro pedido.</exception>
    /// <exception cref="ArcaConfigurationException">Si hay clave pero no store, o el store falla.</exception>
    public Task<IssueResult> IssueCreditNoteAsync(CreditNoteRequest request, IssueOptions? options = null, CancellationToken cancellationToken = default) =>
        ArcaInstrumentation.TraceAsync(_logger, () => _engine.IssueCreditNoteAsync(request, options, cancellationToken));

    /// <summary>
    /// Emite una nota de crédito E sobre una factura o nota de débito de exportación autorizada. Lee el original una sola vez, antes de numerar y de
    /// escribir en ARCA, y deriva la nota de él (ver <see cref="ExportCreditNoteRequest"/>). Se emite por WSFEX con el mismo lock, reserva, repetición y
    /// recuperación que <see cref="IssueAsync(ExportIssueRequest, IssueOptions?, CancellationToken)"/>; una reserva con clave se resuelve con <see cref="RecoverExportAsync"/>.
    /// </summary>
    /// <param name="request">La nota: el original y qué acredita.</param>
    /// <param name="options">Opciones; <see cref="IssueOptions.Service"/> y <see cref="IssueOptions.Number"/> no se admiten en exportación.</param>
    /// <param name="cancellationToken">Cancelación; mismo contrato que <see cref="IssueAsync(ExportIssueRequest, IssueOptions?, CancellationToken)"/>.</param>
    /// <returns>El resultado fiscal: autorizado, rechazado, indeterminado o conflicto.</returns>
    /// <exception cref="ArcaValidationException">Si el pedido es inválido, el original no existe o no admite la nota, o la clave se reusó con otro pedido.</exception>
    /// <exception cref="ArcaConfigurationException">Si hay clave pero no store, el store falla, o el original no informa su tipo de exportación.</exception>
    public Task<ExportIssueResult> IssueCreditNoteAsync(ExportCreditNoteRequest request, IssueOptions? options = null, CancellationToken cancellationToken = default) =>
        ArcaInstrumentation.TraceAsync(_logger, () => _export.IssueNoteAsync(ExportNoteInput.From(request), options, cancellationToken));

    /// <summary>Emite una nota de crédito asociada a un período: se deriva como una factura, sin consultar ningún original ni tope de importe.</summary>
    /// <param name="request">La factura de la que se deriva y el período asociado.</param>
    /// <param name="options">Opciones; por defecto, sin clave.</param>
    /// <param name="cancellationToken">Cancelación; mismo contrato que <see cref="IssueAsync(IssueRequest, IssueOptions?, CancellationToken)"/>.</param>
    /// <returns>El resultado fiscal.</returns>
    /// <exception cref="ArcaValidationException">Si el pedido es inválido.</exception>
    public Task<IssueResult> IssueCreditNoteAsync(PeriodNoteRequest request, IssueOptions? options = null, CancellationToken cancellationToken = default) =>
        ArcaInstrumentation.TraceAsync(_logger, () => _engine.IssuePeriodNoteAsync(StoreOperation.CreditNote, request, options, cancellationToken));

    /// <summary>
    /// Emite una nota de débito sobre uno o varios comprobantes autorizados (facturas, notas de débito o notas de crédito ordinarias). Igual que
    /// <see cref="IssueCreditNoteAsync(CreditNoteRequest, IssueOptions?, CancellationToken)"/>, pero sin nota total ni tope de importe.
    /// </summary>
    /// <param name="request">La nota: originales y qué debita.</param>
    /// <param name="options">Opciones; por defecto, sin clave.</param>
    /// <param name="cancellationToken">Cancelación; mismo contrato que <see cref="IssueAsync(IssueRequest, IssueOptions?, CancellationToken)"/>.</param>
    /// <returns>El resultado fiscal.</returns>
    /// <exception cref="ArcaValidationException">Si el pedido es inválido, un original no existe o no admite la nota, o la clave se reusó con otro pedido.</exception>
    /// <exception cref="ArcaConfigurationException">Si hay clave pero no store, o el store falla.</exception>
    public Task<IssueResult> IssueDebitNoteAsync(DebitNoteRequest request, IssueOptions? options = null, CancellationToken cancellationToken = default) =>
        ArcaInstrumentation.TraceAsync(_logger, () => _engine.IssueDebitNoteAsync(request, options, cancellationToken));

    /// <summary>
    /// Emite una nota de débito E sobre una factura de exportación autorizada. Igual que
    /// <see cref="IssueCreditNoteAsync(ExportCreditNoteRequest, IssueOptions?, CancellationToken)"/>, pero siempre lista lo que agrega.
    /// </summary>
    /// <param name="request">La nota: el original y qué debita.</param>
    /// <param name="options">Opciones; <see cref="IssueOptions.Service"/> y <see cref="IssueOptions.Number"/> no se admiten en exportación.</param>
    /// <param name="cancellationToken">Cancelación; mismo contrato que <see cref="IssueAsync(ExportIssueRequest, IssueOptions?, CancellationToken)"/>.</param>
    /// <returns>El resultado fiscal.</returns>
    /// <exception cref="ArcaValidationException">Si el pedido es inválido, el original no existe o no admite la nota, o la clave se reusó con otro pedido.</exception>
    /// <exception cref="ArcaConfigurationException">Si hay clave pero no store, el store falla, o el original no informa su tipo de exportación.</exception>
    public Task<ExportIssueResult> IssueDebitNoteAsync(ExportDebitNoteRequest request, IssueOptions? options = null, CancellationToken cancellationToken = default) =>
        ArcaInstrumentation.TraceAsync(_logger, () => _export.IssueNoteAsync(ExportNoteInput.From(request), options, cancellationToken));

    /// <summary>Emite una nota de débito asociada a un período, sin consultar ningún original.</summary>
    /// <param name="request">La factura de la que se deriva y el período asociado.</param>
    /// <param name="options">Opciones; por defecto, sin clave.</param>
    /// <param name="cancellationToken">Cancelación; mismo contrato que <see cref="IssueAsync(IssueRequest, IssueOptions?, CancellationToken)"/>.</param>
    /// <returns>El resultado fiscal.</returns>
    /// <exception cref="ArcaValidationException">Si el pedido es inválido.</exception>
    public Task<IssueResult> IssueDebitNoteAsync(PeriodNoteRequest request, IssueOptions? options = null, CancellationToken cancellationToken = default) =>
        ArcaInstrumentation.TraceAsync(_logger, () => _engine.IssuePeriodNoteAsync(StoreOperation.DebitNote, request, options, cancellationToken));

    /// <summary>
    /// Calcula la nota de crédito que se enviaría. Lee cada original una vez (<c>FECompConsultar</c>) pero no numera ni escribe en ARCA; el número queda en 0.
    /// </summary>
    /// <param name="request">La nota.</param>
    /// <param name="options">Opciones de consulta (CUIT representado, <see cref="LookupOptions.ForceRefresh"/>).</param>
    /// <param name="cancellationToken">Cancelación del llamador.</param>
    /// <returns>La vista previa, con los originales consultados.</returns>
    /// <exception cref="ArcaValidationException">Si el pedido es inválido o un original no existe.</exception>
    public Task<NotePreview> PreviewCreditNoteAsync(CreditNoteRequest request, LookupOptions? options = null, CancellationToken cancellationToken = default) =>
        _engine.PreviewNoteAsync(NoteValidation.Validate(request), options, cancellationToken);

    /// <summary>
    /// Calcula la nota de crédito E que se enviaría. Lee el original una vez (<c>FEXGetCMP</c>) pero no numera ni escribe en ARCA; valida también la ventana
    /// de fechas. <see cref="LookupOptions.Service"/> debe quedar en su valor por defecto: el servicio es siempre WSFEX.
    /// </summary>
    /// <param name="request">La nota.</param>
    /// <param name="options">Opciones de consulta (CUIT representado, <see cref="LookupOptions.ForceRefresh"/>).</param>
    /// <param name="cancellationToken">Cancelación del llamador.</param>
    /// <returns>La vista previa, con el original consultado en <see cref="ExportPreview.Originals"/>.</returns>
    /// <exception cref="ArcaValidationException">Si el pedido o las opciones son inválidos, el original no existe o no admite la nota.</exception>
    public Task<ExportPreview> PreviewCreditNoteAsync(ExportCreditNoteRequest request, LookupOptions? options = null, CancellationToken cancellationToken = default) =>
        _export.PreviewNoteAsync(ExportNoteInput.From(request), options, cancellationToken);

    /// <summary>Calcula la nota de crédito por período que se enviaría, sin ninguna llamada de red.</summary>
    /// <param name="request">La factura de la que se deriva y el período asociado.</param>
    /// <param name="options">Opciones; solo se valida el CUIT representado.</param>
    /// <param name="cancellationToken">Cancelación del llamador.</param>
    /// <returns>La vista previa; <see cref="NotePreview.Originals"/> es <see langword="null"/>.</returns>
    /// <exception cref="ArcaValidationException">Si el pedido es inválido.</exception>
    public Task<NotePreview> PreviewCreditNoteAsync(PeriodNoteRequest request, LookupOptions? options = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_engine.PreviewPeriodNote(StoreOperation.CreditNote, request, options));
    }

    /// <summary>Calcula la nota de débito que se enviaría. Igual que <see cref="PreviewCreditNoteAsync(CreditNoteRequest, LookupOptions?, CancellationToken)"/>.</summary>
    /// <param name="request">La nota.</param>
    /// <param name="options">Opciones de consulta (CUIT representado, <see cref="LookupOptions.ForceRefresh"/>).</param>
    /// <param name="cancellationToken">Cancelación del llamador.</param>
    /// <returns>La vista previa, con los originales consultados.</returns>
    /// <exception cref="ArcaValidationException">Si el pedido es inválido o un original no existe.</exception>
    public Task<NotePreview> PreviewDebitNoteAsync(DebitNoteRequest request, LookupOptions? options = null, CancellationToken cancellationToken = default) =>
        _engine.PreviewNoteAsync(NoteValidation.Validate(request), options, cancellationToken);

    /// <summary>Calcula la nota de débito E que se enviaría. Igual que <see cref="PreviewCreditNoteAsync(ExportCreditNoteRequest, LookupOptions?, CancellationToken)"/>.</summary>
    /// <param name="request">La nota.</param>
    /// <param name="options">Opciones de consulta (CUIT representado, <see cref="LookupOptions.ForceRefresh"/>).</param>
    /// <param name="cancellationToken">Cancelación del llamador.</param>
    /// <returns>La vista previa, con el original consultado en <see cref="ExportPreview.Originals"/>.</returns>
    /// <exception cref="ArcaValidationException">Si el pedido o las opciones son inválidos, el original no existe o no admite la nota.</exception>
    public Task<ExportPreview> PreviewDebitNoteAsync(ExportDebitNoteRequest request, LookupOptions? options = null, CancellationToken cancellationToken = default) =>
        _export.PreviewNoteAsync(ExportNoteInput.From(request), options, cancellationToken);

    /// <summary>Calcula la nota de débito por período que se enviaría, sin ninguna llamada de red.</summary>
    /// <param name="request">La factura de la que se deriva y el período asociado.</param>
    /// <param name="options">Opciones; solo se valida el CUIT representado.</param>
    /// <param name="cancellationToken">Cancelación del llamador.</param>
    /// <returns>La vista previa; <see cref="NotePreview.Originals"/> es <see langword="null"/>.</returns>
    /// <exception cref="ArcaValidationException">Si el pedido es inválido.</exception>
    public Task<NotePreview> PreviewDebitNoteAsync(PeriodNoteRequest request, LookupOptions? options = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_engine.PreviewPeriodNote(StoreOperation.DebitNote, request, options));
    }
}
