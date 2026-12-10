namespace Facturas.Net;

/// <summary>Cabecera fiscal de un comprobante, tal como se enviaría a ARCA.</summary>
/// <param name="Concept">Concepto.</param>
/// <param name="DocumentType">Tipo de documento del receptor (<c>DocTipo</c>).</param>
/// <param name="DocumentNumber">Número de documento del receptor (<c>DocNro</c>); 0 para consumidor final sin identificar.</param>
/// <param name="ReceiverVatConditionId">Condición frente al IVA del receptor (<c>CondicionIVAReceptorId</c>).</param>
/// <param name="CurrencyId">Id de moneda de ARCA.</param>
/// <param name="ExchangeRate">Cotización; 1 en pesos.</param>
/// <param name="ServiceStartDate">Inicio del servicio, si el concepto lo incluye.</param>
/// <param name="ServiceEndDate">Fin del servicio, si el concepto lo incluye.</param>
/// <param name="PaymentDueDate">Vencimiento de pago, si existe.</param>
public sealed record FiscalHeader(
    Concept Concept,
    int DocumentType,
    long DocumentNumber,
    int ReceiverVatConditionId,
    string CurrencyId,
    decimal ExchangeRate,
    DateOnly? ServiceStartDate = null,
    DateOnly? ServiceEndDate = null,
    DateOnly? PaymentDueDate = null)
{
    /// <summary>Cabecera de un comprobante WSFE ya derivado (con cotización).</summary>
    internal static FiscalHeader From(WsfeVoucher voucher) => new(
        (Concept)voucher.Concept,
        voucher.DocumentType,
        voucher.DocumentNumber,
        voucher.ReceiverVatConditionId,
        voucher.CurrencyId,
        voucher.ExchangeRate ?? (voucher.CurrencyId == Currency.PesoId ? 1m : throw new ArcaInvariantException("A foreign-currency voucher has no exchange rate.")),
        voucher.ServiceStartDate,
        voucher.ServiceEndDate,
        voucher.PaymentDueDate);
}

/// <summary>Lo que <see cref="ArcaClient.Preview(IssueRequest, IssuanceService)"/> enviaría a ARCA, calculado sin hacer ninguna llamada.</summary>
/// <param name="VoucherClass">Clase derivada.</param>
/// <param name="VoucherType">Tipo de comprobante derivado.</param>
/// <param name="Date">Fecha del comprobante.</param>
/// <param name="Header">Cabecera fiscal.</param>
/// <param name="Amounts">Total calculado, enviado y ajuste de IVA, en centavos.</param>
/// <param name="Request">
/// Comprobante WSFE completo. Su <see cref="WsfeVoucher.VoucherNumber"/> es 0: el número se asigna al emitir. Con WSMTXCA es la cabecera derivada
/// (con el IVA por alícuota ya conciliado con las líneas); lo que se enviaría es <see cref="WsmtxcaRequest"/>.
/// </param>
public record IssuePreview(
    VoucherClass VoucherClass,
    VoucherType VoucherType,
    DateOnly Date,
    FiscalHeader Header,
    IssueAmounts Amounts,
    WsfeVoucher Request)
{
    /// <summary>Servicio para el que se calculó la vista previa.</summary>
    public IssuanceService Service { get; init; }

    /// <summary>
    /// Con <see cref="IssuanceService.Wsmtxca"/>, el <c>comprobanteCAERequest</c> que se enviaría, con sus líneas y sin número
    /// (<see cref="WsmtxcaVoucher.VoucherNumber"/> es <see langword="null"/>); con WSFE es <see langword="null"/>.
    /// </summary>
    public WsmtxcaVoucher? WsmtxcaRequest { get; init; }
}

/// <summary>Lo que <see cref="ArcaClient.PreviewCreditNoteAsync(CreditNoteRequest, LookupOptions?, CancellationToken)"/> enviaría a ARCA, más los originales que consultó.</summary>
/// <param name="VoucherClass">Clase derivada (la del original).</param>
/// <param name="VoucherType">Tipo de comprobante de la nota.</param>
/// <param name="Date">Fecha de la nota.</param>
/// <param name="Header">Cabecera fiscal.</param>
/// <param name="Amounts">Total calculado, enviado y ajuste de IVA, en centavos.</param>
/// <param name="Request">Comprobante WSFE completo; su <see cref="WsfeVoucher.VoucherNumber"/> es 0.</param>
/// <param name="Originals">Los originales consultados, en el orden pedido; <see langword="null"/> en una nota por período.</param>
public sealed record NotePreview(
    VoucherClass VoucherClass,
    VoucherType VoucherType,
    DateOnly Date,
    FiscalHeader Header,
    IssueAmounts Amounts,
    WsfeVoucher Request,
    IReadOnlyList<VoucherSummary>? Originals) : IssuePreview(VoucherClass, VoucherType, Date, Header, Amounts, Request);
