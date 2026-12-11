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
    private const int ExportDays = 5;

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
    /// <param name="voucherType">
    /// Tipo de comprobante. Los de exportación (19, 20 y 21) siempre van por WSFEX: ventana de 5 días a cada lado, y con el concepto
    /// <see cref="Concept.Services"/> sin pasar del fin de mes; cualquier otro concepto usa la ventana de bienes.
    /// </param>
    /// <param name="concept">Concepto del comprobante.</param>
    /// <param name="today">Día de envío en la zona fiscal.</param>
    /// <param name="service">Servicio por el que se autoriza; por defecto WSFE. Con un tipo de exportación solo se admite el valor por defecto.</param>
    /// <exception cref="ArcaValidationException">El concepto, el servicio o el tipo no son válidos.</exception>
    public static VoucherDateWindow For(VoucherType voucherType, Concept concept, DateOnly today, IssuanceService service = IssuanceService.Wsfe)
    {
        if (voucherType is VoucherType.ExportInvoiceE or VoucherType.ExportDebitNoteE or VoucherType.ExportCreditNoteE)
        {
            if (!Enum.IsDefined(concept))
            {
                throw ValidationErrors.InvalidValue("concept", "products, services, or products_and_services");
            }

            // ponytail: un WSFE explícito no se distingue del valor por defecto, así que solo se rechaza WSMTXCA.
            return service == IssuanceService.Wsfe
                ? ForExport(concept == Concept.Services, today)
                : throw ValidationErrors.InvalidValue("service", "absent: export vouchers always use WSFEX");
        }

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

    /// <summary>Ventana de exportación (regla 1500 de WSFEX): 5 días a cada lado; solo los servicios no pasan del fin de mes.</summary>
    internal static VoucherDateWindow ForExport(bool services, DateOnly today)
    {
        var to = today.AddDays(ExportDays);
        if (services)
        {
            var endOfMonth = new DateOnly(today.Year, today.Month, DateTime.DaysInMonth(today.Year, today.Month));
            to = Min(to, endOfMonth);
        }

        return new VoucherDateWindow(today.AddDays(-ExportDays), to);
    }

    /// <summary>Como <see cref="Assert"/>, con la ventana de exportación.</summary>
    internal static void AssertExport(DateOnly voucherDate, bool services, DateOnly today) =>
        AssertWithin(voucherDate, ForExport(services, today), today);

    /// <summary>Falla con <see cref="ArcaValidationCodes.DateOutsideWindow"/> si la fecha queda fuera de la ventana.</summary>
    internal static void Assert(DateOnly voucherDate, VoucherType voucherType, Concept concept, IssuanceService service, DateOnly today) =>
        AssertWithin(voucherDate, For(voucherType, concept, today, service), today);

    private static void AssertWithin(DateOnly voucherDate, VoucherDateWindow window, DateOnly today)
    {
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
