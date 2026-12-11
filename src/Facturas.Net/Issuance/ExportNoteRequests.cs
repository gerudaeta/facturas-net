namespace Facturas.Net;

/// <summary>
/// Nota de crédito E sobre una factura (19) o una nota de débito (20) de exportación ya autorizada. La nota hereda del original el receptor, el
/// destino, el tipo de exportación, la moneda, el idioma y los incoterms; de este pedido toma las líneas, el punto de venta, la fecha, la cotización
/// (salvo en servicios) y las observaciones. No hereda la forma de pago, los permisos, la fecha de pago ni la bandera de cancelación en moneda extranjera.
/// ARCA asocia exactamente un comprobante de exportación. Hay que indicar exactamente uno entre <see cref="Items"/> y <see cref="All"/>.
/// </summary>
public sealed record ExportCreditNoteRequest
{
    /// <summary>El comprobante de exportación autorizado que la nota corrige (tipo 19 o 20).</summary>
    public required VoucherCoordinates For { get; init; }

    /// <summary>Líneas a acreditar (nota parcial). Excluyente con <see cref="All"/>.</summary>
    public IReadOnlyList<ExportItem>? Items { get; init; }

    /// <summary>Si es <see langword="true"/>, acredita todas las líneas y el total del original. Excluyente con <see cref="Items"/>.</summary>
    public bool All { get; init; }

    /// <summary>Punto de venta de la nota, de 1 a 99998; por defecto, el del original.</summary>
    public int? SalesPoint { get; init; }

    /// <summary>Fecha de la nota; por defecto, hoy en <c>America/Argentina/Buenos_Aires</c>. En servicios no puede ser anterior a la del original.</summary>
    public DateOnly? Date { get; init; }

    /// <summary>Reemplaza la cotización del original. Se rechaza en una nota de servicios, que conserva la del original (regla 2053).</summary>
    public decimal? ExchangeRate { get; init; }

    /// <summary>Observaciones, de hasta 1000 caracteres.</summary>
    public string? Observations { get; init; }

    /// <summary>Observaciones comerciales, de hasta 4000 caracteres.</summary>
    public string? CommercialObservations { get; init; }
}

/// <summary>
/// Nota de débito E sobre una factura (19) de exportación ya autorizada. Hereda lo mismo que <see cref="ExportCreditNoteRequest"/>, pero siempre lista
/// lo que agrega: no tiene modo "todo".
/// </summary>
public sealed record ExportDebitNoteRequest
{
    /// <summary>La factura de exportación autorizada (tipo 19) que la nota ajusta.</summary>
    public required VoucherCoordinates For { get; init; }

    /// <summary>Líneas a debitar.</summary>
    public required IReadOnlyList<ExportItem> Items { get; init; }

    /// <summary>Punto de venta de la nota, de 1 a 99998; por defecto, el del original.</summary>
    public int? SalesPoint { get; init; }

    /// <summary>Fecha de la nota; por defecto, hoy en <c>America/Argentina/Buenos_Aires</c>. En servicios no puede ser anterior a la del original.</summary>
    public DateOnly? Date { get; init; }

    /// <summary>Reemplaza la cotización del original. Se rechaza en una nota de servicios, que conserva la del original (regla 2053).</summary>
    public decimal? ExchangeRate { get; init; }

    /// <summary>Observaciones, de hasta 1000 caracteres.</summary>
    public string? Observations { get; init; }

    /// <summary>Observaciones comerciales, de hasta 4000 caracteres.</summary>
    public string? CommercialObservations { get; init; }
}
