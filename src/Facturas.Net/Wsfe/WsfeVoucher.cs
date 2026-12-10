using System.Text.Json.Serialization;

namespace Facturas.Net;

/// <summary>Alícuota de IVA de un comprobante (<c>AlicIva</c>).</summary>
/// <param name="Id">Id de alícuota de ARCA (por ejemplo 5 = 21 %).</param>
/// <param name="BaseAmount">Base imponible en centavos.</param>
/// <param name="Amount">Importe de IVA en centavos.</param>
public sealed record WsfeVatRate(int Id, long BaseAmount, long Amount);

/// <summary>Tributo de un comprobante (<c>Tributo</c>).</summary>
/// <param name="Id">Id de tributo de ARCA.</param>
/// <param name="Description">Descripción opcional; el store la escribe como <c>null</c> explícito para poder releer el registro.</param>
/// <param name="BaseAmount">Base imponible en centavos.</param>
/// <param name="Rate">Alícuota en porcentaje (no es dinero).</param>
/// <param name="Amount">Importe del tributo en centavos.</param>
public sealed record WsfeTax(int Id, [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Description, long BaseAmount, decimal Rate, long Amount);

/// <summary>Comprobante asociado (<c>CbteAsoc</c>).</summary>
/// <param name="Type">Tipo de comprobante asociado.</param>
/// <param name="SalesPoint">Punto de venta del comprobante asociado.</param>
/// <param name="Number">Número del comprobante asociado.</param>
/// <param name="TaxId">CUIT del emisor del comprobante asociado, si corresponde.</param>
/// <param name="VoucherDate">Fecha del comprobante asociado, si corresponde.</param>
public sealed record WsfeAssociatedVoucher(int Type, int SalesPoint, long Number, string? TaxId = null, DateOnly? VoucherDate = null);

/// <summary>Período asociado (<c>PeriodoAsoc</c>) de una nota por período.</summary>
/// <param name="StartDate">Inicio del período.</param>
/// <param name="EndDate">Fin del período.</param>
public sealed record WsfePeriod(DateOnly StartDate, DateOnly EndDate);

/// <summary>Campo opcional (<c>Opcional</c>) de un comprobante, por ejemplo los de FCE MiPyME.</summary>
/// <param name="Id">Id del opcional.</param>
/// <param name="Value">Valor del opcional.</param>
public sealed record WsfeOptionalField(string Id, string Value);

/// <summary>Comprador adicional (<c>Comprador</c>).</summary>
/// <param name="DocumentType">Tipo de documento.</param>
/// <param name="DocumentNumber">Número de documento.</param>
/// <param name="Percentage">Porcentaje de titularidad (no es dinero).</param>
public sealed record WsfeBuyer(int DocumentType, long DocumentNumber, decimal Percentage);

/// <summary>Actividad (<c>Actividad</c>) declarada en un comprobante.</summary>
/// <param name="Id">Código de actividad.</param>
public sealed record WsfeActivity(long Id);

/// <summary>
/// Comprobante que se envía en <c>FECAESolicitar</c>. Los importes van en centavos (<see cref="long"/>) y se convierten a decimal
/// con dos decimales recién al armar el XML. El SDK no calcula ni valida montos en este nivel.
/// </summary>
public sealed record WsfeVoucher
{
    /// <summary>Punto de venta (<c>PtoVta</c>).</summary>
    public required int SalesPoint { get; init; }

    /// <summary>Tipo de comprobante (<c>CbteTipo</c>).</summary>
    public required int VoucherType { get; init; }

    /// <summary>Concepto: 1 productos, 2 servicios, 3 productos y servicios.</summary>
    public required int Concept { get; init; }

    /// <summary>Tipo de documento del receptor (<c>DocTipo</c>).</summary>
    public required int DocumentType { get; init; }

    /// <summary>Número de documento del receptor (<c>DocNro</c>).</summary>
    public required long DocumentNumber { get; init; }

    /// <summary>Número de comprobante: se envía como <c>CbteDesde</c> y <c>CbteHasta</c>.</summary>
    public required long VoucherNumber { get; init; }

    /// <summary>Fecha del comprobante.</summary>
    public required DateOnly VoucherDate { get; init; }

    /// <summary>Importe total, en centavos.</summary>
    public required long TotalAmount { get; init; }

    /// <summary>Importe no gravado, en centavos.</summary>
    public required long NonTaxableAmount { get; init; }

    /// <summary>Importe neto gravado, en centavos.</summary>
    public required long NetAmount { get; init; }

    /// <summary>Importe exento, en centavos.</summary>
    public required long ExemptAmount { get; init; }

    /// <summary>Importe de tributos, en centavos.</summary>
    public required long TaxAmount { get; init; }

    /// <summary>Importe de IVA, en centavos.</summary>
    public required long VatAmount { get; init; }

    /// <summary>Id de moneda de ARCA (<c>MonId</c>, por ejemplo <c>PES</c> o <c>DOL</c>).</summary>
    public required string CurrencyId { get; init; }

    /// <summary>Id de condición frente al IVA del receptor (<c>CondicionIVAReceptorId</c>).</summary>
    public required int ReceiverVatConditionId { get; init; }

    /// <summary>Cotización (<c>MonCotiz</c>); no es dinero, es un decimal con hasta 6 decimales. Se omite si es <see langword="null"/>.</summary>
    public decimal? ExchangeRate { get; init; }

    /// <summary>Cancelación en la misma moneda extranjera (<c>CanMisMonExt</c>, <c>S</c>/<c>N</c>). Se omite si es <see langword="null"/>.</summary>
    public bool? SameCurrencyForeignCancellation { get; init; }

    /// <summary>Inicio del servicio facturado (<c>FchServDesde</c>).</summary>
    public DateOnly? ServiceStartDate { get; init; }

    /// <summary>Fin del servicio facturado (<c>FchServHasta</c>).</summary>
    public DateOnly? ServiceEndDate { get; init; }

    /// <summary>Vencimiento de pago (<c>FchVtoPago</c>).</summary>
    public DateOnly? PaymentDueDate { get; init; }

    /// <summary>Comprobantes asociados (<c>CbtesAsoc</c>); se omite si está vacío.</summary>
    public IReadOnlyList<WsfeAssociatedVoucher>? AssociatedVouchers { get; init; }

    /// <summary>Período asociado (<c>PeriodoAsoc</c>).</summary>
    public WsfePeriod? AssociatedPeriod { get; init; }

    /// <summary>Tributos (<c>Tributos</c>); se omite si está vacío.</summary>
    public IReadOnlyList<WsfeTax>? Taxes { get; init; }

    /// <summary>Alícuotas de IVA (<c>Iva</c>); se omite si está vacío.</summary>
    public IReadOnlyList<WsfeVatRate>? VatRates { get; init; }

    /// <summary>Campos opcionales (<c>Opcionales</c>); se omite si está vacío.</summary>
    public IReadOnlyList<WsfeOptionalField>? OptionalFields { get; init; }

    /// <summary>Compradores (<c>Compradores</c>); se omite si está vacío.</summary>
    public IReadOnlyList<WsfeBuyer>? Buyers { get; init; }

    /// <summary>Actividades (<c>Actividades</c>); se omite si está vacío.</summary>
    public IReadOnlyList<WsfeActivity>? Activities { get; init; }
}
