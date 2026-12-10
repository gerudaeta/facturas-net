using System.Globalization;

namespace Facturas.Net;

/// <summary>Lo que se envió a WSFEX: el comprobante con el id de request y el número que tomó.</summary>
/// <param name="RequestId">Id del request (<c>Cmp.Id</c>).</param>
/// <param name="Number">Número de comprobante.</param>
/// <param name="Voucher">Contenido del comprobante.</param>
public sealed record ExportSentRequest(long RequestId, long Number, WsfexVoucher Voucher);

/// <summary>Comprobante de exportación autorizado por ARCA.</summary>
/// <param name="Coordinates">Punto de venta, tipo y número.</param>
/// <param name="RequestId">Id del request (<c>Cmp.Id</c>) con el que ARCA guardó el comprobante.</param>
/// <param name="Date">Fecha del comprobante.</param>
/// <param name="Header">Cabecera fiscal enviada.</param>
/// <param name="Cae">Código de autorización electrónico.</param>
/// <param name="CaeExpiry">Vencimiento del CAE.</param>
/// <param name="Amounts">Total calculado y enviado; nunca hay ajuste de IVA.</param>
public sealed record ExportIssuedVoucher(
    VoucherCoordinates Coordinates,
    long RequestId,
    DateOnly Date,
    ExportHeader Header,
    string Cae,
    DateOnly CaeExpiry,
    IssueAmounts Amounts)
{
    /// <summary>Clase del comprobante: siempre <c>E</c>.</summary>
    public string VoucherClass => "E";

    /// <summary>URL que debe codificar el QR del comprobante impreso. Es <see langword="null"/> si no se puede codificar (nunca se pierde una autorización por el QR).</summary>
    public string? Qr { get; init; }

    /// <summary>JSON que lleva dentro el QR. Es <see langword="null"/> cuando <see cref="Qr"/> lo es.</summary>
    public string? QrPayload { get; init; }

    /// <summary>Agrega el QR (sin documento del receptor). Corre después de la escritura fiscal, así que nunca lanza.</summary>
    internal ExportIssuedVoucher WithQr(string issuerTaxId, WsfexVoucher sent)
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
                Total = sent.TotalAmount,
                Currency = sent.CurrencyId,
                ExchangeRate = sent.ExchangeRate,
                Cae = Cae,
            });
            return this with { Qr = code.Url, QrPayload = code.Json };
        }
        catch (ArcaValidationException)
        {
            return this;
        }
    }
}

/// <summary>Autorización recuperada por coincidencia: el envío quedó indeterminado y la consulta halló exactamente el comprobante enviado.</summary>
/// <param name="Attempt">Lo que ARCA respondió al envío (o la evidencia vacía de una reserva).</param>
/// <param name="Lookup">El comprobante hallado en ARCA.</param>
public sealed record ExportRecoveredAuthorization(WsfexAuthorizationOutcome Attempt, ExportVoucherSummary Lookup);

/// <summary>
/// Resultado fiscal de la emisión de un comprobante de exportación. Igual que <see cref="IssueResult"/>, los resultados fiscales se devuelven y
/// los errores de input y de configuración se lanzan antes de escribir en ARCA. La evidencia de ARCA es el propio
/// <see cref="WsfexAuthorizationOutcome"/>, que no lleva la respuesta cruda.
/// </summary>
public abstract record ExportIssueResult
{
    private protected ExportIssueResult()
    {
    }

    /// <summary>Lo que se envió a ARCA (con el id y el número que tomó); solo si se pidió <c>IncludeRequest</c>.</summary>
    public ExportSentRequest? Request { get; init; }

    /// <summary>ARCA autorizó el comprobante.</summary>
    /// <param name="Voucher">Comprobante autorizado.</param>
    public sealed record Authorized(ExportIssuedVoucher Voucher) : ExportIssueResult
    {
        /// <summary>Evidencia de la autorización directa; <see langword="null"/> si se recuperó por coincidencia (ver <see cref="Recovery"/>).</summary>
        public WsfexAuthorizationOutcome? Authorization { get; init; }

        /// <summary>Cómo se recuperó, si la autorización no fue directa.</summary>
        public ExportRecoveredAuthorization? Recovery { get; init; }

        /// <summary>Indica que el envío quedó indeterminado y la autorización se probó consultando el número.</summary>
        public bool RecoveredByMatch => Recovery is not null;
    }

    /// <summary>ARCA rechazó el comprobante.</summary>
    /// <param name="Attempted">Coordenadas que se intentaron.</param>
    /// <param name="Issues">Errores y observaciones que motivaron el rechazo.</param>
    /// <param name="Authorization">Evidencia de la respuesta.</param>
    public sealed record Rejected(VoucherCoordinates Attempted, IReadOnlyList<ArcaFiscalIssue> Issues, WsfexAuthorizationOutcome Authorization) : ExportIssueResult;

    /// <summary>No se pudo probar si ARCA autorizó o no el comprobante.</summary>
    /// <param name="Attempted">Coordenadas que se intentaron.</param>
    /// <param name="Attempt">El envío y por qué no concluyó.</param>
    /// <param name="Lookup">Qué pasó al consultar el número.</param>
    public sealed record Indeterminate(VoucherCoordinates Attempted, WsfexAuthorizationOutcome Attempt, IndeterminateLookup Lookup) : ExportIssueResult;

    /// <summary>Otro comprobante ocupa el número reservado para esta emisión.</summary>
    /// <param name="Attempted">Coordenadas que se intentaron.</param>
    /// <param name="Attempt">El envío que llevó a la consulta.</param>
    /// <param name="Found">Comprobante hallado en ese número.</param>
    /// <param name="Reason">Por qué se lo considera ajeno.</param>
    public sealed record Conflict(VoucherCoordinates Attempted, WsfexAuthorizationOutcome Attempt, ExportVoucherSummary Found, string Reason) : ExportIssueResult;
}
