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

    /// <summary>Falla con <see cref="ArcaValidationCodes.DateOutsideWindow"/> si la fecha queda fuera de la ventana.</summary>
    internal static void Assert(DateOnly voucherDate, Concept concept, DateOnly today)
    {
        var window = For(concept, today);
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

    private static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
}
