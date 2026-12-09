using Facturas.Net.Internal;

namespace Facturas.Net;

/// <summary>
/// Fechas que ARCA acepta para un comprobante enviado hoy en WSFE (validación 10016): productos hasta 5 días a cada lado sin salir del
/// mes; servicios y mixtos, 10 días. ARCA además rechaza una fecha anterior a la del último comprobante del mismo tipo y punto de venta.
/// </summary>
/// <param name="From">Primer día aceptado (inclusive).</param>
/// <param name="To">Último día aceptado (inclusive).</param>
public readonly record struct VoucherDateWindow(DateOnly From, DateOnly To)
{
    private const int ProductsDays = 5;
    private const int ServicesDays = 10;
    private const int FceDaysBefore = 5;
    private const int FceInvoiceDaysAfter = 1;

    /// <summary>Calcula la ventana para un concepto, tomando <paramref name="today"/> como el día de envío en Argentina.</summary>
    /// <param name="concept">Concepto del comprobante.</param>
    /// <param name="today">Día de envío en la zona fiscal.</param>
    /// <exception cref="ArcaValidationException">El concepto no está definido.</exception>
    public static VoucherDateWindow For(Concept concept, DateOnly today)
    {
        if (!Enum.IsDefined(concept))
        {
            throw ValidationErrors.InvalidValue("concept", "products, services, or products_and_services");
        }

        if (concept != Concept.Products)
        {
            return new VoucherDateWindow(today.AddDays(-ServicesDays), today.AddDays(ServicesDays));
        }

        var endOfMonth = new DateOnly(today.Year, today.Month, DateTime.DaysInMonth(today.Year, today.Month));
        var to = today.AddDays(ProductsDays);
        return new VoucherDateWindow(today.AddDays(-ProductsDays), to < endOfMonth ? to : endOfMonth);
    }

    /// <summary>
    /// Igual que <see cref="For(Concept, DateOnly)"/> pero para un tipo de comprobante y un servicio concretos. En WSFE, una factura FCE además no puede ser anterior
    /// a 5 días ni posterior a 1 día desde hoy, y una nota FCE no puede ser anterior a 5 días; por WSMTXCA las FCE tienen la misma ventana que el resto.
    /// </summary>
    /// <param name="voucherType">Tipo de comprobante; debe ser uno que el SDK emita (no los de exportación).</param>
    /// <param name="concept">Concepto del comprobante.</param>
    /// <param name="today">Día de envío en la zona fiscal.</param>
    /// <param name="service">Servicio por el que se autoriza; por defecto WSFE.</param>
    /// <exception cref="ArcaValidationException">El concepto, el servicio o el tipo no son válidos.</exception>
    public static VoucherDateWindow For(VoucherType voucherType, Concept concept, DateOnly today, IssuanceService service = IssuanceService.Wsfe)
    {
        var window = For(concept, today);
        if (!Enum.IsDefined(service))
        {
            throw ValidationErrors.InvalidValue("service", "wsfe or wsmtxca");
        }

        var triad = VoucherFamilies.Of((int)voucherType);
        if (service != IssuanceService.Wsfe || !triad.IsFce)
        {
            return window;
        }

        var from = Max(window.From, today.AddDays(-FceDaysBefore));
        return voucherType == triad.Invoice
            ? new VoucherDateWindow(from, Min(window.To, today.AddDays(FceInvoiceDaysAfter)))
            : new VoucherDateWindow(from, window.To);
    }

    /// <summary>Falla con <see cref="ArcaValidationCodes.DateOutsideWindow"/> si la fecha queda fuera de la ventana.</summary>
    internal static void Assert(DateOnly voucherDate, VoucherType voucherType, Concept concept, IssuanceService service, DateOnly today)
    {
        var window = For(voucherType, concept, today, service);
        if (voucherDate >= window.From && voucherDate <= window.To)
        {
            return;
        }

        var from = Iso(window.From);
        var to = Iso(window.To);
        throw new ArcaValidationException(
            ArcaValidationCodes.DateOutsideWindow,
            $"date must be from {from} through {to}, the window ARCA accepts on {Iso(today)}.",
            "date",
            $"a date from {from} through {to}",
            (window.From, window.To));
    }

    private static DateOnly Max(DateOnly a, DateOnly b) => a > b ? a : b;

    private static DateOnly Min(DateOnly a, DateOnly b) => a < b ? a : b;

    private static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
}
