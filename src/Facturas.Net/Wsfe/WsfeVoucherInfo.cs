using System.Xml.Linq;

namespace Facturas.Net;

/// <summary>
/// Comprobante consultado con <c>FECompConsultar</c>. Los importes están en centavos. Un campo ausente o mal formado queda en
/// <see langword="null"/>; los detalles (IVA, tributos, etc.) quedan en <see langword="null"/> si falta alguno de los campos de cualquier fila.
/// Las fechas son <see langword="null"/> si ARCA no las informó o no tienen formato <c>AAAAMMDD</c>.
/// </summary>
/// <param name="VoucherNumber">Número del comprobante (<c>CbteDesde</c>, o <c>CbteHasta</c> si falta).</param>
/// <param name="VoucherDate">Fecha del comprobante.</param>
/// <param name="SalesPoint">Punto de venta.</param>
/// <param name="VoucherType">Tipo de comprobante.</param>
/// <param name="Concept">Concepto.</param>
/// <param name="DocumentType">Tipo de documento del receptor.</param>
/// <param name="DocumentNumber">Número de documento del receptor, como texto.</param>
/// <param name="ReceiverVatConditionId">Condición frente al IVA del receptor.</param>
/// <param name="TotalAmount">Importe total, en centavos.</param>
/// <param name="NonTaxableAmount">Importe no gravado, en centavos.</param>
/// <param name="NetAmount">Importe neto gravado, en centavos.</param>
/// <param name="ExemptAmount">Importe exento, en centavos.</param>
/// <param name="TaxAmount">Importe de tributos, en centavos.</param>
/// <param name="VatAmount">Importe de IVA, en centavos.</param>
/// <param name="CurrencyId">Id de moneda de ARCA.</param>
/// <param name="ExchangeRate">Cotización.</param>
/// <param name="Result">Resultado del comprobante.</param>
/// <param name="Cae">CAE (<c>CodAutorizacion</c>, o <c>CAE</c> si falta).</param>
/// <param name="CaeExpiry">Vencimiento del CAE (<c>FchVto</c>, o <c>CAEFchVto</c> si falta).</param>
/// <param name="ServiceStartDate">Inicio del servicio.</param>
/// <param name="ServiceEndDate">Fin del servicio.</param>
/// <param name="PaymentDueDate">Vencimiento de pago.</param>
/// <param name="VatRates">Alícuotas de IVA.</param>
/// <param name="Taxes">Tributos.</param>
/// <param name="AssociatedVouchers">Comprobantes asociados.</param>
/// <param name="AssociatedPeriod">Período asociado.</param>
/// <param name="SameCurrencyForeignCancellation">Solo para moneda distinta de pesos y con valor <c>S</c> o <c>N</c>.</param>
/// <param name="OptionalFields">Campos opcionales.</param>
/// <param name="Buyers">Compradores.</param>
/// <param name="Activities">Actividades.</param>
public sealed record WsfeVoucherInfo(
    long VoucherNumber,
    DateOnly? VoucherDate,
    int? SalesPoint,
    int? VoucherType,
    int? Concept,
    int? DocumentType,
    string? DocumentNumber,
    int? ReceiverVatConditionId,
    long? TotalAmount,
    long? NonTaxableAmount,
    long? NetAmount,
    long? ExemptAmount,
    long? TaxAmount,
    long? VatAmount,
    string? CurrencyId,
    decimal? ExchangeRate,
    WsfeResult? Result,
    string? Cae,
    DateOnly? CaeExpiry,
    DateOnly? ServiceStartDate,
    DateOnly? ServiceEndDate,
    DateOnly? PaymentDueDate,
    IReadOnlyList<WsfeVatRate>? VatRates,
    IReadOnlyList<WsfeTax>? Taxes,
    IReadOnlyList<WsfeAssociatedVoucher>? AssociatedVouchers,
    WsfePeriod? AssociatedPeriod,
    bool? SameCurrencyForeignCancellation,
    IReadOnlyList<WsfeOptionalField>? OptionalFields,
    IReadOnlyList<WsfeBuyer>? Buyers,
    IReadOnlyList<WsfeActivity>? Activities)
{
    /// <summary>
    /// Detalles que ARCA informó pero el SDK no pudo decodificar (alguna fila incompleta o mal formada), con los nombres de los detalles del SDK original.
    /// Una nota sobre este comprobante se rechaza: omitirlos en silencio cambiaría lo que la nota hereda.
    /// </summary>
    internal IReadOnlyList<string>? Undecoded { get; init; }

    /// <summary>Elemento del comprobante tal como lo informó WSMTXCA; solo para reconciliar con el request que se envió (<see langword="null"/> con WSFE).</summary>
    internal XElement? Raw { get; init; }

    /// <summary>Líneas decodificadas de una consulta WSMTXCA; <see langword="null"/> con WSFE o si alguna línea no se pudo leer.</summary>
    internal IReadOnlyList<WsmtxcaItem>? Lines { get; init; }
}
