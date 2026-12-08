namespace Facturas.Net;

/// <summary>Fila de IVA de un desglose revisado (<see cref="VoucherAmounts"/>).</summary>
/// <param name="Id">Id de alícuota de ARCA: 3, 4, 5, 6, 8 o 9 (ver <see cref="VatRate"/>).</param>
/// <param name="Base">Base imponible en centavos.</param>
/// <param name="Amount">Importe de IVA en centavos.</param>
public sealed record VoucherVatRate(int Id, long Base, long Amount);

/// <summary>
/// Desglose fiscal ya revisado por el llamador, en centavos. El SDK lo toma tal cual: no recalcula el IVA, por lo que nunca
/// hay ajuste de IVA. Se usa en lugar de los ítems, nunca junto con ellos.
/// </summary>
public sealed record VoucherAmounts
{
    /// <summary>Importe neto gravado.</summary>
    public required long Net { get; init; }

    /// <summary>Importe de IVA.</summary>
    public required long Vat { get; init; }

    /// <summary>Importe exento; si es <see langword="null"/> se toma 0.</summary>
    public long? Exempt { get; init; }

    /// <summary>Importe no gravado; si es <see langword="null"/> se toma 0.</summary>
    public long? Untaxed { get; init; }

    /// <summary>Detalle de IVA por alícuota; los ids no pueden repetirse.</summary>
    public IReadOnlyList<VoucherVatRate>? VatRates { get; init; }
}

/// <summary>Tributo (percepción u otro impuesto) de un comprobante. Queda fuera del cálculo de ítems y se suma al total.</summary>
/// <param name="Id">Id de tributo de ARCA (por ejemplo 2 = impuestos provinciales, 99 = otros).</param>
/// <param name="Base">Base imponible en centavos.</param>
/// <param name="Rate">Alícuota en porcentaje, no negativa y con hasta 2 decimales.</param>
/// <param name="Amount">Importe del tributo en centavos.</param>
public sealed record Tribute(int Id, long Base, decimal Rate, long Amount)
{
    /// <summary>Descripción opcional.</summary>
    public string? Description { get; init; }
}

/// <summary>Importes de una emisión, en centavos: el total calculado, el enviado y el ajuste de IVA entre ambos.</summary>
/// <param name="ComputedTotal">Total que resulta de los ítems (o del desglose revisado), con tributos.</param>
/// <param name="SentTotal">Total que se envía a ARCA.</param>
/// <param name="VatAdjustment">Diferencia absorbida por el IVA; con items, a lo sumo ±1 centavo por alícuota emitida.</param>
public sealed record IssueAmounts(long ComputedTotal, long SentTotal, long VatAdjustment);
