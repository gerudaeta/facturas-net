namespace Facturas.Net;

/// <summary>
/// Evidencia de la consulta de un comprobante de exportación, en las unidades del SDK: importes en centavos y fechas como <see cref="DateOnly"/>.
/// Un campo que ARCA no informó queda en <see langword="null"/>: ausencia no es prueba de nada.
/// </summary>
/// <param name="Number">Número del comprobante.</param>
public sealed record ExportVoucherSummary(long Number)
{
    /// <summary>Clase del comprobante: siempre <c>E</c>; distingue este resumen de un <see cref="VoucherSummary"/>.</summary>
    public string VoucherClass => "E";

    /// <summary>Punto de venta.</summary>
    public int? SalesPoint { get; init; }

    /// <summary>Tipo de comprobante tal como lo informó ARCA (19, 20 o 21).</summary>
    public int? VoucherType { get; init; }

    /// <summary>Id del request (<c>Id</c>) con el que ARCA guardó el comprobante.</summary>
    public long? RequestId { get; init; }

    /// <summary>Fecha del comprobante.</summary>
    public DateOnly? Date { get; init; }

    /// <summary>Tipo de exportación: 1 bienes, 2 servicios, 4 otros.</summary>
    public int? ExportType { get; init; }

    /// <summary>País de destino.</summary>
    public int? Destination { get; init; }

    /// <summary>Nombre del receptor.</summary>
    public string? ReceiverName { get; init; }

    /// <summary>Domicilio del receptor.</summary>
    public string? ReceiverAddress { get; init; }

    /// <summary>Identificación tributaria del receptor en el exterior.</summary>
    public string? ReceiverTaxId { get; init; }

    /// <summary>CUIT de ARCA para el país del receptor.</summary>
    public string? ReceiverCountryTaxId { get; init; }

    /// <summary>Id de moneda de ARCA.</summary>
    public string? CurrencyId { get; init; }

    /// <summary>Cotización.</summary>
    public decimal? ExchangeRate { get; init; }

    /// <summary>Importe total, en centavos.</summary>
    public long? TotalAmount { get; init; }

    /// <summary>Resultado del comprobante (<c>A</c> aprobado, <c>R</c> rechazado), si ARCA lo informó.</summary>
    public string? Result { get; init; }

    /// <summary>CAE.</summary>
    public string? Cae { get; init; }

    /// <summary>Vencimiento del CAE.</summary>
    public DateOnly? CaeExpiry { get; init; }
}
