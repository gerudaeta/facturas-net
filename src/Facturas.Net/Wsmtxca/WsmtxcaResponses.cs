using System.Xml.Linq;

namespace Facturas.Net;

/// <summary>Punto de venta habilitado para WSMTXCA (<c>puntoVenta</c>).</summary>
/// <param name="Number">Número, de 1 a 99.999.</param>
/// <param name="Blocked">Si está bloqueado (<c>bloqueado</c> igual a <c>S</c>).</param>
/// <param name="DeletedAt">Fecha de baja (<c>fechaBaja</c>), si la hay.</param>
public sealed record WsmtxcaSalesPoint(int Number, bool Blocked, DateOnly? DeletedAt);

/// <summary>
/// Respuesta de <c>autorizarComprobante</c> tal como la informa ARCA. No clasifica el resultado: un rechazo o un error de ARCA viaja en
/// los datos y no se lanza.
/// </summary>
/// <param name="Result">Resultado de la operación (<c>resultado</c>: <c>A</c>, <c>O</c>, <c>R</c> o <see cref="WsfeResult.Unknown"/>), si vino.</param>
/// <param name="Cae">CAE (<c>CAE</c> o <c>codigoAutorizacion</c>), si vino.</param>
/// <param name="CaeExpiry">Vencimiento del CAE; <see langword="null"/> si no vino o no tiene un formato de fecha conocido.</param>
/// <param name="VoucherNumber">Número de comprobante válido (1 a 99.999.999), si vino.</param>
/// <param name="VoucherNumberInvalid">Si ARCA informó un número que no es un entero válido (el CAE y la evidencia se conservan igual).</param>
/// <param name="Errors">Errores (<c>arrayErrores</c>), ya clasificados como de negocio.</param>
/// <param name="Observations">Observaciones (<c>arrayObservaciones</c>).</param>
public sealed record WsmtxcaAuthorizationResponse(
    WsfeResult? Result,
    string? Cae,
    DateOnly? CaeExpiry,
    long? VoucherNumber,
    bool VoucherNumberInvalid,
    IReadOnlyList<ArcaFiscalIssue> Errors,
    IReadOnlyList<ArcaFiscalIssue> Observations);

/// <summary>
/// Comprobante consultado con <c>consultarComprobante</c>. Los importes están en centavos. Un campo ausente o con un importe que no cae en
/// centavos enteros queda en <see langword="null"/>; un identificador presente pero inválido se rechaza al leer la respuesta.
/// </summary>
/// <param name="VoucherNumber">Número del comprobante.</param>
/// <param name="InvoiceDate">Fecha del comprobante (<c>fechaEmision</c>).</param>
/// <param name="SalesPoint">Punto de venta.</param>
/// <param name="VoucherType">Tipo de comprobante.</param>
/// <param name="Concept">Concepto.</param>
/// <param name="DocumentType">Tipo de documento del receptor.</param>
/// <param name="DocumentNumber">Número de documento del receptor, como texto.</param>
/// <param name="ReceiverVatConditionId">Condición frente al IVA del receptor.</param>
/// <param name="TotalAmount">Importe total, en centavos.</param>
/// <param name="SubtotalAmount">Subtotal, en centavos.</param>
/// <param name="TaxableAmount">Importe gravado, en centavos.</param>
/// <param name="NonTaxableAmount">Importe no gravado, en centavos.</param>
/// <param name="ExemptAmount">Importe exento, en centavos.</param>
/// <param name="TaxAmount">Otros tributos, en centavos; 0 si el comprobante no tiene ni el importe ni el detalle.</param>
/// <param name="VatAmount">Suma de los subtotales de IVA, en centavos.</param>
/// <param name="CurrencyId">Id de moneda de ARCA.</param>
/// <param name="ExchangeRate">Cotización.</param>
/// <param name="Cae">CAE.</param>
/// <param name="CaeExpiry">Vencimiento del CAE.</param>
/// <param name="Raw">Elemento del comprobante tal como lo informó ARCA (con las líneas y los detalles que este tipo no decodifica).</param>
public sealed record WsmtxcaVoucherInfo(
    long? VoucherNumber,
    DateOnly? InvoiceDate,
    int? SalesPoint,
    int? VoucherType,
    int? Concept,
    int? DocumentType,
    string? DocumentNumber,
    int? ReceiverVatConditionId,
    long? TotalAmount,
    long? SubtotalAmount,
    long? TaxableAmount,
    long? NonTaxableAmount,
    long? ExemptAmount,
    long? TaxAmount,
    long? VatAmount,
    string? CurrencyId,
    decimal? ExchangeRate,
    string? Cae,
    DateOnly? CaeExpiry,
    XElement Raw);
