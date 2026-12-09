using Facturas.Net.Internal;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Facturas.Net;

/// <summary>
/// Punto de entrada del SDK: expone el cliente crudo de WSFE (<see cref="Wsfe"/>), la vista previa de una emisión
/// (<see cref="Preview"/>), que no hace I/O, y la emisión (<see cref="IssueAsync"/>) con sus consultas.
/// </summary>
public sealed class ArcaClient
{
    private readonly TimeProvider _timeProvider;
    private readonly IssueEngine _engine;

    /// <summary>Crea el cliente. Valida <paramref name="options"/> (y recorta sus espacios).</summary>
    /// <param name="httpClient">Cliente HTTP con el que se llama a ARCA.</param>
    /// <param name="options">Configuración de ARCA.</param>
    /// <param name="timeProvider">Fuente de tiempo; por defecto, el reloj del sistema.</param>
    /// <param name="loggerFactory">Fábrica de loggers; por defecto, sin logging.</param>
    /// <param name="tokenCache">Caché de tickets de WSAA; por defecto, una en memoria.</param>
    /// <param name="store">Store de idempotencia; es obligatorio para emitir con <see cref="IssueOptions.IdempotencyKey"/>.</param>
    /// <exception cref="ArcaConfigurationException">Si la configuración es inválida.</exception>
    public ArcaClient(
        HttpClient httpClient,
        ArcaOptions options,
        TimeProvider? timeProvider = null,
        ILoggerFactory? loggerFactory = null,
        ITokenCache? tokenCache = null,
        IIdempotencyStore? store = null)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(options);
        _timeProvider = timeProvider ?? TimeProvider.System;
        loggerFactory ??= NullLoggerFactory.Instance;
        var wsaa = new WsaaClient(httpClient, options, tokenCache ?? new InMemoryTokenCache(), _timeProvider, loggerFactory.CreateLogger<WsaaClient>());
        Wsfe = new WsfeClient(httpClient, options, wsaa, _timeProvider, loggerFactory.CreateLogger<WsfeClient>());
        _engine = new IssueEngine(Wsfe, store, options.Environment!.Value, options.TaxId, _timeProvider, loggerFactory.CreateLogger<IssueEngine>());
    }

    /// <summary>Cliente crudo de WSFEv1.</summary>
    public WsfeClient Wsfe { get; }

    /// <summary>
    /// Calcula, sin ninguna llamada de red, el comprobante que se enviaría para <paramref name="request"/>: clase, tipo, importes y
    /// cabecera. Valida igual que la emisión, incluida la ventana de fechas de ARCA.
    /// </summary>
    /// <param name="request">Pedido de emisión.</param>
    /// <returns>La vista previa; el número de comprobante queda en 0 porque se asigna al emitir.</returns>
    /// <exception cref="ArcaValidationException">Si el pedido es inválido.</exception>
    public IssuePreview Preview(IssueRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var today = FiscalClock.Today(_timeProvider);
        var derived = WsfeDerivation.Derive(request, today);
        var voucher = derived.Voucher;
        VoucherDateWindow.Assert(voucher.VoucherDate, (Concept)voucher.Concept, today);
        return new IssuePreview(derived.VoucherClass, (VoucherType)voucher.VoucherType, voucher.VoucherDate, FiscalHeader.From(voucher), derived.Amounts, voucher);
    }

    /// <summary>Ventana de fechas que ARCA acepta hoy (en Argentina) para un comprobante WSFE del <paramref name="concept"/> indicado.</summary>
    /// <param name="concept">Concepto; por defecto productos.</param>
    /// <exception cref="ArcaValidationException">Si el concepto no está definido.</exception>
    public VoucherDateWindow GetDateWindow(Concept concept = Concept.Products) =>
        VoucherDateWindow.For(concept, FiscalClock.Today(_timeProvider));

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
        _engine.IssueAsync(request, options, cancellationToken);

    /// <summary>
    /// Resuelve una reserva durable consultando ARCA. <b>Nunca</b> emite: no envía <c>FECAESolicitar</c> ni asigna un número, solo lee el número reservado
    /// con <c>FECompConsultar</c>. Toma el mismo lock de numeración que <see cref="IssueAsync"/> para no leer una reserva que otra llamada está reescribiendo.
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
        _engine.RecoverAsync(idempotencyKey, options, cancellationToken);

    /// <summary>Consulta un comprobante (<c>FECompConsultar</c>).</summary>
    /// <param name="coordinates">Punto de venta, tipo y número.</param>
    /// <param name="options">Opciones; por defecto, el CUIT del cliente.</param>
    /// <param name="cancellationToken">Cancelación del llamador.</param>
    /// <returns>El comprobante, o <see langword="null"/> si ARCA no lo tiene.</returns>
    /// <exception cref="ArcaValidationException">Si las coordenadas o las opciones son inválidas.</exception>
    /// <exception cref="ArcaServiceException">Si ARCA informa errores o responde otras coordenadas.</exception>
    public Task<VoucherSummary?> LookupAsync(VoucherCoordinates coordinates, LookupOptions? options = null, CancellationToken cancellationToken = default) =>
        _engine.LookupAsync(coordinates, options, cancellationToken);

    /// <summary>Devuelve el número del último comprobante que ARCA autorizó para un punto de venta y un tipo.</summary>
    /// <param name="salesPoint">Punto de venta.</param>
    /// <param name="voucherType">Tipo de comprobante.</param>
    /// <param name="options">Opciones; por defecto, el CUIT del cliente.</param>
    /// <param name="cancellationToken">Cancelación del llamador.</param>
    /// <returns>El número, o 0 si nunca se autorizó uno.</returns>
    /// <exception cref="ArcaValidationException">Si el punto de venta, el tipo o las opciones son inválidos.</exception>
    public Task<long> LastAuthorizedAsync(int salesPoint, VoucherType voucherType, LookupOptions? options = null, CancellationToken cancellationToken = default) =>
        _engine.LastAuthorizedAsync(salesPoint, voucherType, options, cancellationToken);
}
