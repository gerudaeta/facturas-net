using Facturas.Net.Internal;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Facturas.Net;

/// <summary>
/// Punto de entrada del SDK: expone el cliente crudo de WSFE (<see cref="Wsfe"/>) y la vista previa de una emisión
/// (<see cref="Preview"/>), que no hace I/O.
/// </summary>
public sealed class ArcaClient
{
    private readonly TimeProvider _timeProvider;

    /// <summary>Crea el cliente. Valida <paramref name="options"/> (y recorta sus espacios).</summary>
    /// <param name="httpClient">Cliente HTTP con el que se llama a ARCA.</param>
    /// <param name="options">Configuración de ARCA.</param>
    /// <param name="timeProvider">Fuente de tiempo; por defecto, el reloj del sistema.</param>
    /// <param name="loggerFactory">Fábrica de loggers; por defecto, sin logging.</param>
    /// <param name="tokenCache">Caché de tickets de WSAA; por defecto, una en memoria.</param>
    /// <exception cref="ArcaConfigurationException">Si la configuración es inválida.</exception>
    public ArcaClient(
        HttpClient httpClient,
        ArcaOptions options,
        TimeProvider? timeProvider = null,
        ILoggerFactory? loggerFactory = null,
        ITokenCache? tokenCache = null)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(options);
        _timeProvider = timeProvider ?? TimeProvider.System;
        loggerFactory ??= NullLoggerFactory.Instance;
        var wsaa = new WsaaClient(httpClient, options, tokenCache ?? new InMemoryTokenCache(), _timeProvider, loggerFactory.CreateLogger<WsaaClient>());
        Wsfe = new WsfeClient(httpClient, options, wsaa, _timeProvider, loggerFactory.CreateLogger<WsfeClient>());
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
        var header = new FiscalHeader(
            (Concept)voucher.Concept,
            voucher.DocumentType,
            voucher.DocumentNumber,
            voucher.ReceiverVatConditionId,
            voucher.CurrencyId,
            voucher.ExchangeRate!.Value,
            voucher.ServiceStartDate,
            voucher.ServiceEndDate,
            voucher.PaymentDueDate);
        return new IssuePreview(derived.VoucherClass, (VoucherType)voucher.VoucherType, voucher.VoucherDate, header, derived.Amounts, voucher);
    }

    /// <summary>Ventana de fechas que ARCA acepta hoy (en Argentina) para un comprobante WSFE del <paramref name="concept"/> indicado.</summary>
    /// <param name="concept">Concepto; por defecto productos.</param>
    /// <exception cref="ArcaValidationException">Si el concepto no está definido.</exception>
    public VoucherDateWindow GetDateWindow(Concept concept = Concept.Products) =>
        VoucherDateWindow.For(concept, FiscalClock.Today(_timeProvider));
}
