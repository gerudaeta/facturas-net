using System.Globalization;
using System.Xml.Linq;

namespace Facturas.Net.Internal;

/// <summary>
/// Interpreta las respuestas de WSMTXCA con los mismos desvíos que el original: la respuesta puede venir envuelta de varias formas, un
/// elemento repetido o único siempre es lista, y todo valor llega como texto. Un campo ausente no es lo mismo que uno vacío.
/// </summary>
internal static class WsmtxcaResponseMapper
{
    internal const int NoVouchersCode = 1502;
    internal const int VoucherNotFoundCode = 1503;
    private const string UnknownIssueMessage = "Unknown WSMTXCA issue";
    private const string DefaultServiceErrorMessage = "WSMTXCA returned a service error";
    private const string MissingIssueDateMessage = "WSMTXCA did not return the voucher issue date";
    private const string IssueSeparator = " | ";
    private const string ErrorPrefix = "Error";
    private const string ObservationPrefix = "Obs";
    private const string CompactDateFormat = "yyyyMMdd";
    private const string IsoDateFormat = "yyyy-MM-dd";
    private const int IsoDateLength = 10;
    private const string ApprovedCode = "A";
    private const string ApprovedWithObservationsCode = "O";
    private const string RejectedCode = "R";
    private const string Yes = "S";
    private const long MaxVoucherNumber = 99_999_999;
    private const long MaxSalesPoint = 99_999;
    private const long MaxVoucherType = 999;
    private static readonly ArcaService _service = ArcaService.Wsmtxca;

    private static readonly Dictionary<string, string[]> _wrappers = new()
    {
        [WsmtxcaRequestBuilder.AuthorizeOperation] = ["autorizarComprobanteResponse", "autorizarComprobanteResult", "comprobanteCAEResponse", "comprobanteCAEReponse"],
        [WsmtxcaRequestBuilder.QueryOperation] = ["consultarComprobanteResponse", "consultaComprobanteResponse", "consultarComprobanteResult"],
        [WsmtxcaRequestBuilder.SalesPointsOperation] = ["consultarPuntosVentaResponse", "consultarPuntosVentaResult"],
        [WsmtxcaRequestBuilder.LastAuthorizedOperation] = ["consultarUltimoComprobanteAutorizadoResponse", "consultaUltimoComprobanteAutorizadoResponse", "consultarUltimoComprobanteAutorizadoResult"],
    };

    /// <summary>Desenvuelve la respuesta de la operación: el primer hijo con alguno de los nombres conocidos, o el propio elemento del <c>Body</c>.</summary>
    internal static XElement Unwrap(XElement bodyEntry, string operation) =>
        _wrappers[operation].Select(name => Record(Child(bodyEntry, name))).FirstOrDefault(found => found is not null) ?? bodyEntry;

    // --- autorizarComprobante ---

    internal static WsmtxcaAuthorizationResponse Authorization(XElement raw)
    {
        var payload = Record(Child(raw, "comprobanteResponse"))
            ?? Record(Child(raw, "comprobanteCAEResponse"))
            ?? Record(Child(raw, "comprobanteCAEReponse"))
            ?? raw;
        var result = ParseResult(Text(First(Child(raw, "resultado"), Child(payload, "resultado"))));
        var cae = Text(First(Child(payload, "CAE"), Child(payload, "codigoAutorizacion"), Child(raw, "codigoAutorizacion")));
        var expiry = ParseDate(Text(First(Child(payload, "fechaVencimientoCAE"), Child(payload, "fechaVencimiento"), Child(raw, "fechaVencimiento"))));

        // Un número presente en el comprobante nunca se reemplaza por el de nivel superior, aunque venga vacío.
        var numberElement = Child(payload, "numeroComprobante") ?? Child(raw, "numeroComprobante");
        long? number = null;
        var invalid = false;
        if (numberElement is not null)
        {
            number = ParseInteger(numberElement.Value, 1, MaxVoucherNumber);
            invalid = number is null;
        }

        return new WsmtxcaAuthorizationResponse(
            result,
            cae,
            expiry,
            number,
            invalid,
            Issues(raw, WsmtxcaRequestBuilder.AuthorizeOperation, ArcaIssueSource.Error),
            Issues(raw, WsmtxcaRequestBuilder.AuthorizeOperation, ArcaIssueSource.Observation));
    }

    // --- consultarUltimoComprobanteAutorizado ---

    /// <summary>El último número autorizado: 0 si todos los errores son 1502, un error de servicio si hay otros, y 0 a 99.999.999 estricto si no hay errores.</summary>
    internal static long LastAuthorized(XElement raw)
    {
        var operation = WsmtxcaRequestBuilder.LastAuthorizedOperation;
        var errors = Issues(raw, operation, ArcaIssueSource.Error);
        if (errors.Count > 0 && errors.All(e => e.Code == NoVouchersCode))
        {
            return 0;
        }

        ThrowIfErrors(operation, errors);
        var element = First(Child(raw, "numeroComprobante"), Child(raw, "cbteNro"), Child(raw, "nroComprobante"));
        return (element is null ? null : ParseInteger(element.Value, 0, MaxVoucherNumber))
            ?? throw new ArcaInvalidSoapResponseException("Invalid WSMTXCA last authorized number");
    }

    // --- consultarPuntosVenta ---

    internal static IReadOnlyList<WsmtxcaSalesPoint> SalesPoints(XElement raw)
    {
        var operation = WsmtxcaRequestBuilder.SalesPointsOperation;
        ThrowIfErrors(operation, Issues(raw, operation, ArcaIssueSource.Error));
        var entries = Record(Child(raw, "arrayPuntosVenta"))?.Elements().Where(e => e.Name.LocalName == "puntoVenta") ?? [];
        return [.. entries.Select(entry => new WsmtxcaSalesPoint(
            (int)StrictInteger(Child(entry, "numeroPuntoVenta"), "numeroPuntoVenta", 1, MaxSalesPoint),
            string.Equals(Child(entry, "bloqueado")?.Value.Trim(), Yes, StringComparison.OrdinalIgnoreCase),
            ParseDate(Text(Child(entry, "fechaBaja")))))];
    }

    // --- consultarComprobante ---

    /// <summary>El comprobante consultado, <see langword="null"/> si todos los errores son 1503.</summary>
    internal static WsmtxcaVoucherInfo? Voucher(XElement raw)
    {
        var operation = WsmtxcaRequestBuilder.QueryOperation;
        var errors = Issues(raw, operation, ArcaIssueSource.Error);
        if (errors.Count > 0 && errors.All(e => e.Code == VoucherNotFoundCode))
        {
            return null;
        }

        ThrowIfErrors(operation, errors);
        var voucher = Record(Child(raw, "comprobanteResponse")) ?? Record(Child(raw, "comprobante")) ?? Record(Child(raw, "cmp"));
        return voucher is null
            ? throw new ArcaServiceException(MissingIssueDateMessage, null, _service, operation, Issues(raw, operation, ArcaIssueSource.Observation))
            : VoucherInfo(voucher);
    }

    private static WsmtxcaVoucherInfo VoucherInfo(XElement v) => new(
        StrictOptional(Child(v, "numeroComprobante"), "numeroComprobante", 1, MaxVoucherNumber),
        ParseDate(Text(First(Child(v, "fechaEmision"), Child(v, "fecha"), Child(v, "CbteFch")))),
        (int?)StrictOptional(Child(v, "numeroPuntoVenta"), "numeroPuntoVenta", 1, MaxSalesPoint),
        (int?)StrictOptional(Child(v, "codigoTipoComprobante"), "codigoTipoComprobante", 1, MaxVoucherType),
        OptionalInt(Child(v, "codigoConcepto")),
        OptionalInt(Child(v, "codigoTipoDocumento")),
        Text(Child(v, "numeroDocumento")),
        OptionalInt(Child(v, "condicionIVAReceptor")),
        Cents(Child(v, "importeTotal")),
        Cents(Child(v, "importeSubtotal")),
        Cents(Child(v, "importeGravado")),
        Cents(Child(v, "importeNoGravado")),
        Cents(Child(v, "importeExento")),
        // Un comprobante sin tributos no trae ni el importe ni el detalle, y su importe de tributos es cero.
        Cents(Child(v, "importeOtrosTributos")) ?? (Child(v, "arrayOtrosTributos") is null ? 0 : null),
        VatTotal(Child(v, "arraySubtotalesIVA")),
        Text(Child(v, "codigoMoneda")),
        Decimal(Text(Child(v, "cotizacionMoneda"))),
        Text(First(Child(v, "codigoAutorizacion"), Child(v, "CAE"))),
        ParseDate(Text(First(Child(v, "fechaVencimiento"), Child(v, "fechaVencimientoCAE")))),
        v);

    private static long? VatTotal(XElement? subtotals)
    {
        var amounts = (Record(subtotals)?.Elements().Where(e => e.Name.LocalName == "subtotalIVA") ?? [])
            .Select(e => Cents(Child(e, "importe")))
            .OfType<long>()
            .ToList();
        return amounts.Count > 0 ? amounts.Sum() : null;
    }

    // --- errores y observaciones ---

    /// <summary>Errores u observaciones (<c>codigoDescripcion</c>, objeto o lista) con su origen, categoría y nivel según la operación.</summary>
    internal static IReadOnlyList<ArcaFiscalIssue> Issues(XElement raw, string operation, ArcaIssueSource source)
    {
        var container = Record(Child(raw, source == ArcaIssueSource.Error ? "arrayErrores" : "arrayObservaciones"));
        var authorize = operation == WsmtxcaRequestBuilder.AuthorizeOperation;
        var category = source == ArcaIssueSource.Observation
            ? ArcaIssueCategory.Observation
            : authorize ? ArcaIssueCategory.Business : ArcaIssueCategory.Unknown;
        return [.. (container?.Elements().Where(e => e.Name.LocalName == "codigoDescripcion") ?? []).Select(entry => new ArcaFiscalIssue(
            ParseInteger(Child(entry, "codigo")?.Value, 0, int.MaxValue) is { } code ? (int)code : 0,
            Child(entry, "descripcion")?.Value.Trim() ?? UnknownIssueMessage)
        {
            Source = source,
            Category = category,
            ResultLevel = authorize ? ArcaFiscalResultLevel.Operation : null,
        })];
    }

    internal static void ThrowIfErrors(string operation, IReadOnlyList<ArcaFiscalIssue> errors)
    {
        if (errors.Count > 0)
        {
            throw ServiceError(operation, errors);
        }
    }

    private static ArcaServiceException ServiceError(string operation, IReadOnlyList<ArcaFiscalIssue> issues)
    {
        var message = string.Join(IssueSeparator, issues.Select(Format));
        return new ArcaServiceException(
            message.Length == 0 ? DefaultServiceErrorMessage : message,
            issues[0].Code.ToString(CultureInfo.InvariantCulture),
            _service,
            operation,
            issues);
    }

    private static string Format(ArcaFiscalIssue issue) =>
        $"{(issue.Source == ArcaIssueSource.Error ? ErrorPrefix : ObservationPrefix)}{(issue.Code == 0 ? "" : " " + issue.Code.ToString(CultureInfo.InvariantCulture))}: {issue.Message}";

    // --- lectura de valores ---

    internal static XElement? Child(XElement? parent, string name) => parent is null ? null : SoapTransport.Child(parent, name);

    // Como un objeto de JavaScript: solo un elemento con hijos es un registro; uno vacío o con solo texto es un valor.
    private static XElement? Record(XElement? element) => element is { HasElements: true } ? element : null;

    // El primer campo presente (aunque venga vacío), como el operador ?? de JavaScript sobre undefined/null.
    private static XElement? First(params XElement?[] candidates) => candidates.FirstOrDefault(c => c is not null);

    internal static string? Text(XElement? element)
    {
        var value = element?.Value.Trim();
        return string.IsNullOrEmpty(value) ? null : value;
    }

    // Entero decimal explícito: solo dígitos tras recortar espacios. Vacío, signos, fracciones y exponentes se rechazan.
    private static long? ParseInteger(string? text, long min, long max) =>
        long.TryParse(text?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value >= min && value <= max ? value : null;

    private static long StrictInteger(XElement? element, string field, long min, long max) =>
        (element is null ? null : ParseInteger(element.Value, min, max)) ?? throw new ArcaInvalidSoapResponseException($"Invalid WSMTXCA {field}");

    // Solo un campo ausente es opcional: presente y mal formado es una respuesta inválida.
    private static long? StrictOptional(XElement? element, string field, long min, long max) =>
        element is null ? null : StrictInteger(element, field, min, max);

    internal static int? OptionalInt(XElement? element) =>
        int.TryParse(Text(element), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value) ? value : null;

    internal static decimal? Decimal(string? text) =>
        decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) ? value : null;

    // El importe llega como decimal (por ejemplo "121.00" o "10.5"): se lee exacto, sin double, y debe caer en centavos enteros.
    internal static long? Cents(XElement? element)
    {
        if (Decimal(Text(element)) is not { } value)
        {
            return null;
        }

        var cents = value * 100m;
        return cents == decimal.Truncate(cents) && cents >= long.MinValue && cents <= long.MaxValue ? (long)cents : null;
    }

    /// <summary>Acepta <c>AAAAMMDD</c> o <c>AAAA-MM-DD</c> seguido de lo que sea (hora, zona); cualquier otra cosa o una fecha inexistente es ausente.</summary>
    internal static DateOnly? ParseDate(string? text)
    {
        if (text is null)
        {
            return null;
        }

        if (text.Length == CompactDateFormat.Length && DateOnly.TryParseExact(text, CompactDateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var compact))
        {
            return compact;
        }

        return text.Length >= IsoDateLength && DateOnly.TryParseExact(text[..IsoDateLength], IsoDateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var iso) ? iso : null;
    }

    private static WsfeResult? ParseResult(string? text) => text?.ToUpperInvariant() switch
    {
        null => null,
        ApprovedCode => WsfeResult.Approved,
        ApprovedWithObservationsCode => WsfeResult.ApprovedWithObservations,
        RejectedCode => WsfeResult.Rejected,
        _ => WsfeResult.Unknown,
    };
}
