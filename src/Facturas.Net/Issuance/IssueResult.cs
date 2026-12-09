using System.Globalization;
using Facturas.Net.Internal;

namespace Facturas.Net;

/// <summary>Coordenadas de un comprobante: dónde se emitió o se intentó emitir.</summary>
/// <param name="SalesPoint">Punto de venta.</param>
/// <param name="VoucherType">Tipo de comprobante.</param>
/// <param name="Number">Número.</param>
public readonly record struct VoucherCoordinates(int SalesPoint, VoucherType VoucherType, long Number);

/// <summary>Fila de IVA de un comprobante emitido.</summary>
/// <param name="Id">Id de alícuota de ARCA.</param>
/// <param name="Rate">Porcentaje (21 = 21 %); <see langword="null"/> solo para un id que el SDK no conoce.</param>
/// <param name="Base">Base imponible, en centavos.</param>
/// <param name="Amount">Importe de IVA, en centavos.</param>
public sealed record VatRateTotal(int Id, decimal? Rate, long Base, long Amount);

/// <summary>Tributo de un comprobante emitido.</summary>
/// <param name="Id">Id de tributo de ARCA.</param>
/// <param name="Description">Descripción, si se informó.</param>
/// <param name="Base">Base imponible, en centavos.</param>
/// <param name="Rate">Alícuota en porcentaje.</param>
/// <param name="Amount">Importe, en centavos.</param>
public sealed record TaxTotal(int Id, string? Description, long Base, decimal Rate, long Amount);

/// <summary>Importes del comprobante tal como se enviaron y autorizaron, en centavos de la moneda del comprobante.</summary>
/// <param name="Total">Importe total.</param>
/// <param name="NetTaxed">Neto gravado.</param>
/// <param name="Untaxed">No gravado.</param>
/// <param name="Exempt">Exento.</param>
/// <param name="Vat">IVA.</param>
/// <param name="OtherTaxes">Tributos.</param>
/// <param name="VatRates">Filas de IVA (<c>AlicIva</c>); vacío en la clase C.</param>
/// <param name="Taxes">Tributos (<c>Tributos</c>).</param>
public sealed record VoucherTotals(
    long Total,
    long NetTaxed,
    long Untaxed,
    long Exempt,
    long Vat,
    long OtherTaxes,
    IReadOnlyList<VatRateTotal> VatRates,
    IReadOnlyList<TaxTotal> Taxes)
{
    internal static VoucherTotals From(WsfeVoucher voucher) => new(
        voucher.TotalAmount,
        voucher.NetAmount,
        voucher.NonTaxableAmount,
        voucher.ExemptAmount,
        voucher.VatAmount,
        voucher.TaxAmount,
        [.. (voucher.VatRates ?? []).Select(r => new VatRateTotal(r.Id, RateOf(r.Id), r.BaseAmount, r.Amount))],
        [.. (voucher.Taxes ?? []).Select(t => new TaxTotal(t.Id, t.Description, t.BaseAmount, t.Rate, t.Amount))]);

    private static decimal? RateOf(int id) =>
        Enum.IsDefined((VatRate)id) && ArcaDecimal.TryGetBasisPoints((VatRate)id, out var basisPoints) ? basisPoints / 100m : null;
}

/// <summary>Comprobante autorizado por ARCA.</summary>
/// <param name="Coordinates">Punto de venta, tipo y número.</param>
/// <param name="VoucherClass">Clase.</param>
/// <param name="Date">Fecha del comprobante.</param>
/// <param name="Header">Cabecera fiscal enviada.</param>
/// <param name="Cae">Código de autorización electrónico.</param>
/// <param name="CaeExpiry">Vencimiento del CAE.</param>
/// <param name="Amounts">Total calculado, enviado y ajuste de IVA.</param>
/// <param name="Totals">Importes enviados y autorizados.</param>
public sealed record IssuedVoucher(
    VoucherCoordinates Coordinates,
    VoucherClass VoucherClass,
    DateOnly Date,
    FiscalHeader Header,
    string Cae,
    DateOnly CaeExpiry,
    IssueAmounts Amounts,
    VoucherTotals Totals)
{
    /// <summary>URL que debe codificar el QR del comprobante impreso. Es <see langword="null"/> si el CAE no se puede codificar (nunca se pierde una autorización por el QR).</summary>
    public string? Qr { get; init; }

    /// <summary>JSON que lleva dentro el QR (campos en el orden de ARCA, sin espacios). Es <see langword="null"/> cuando <see cref="Qr"/> lo es.</summary>
    public string? QrPayload { get; init; }

    /// <summary>
    /// Agrega el QR calculado con lo que se envió a ARCA. Corre después de la escritura fiscal, así que nunca lanza: si algún dato no se puede
    /// codificar (por ejemplo un CAE que no tiene 14 dígitos), devuelve el comprobante sin QR.
    /// </summary>
    internal IssuedVoucher WithQr(string issuerTaxId)
    {
        if (!long.TryParse(issuerTaxId, NumberStyles.None, CultureInfo.InvariantCulture, out var taxId))
        {
            return this;
        }

        try
        {
            var code = ArcaQr.Build(new ArcaQrInput
            {
                TaxId = taxId,
                SalesPoint = Coordinates.SalesPoint,
                VoucherType = (int)Coordinates.VoucherType,
                Number = Coordinates.Number,
                Date = Date,
                Total = Totals.Total,
                Currency = Header.CurrencyId,
                ExchangeRate = Header.ExchangeRate,
                Cae = Cae,
                Document = new ArcaQrDocument(Header.DocumentType, Header.DocumentNumber),
            });
            return this with { Qr = code.Url, QrPayload = code.Json };
        }
        catch (ArcaValidationException)
        {
            return this;
        }
    }

    internal static IssuedVoucher From(WsfeVoucher sent, VoucherClass voucherClass, IssueAmounts amounts, string cae, DateOnly caeExpiry) => new(
        new VoucherCoordinates(sent.SalesPoint, (VoucherType)sent.VoucherType, sent.VoucherNumber),
        voucherClass,
        sent.VoucherDate,
        FiscalHeader.From(sent),
        cae,
        caeExpiry,
        amounts,
        VoucherTotals.From(sent));
}

/// <summary>Autorización recuperada por coincidencia: el envío quedó indeterminado y la consulta halló exactamente el comprobante enviado.</summary>
/// <param name="Attempt">El envío indeterminado.</param>
/// <param name="Lookup">El comprobante hallado en ARCA.</param>
public sealed record RecoveredAuthorization(IndeterminateAttempt Attempt, VoucherSummary Lookup);

/// <summary>
/// Resultado fiscal de una emisión. Los resultados fiscales se devuelven, no se lanzan: <see cref="Authorized"/>, <see cref="Rejected"/>,
/// <see cref="Indeterminate"/> y <see cref="Conflict"/>. Los errores de input y de configuración sí se lanzan, siempre antes de escribir en ARCA.
/// </summary>
public abstract record IssueResult
{
    private protected IssueResult()
    {
    }

    /// <summary>El comprobante WSFE enviado a ARCA; solo si se pidió <c>IncludeRequest</c> y el servicio fue <see cref="IssuanceService.Wsfe"/>.</summary>
    public WsfeVoucher? Request { get; init; }

    /// <summary>El <c>comprobanteCAERequest</c> enviado a ARCA, con su número; solo si se pidió <c>IncludeRequest</c> y el servicio fue <see cref="IssuanceService.Wsmtxca"/>.</summary>
    public WsmtxcaVoucher? WsmtxcaRequest { get; init; }

    /// <summary>ARCA autorizó el comprobante.</summary>
    /// <param name="Voucher">Comprobante autorizado.</param>
    public sealed record Authorized(IssuedVoucher Voucher) : IssueResult
    {
        /// <summary>Evidencia de la autorización directa; <see langword="null"/> si se recuperó por coincidencia (ver <see cref="Recovery"/>).</summary>
        public AuthorizationEvidence? Authorization { get; init; }

        /// <summary>Cómo se recuperó, si la autorización no fue directa.</summary>
        public RecoveredAuthorization? Recovery { get; init; }

        /// <summary>Indica que el envío quedó indeterminado y la autorización se probó consultando el número.</summary>
        public bool RecoveredByMatch => Recovery is not null;
    }

    /// <summary>ARCA rechazó el comprobante.</summary>
    /// <param name="Attempted">Coordenadas que se intentaron.</param>
    /// <param name="Issues">Errores y observaciones que motivaron el rechazo.</param>
    /// <param name="Authorization">Evidencia de la respuesta.</param>
    public sealed record Rejected(VoucherCoordinates Attempted, IReadOnlyList<ArcaFiscalIssue> Issues, AuthorizationEvidence Authorization) : IssueResult;

    /// <summary>No se pudo probar si ARCA autorizó o no el comprobante.</summary>
    /// <param name="Attempted">Coordenadas que se intentaron.</param>
    /// <param name="Attempt">El envío y por qué no concluyó.</param>
    /// <param name="Lookup">Qué pasó al consultar el número.</param>
    public sealed record Indeterminate(VoucherCoordinates Attempted, IndeterminateAttempt Attempt, IndeterminateLookup Lookup) : IssueResult;

    /// <summary>Otro comprobante ocupa el número reservado para esta emisión.</summary>
    /// <param name="Attempted">Coordenadas que se intentaron.</param>
    /// <param name="Found">Comprobante hallado en ese número.</param>
    /// <param name="Reason">Por qué se lo considera ajeno.</param>
    public sealed record Conflict(VoucherCoordinates Attempted, VoucherSummary Found, string Reason) : IssueResult
    {
        /// <summary>El envío indeterminado que llevó a la consulta; <see langword="null"/> si el conflicto se leyó de un registro ya resuelto.</summary>
        public IndeterminateAttempt? Attempt { get; init; }
    }
}
