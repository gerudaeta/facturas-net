namespace Facturas.Net;

/// <summary>
/// Evidencia de la consulta de un comprobante, en las unidades del SDK: importes en centavos y fechas como <see cref="DateOnly"/>.
/// Un campo que ARCA no informó o informó mal formado queda en <see langword="null"/>: ausencia no es prueba de nada.
/// </summary>
/// <param name="Number">Número del comprobante.</param>
public sealed record VoucherSummary(long Number)
{
    /// <summary>Punto de venta.</summary>
    public int? SalesPoint { get; init; }

    /// <summary>Tipo de comprobante tal como lo informó ARCA (puede no ser un valor de <see cref="Facturas.Net.VoucherType"/>).</summary>
    public int? VoucherType { get; init; }

    /// <summary>Fecha del comprobante.</summary>
    public DateOnly? Date { get; init; }

    /// <summary>Concepto.</summary>
    public int? Concept { get; init; }

    /// <summary>Tipo de documento del receptor.</summary>
    public int? DocumentType { get; init; }

    /// <summary>Número de documento del receptor, como texto.</summary>
    public string? DocumentNumber { get; init; }

    /// <summary>Condición frente al IVA del receptor.</summary>
    public int? ReceiverVatConditionId { get; init; }

    /// <summary>Id de moneda de ARCA.</summary>
    public string? CurrencyId { get; init; }

    /// <summary>Cotización.</summary>
    public decimal? ExchangeRate { get; init; }

    /// <summary>Importe total, en centavos.</summary>
    public long? TotalAmount { get; init; }

    /// <summary>Importe neto gravado, en centavos.</summary>
    public long? NetAmount { get; init; }

    /// <summary>Importe de IVA, en centavos.</summary>
    public long? VatAmount { get; init; }

    /// <summary>Importe exento, en centavos.</summary>
    public long? ExemptAmount { get; init; }

    /// <summary>Importe no gravado, en centavos.</summary>
    public long? NonTaxableAmount { get; init; }

    /// <summary>Importe de tributos, en centavos.</summary>
    public long? TaxAmount { get; init; }

    /// <summary>Alícuotas de IVA; ausente si alguna fila no se pudo leer.</summary>
    public IReadOnlyList<WsfeVatRate>? VatRates { get; init; }

    /// <summary>Inicio del servicio.</summary>
    public DateOnly? ServiceStartDate { get; init; }

    /// <summary>Fin del servicio.</summary>
    public DateOnly? ServiceEndDate { get; init; }

    /// <summary>Vencimiento de pago.</summary>
    public DateOnly? PaymentDueDate { get; init; }

    /// <summary>Resultado del comprobante.</summary>
    public WsfeResult? Result { get; init; }

    /// <summary>CAE.</summary>
    public string? Cae { get; init; }

    /// <summary>Vencimiento del CAE.</summary>
    public DateOnly? CaeExpiry { get; init; }
}
