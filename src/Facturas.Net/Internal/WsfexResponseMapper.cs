using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Facturas.Net.Internal;

/// <summary>
/// Interpreta las respuestas de WSFEX. Una fila repetida o única siempre se lee como lista, las filas nil se saltean y el wire trae todo como texto.
/// Un campo accesorio mal formado queda ausente; uno obligatorio mal formado es una respuesta inválida.
/// </summary>
internal static partial class WsfexResponseMapper
{
    internal const int NotFoundCode = 1020;
    private const string Yes = "S";
    private const string No = "N";
    private const string PermitFound = "OK";
    private const string PermitNotFound = "NO";
    private const string UnknownErrorMessage = "Unknown WSFEX error";
    private const string DateFormat = "yyyyMMdd";
    private const string EmptyIncotermsDetail = "0";
    private const int ActivityIdLength = 6;
    private const long MaxRequestId = 999_999_999_999_999;
    private const long MaxVoucherNumber = 99_999_999;
    private const long MaxSalesPoint = 99_999;
    private const long MaxVoucherType = 999;
    private const decimal CentsPerUnit = 100m;
    private static readonly ArcaService _service = ArcaService.Wsfex;

    /// <summary>Desenvuelve <c>{op}Result</c> (o el propio elemento si no está).</summary>
    internal static XElement Result(XElement bodyEntry, string operation) =>
        SoapTransport.Child(bodyEntry, operation + "Result") ?? bodyEntry;

    /// <summary>
    /// El error de <c>FEXErr</c>: ARCA informa uno solo y <c>ErrCode</c> 0 significa ninguno. Algunas respuestas escriben <c>Errmsg</c>.
    /// Un código no numérico queda en 0 (el mensaje se conserva).
    /// </summary>
    internal static IReadOnlyList<ArcaFiscalIssue> Errors(XElement result)
    {
        var error = Record(Find(result, "FEXErr"));
        var code = Text(error, "ErrCode");
        if (code is null || code.All(c => c == '0'))
        {
            return [];
        }

        var number = Parse(code, 0, int.MaxValue) is { } parsed ? (int)parsed : 0;
        return [new ArcaFiscalIssue(number, Text(error, "ErrMsg") ?? Text(error, "Errmsg") ?? UnknownErrorMessage)];
    }

    internal static bool AreAllNotFound(IReadOnlyList<ArcaFiscalIssue> errors) =>
        errors.Count > 0 && errors.All(e => e.Code == NotFoundCode);

    /// <summary>Lanza <see cref="ArcaServiceException"/> con el error de la respuesta, si lo hay.</summary>
    internal static void ThrowIfErrors(XElement result, string operation)
    {
        var errors = Errors(result);
        if (errors.Count > 0)
        {
            throw ServiceError(operation, errors);
        }
    }

    internal static ArcaServiceException ServiceError(string operation, IReadOnlyList<ArcaFiscalIssue> errors)
    {
        var first = errors[0];
        var code = first.Code == 0 ? null : first.Code.ToString(CultureInfo.InvariantCulture);
        return new ArcaServiceException(code is null ? first.Message : $"({code}) {first.Message}", code, _service, operation, errors);
    }

    // --- operaciones ---

    internal static long LastRequestId(XElement result) =>
        Strict(Find(Record(Find(result, "FEXResultGet")), "Id"), "Id", 0, MaxRequestId);

    internal static long LastVoucherNumber(XElement result) =>
        Strict(Find(Record(Find(result, "FEXResult_LastCMP")), "Cbte_nro"), "Cbte_nro", 0, MaxVoucherNumber);

    internal static IReadOnlyList<WsfexCatalogEntry> Catalog(XElement result, string rowName, string idField, string descriptionField) =>
        [.. Rows(result, rowName).Select(row => Text(row, idField) is { } id ? new WsfexCatalogEntry(id, Text(row, descriptionField) ?? string.Empty) : null).OfType<WsfexCatalogEntry>()];

    internal static IReadOnlyList<WsfexCountryTaxId> CountryTaxIds(XElement result) =>
        [.. Rows(result, "ClsFEXResponse_DST_cuit").Select(row => Text(row, "DST_CUIT") is { } taxId ? new WsfexCountryTaxId(taxId, Text(row, "DST_Ds") ?? string.Empty) : null).OfType<WsfexCountryTaxId>()];

    internal static IReadOnlyList<WsfexCatalogEntry> Activities(XElement result) =>
        [.. Rows(result, "ClsFEXResponse_ActividadTipo").Select(row => ActivityId(Text(row, "Id")) is { } id ? new WsfexCatalogEntry(id, Text(row, "Desc") ?? string.Empty) : null).OfType<WsfexCatalogEntry>()];

    /// <summary>ARCA responde <c>Pve_Bloqueado</c> como <c>S</c>/<c>N</c> y la <c>Pve_FchBaja</c> de un punto activo vacía, nil o con texto.</summary>
    internal static IReadOnlyList<WsfexSalesPoint> SalesPoints(XElement result) =>
        [.. Rows(result, "ClsFEXResponse_PtoVenta").Select(row => new WsfexSalesPoint(
            (int)Strict(Find(row, "Pve_Nro"), "Pve_Nro", 1, MaxSalesPoint),
            string.Equals(Text(row, "Pve_Bloqueado"), Yes, StringComparison.OrdinalIgnoreCase),
            Date(Text(row, "Pve_FchBaja"))))];

    internal static WsfexExchangeRate ExchangeRate(XElement result, string currencyId)
    {
        var raw = Record(Find(result, "FEXResultGet"));
        return Decimal(Text(raw, "Mon_ctz")) is { } rate && Date(Text(raw, "Mon_fecha")) is { } date
            ? new WsfexExchangeRate(currencyId, rate, date)
            : throw new ArcaInvalidSoapResponseException("Invalid WSFEX exchange rate");
    }

    internal static bool PermitStatus(XElement result)
    {
        var status = Text(Record(Find(result, "FEXResultGet")), "Status");
        if (string.Equals(status, PermitFound, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return string.Equals(status, PermitNotFound, StringComparison.OrdinalIgnoreCase)
            ? false
            : throw new ArcaInvalidSoapResponseException("Invalid WSFEX permit status");
    }

    /// <summary>El comprobante de <c>FEXGetCMP</c>, o <see langword="null"/> si la respuesta no trae <c>FEXResultGet</c>.</summary>
    internal static WsfexVoucherInfo? Voucher(XElement result)
    {
        var raw = Record(Find(result, "FEXResultGet"));
        if (raw is null)
        {
            return null;
        }

        return new WsfexVoucherInfo
        {
            VoucherType = (int)Strict(Find(raw, "Cbte_tipo") ?? Find(raw, "Cbte_Tipo"), "Cbte_tipo", 1, MaxVoucherType),
            SalesPoint = (int)Strict(Find(raw, "Punto_vta"), "Punto_vta", 1, MaxSalesPoint),
            Number = Strict(Find(raw, "Cbte_nro"), "Cbte_nro", 1, MaxVoucherNumber),
            Destination = (int)Strict(Find(raw, "Dst_cmp"), "Dst_cmp", 0, int.MaxValue),
            ReceiverName = Text(raw, "Cliente") ?? string.Empty,
            ReceiverAddress = Text(raw, "Domicilio_cliente") ?? string.Empty,
            CurrencyId = Text(raw, "Moneda_Id") ?? string.Empty,
            TotalAmount = RequiredCents(Text(raw, "Imp_total"), "Imp_total"),
            Items = [.. Rows(raw, "Items", "Item").Select(Item)],
            Id = Parse(Text(raw, "Id"), 0, MaxRequestId),
            VoucherDate = Date(Text(raw, "Fecha_cbte")),
            ExportType = (int?)Parse(Text(raw, "Tipo_expo"), 0, int.MaxValue),
            PermitExists = Flag(Text(raw, "Permiso_existente")),
            Permits = Details(raw, "Permisos", "Permiso", Permit),
            ReceiverCountryTaxId = TaxId(Text(raw, "Cuit_pais_cliente")),
            ReceiverTaxId = Text(raw, "Id_impositivo"),
            ExchangeRate = Decimal(Text(raw, "Moneda_ctz")),
            SameCurrencyForeignCancellation = Flag(Text(raw, "CanMisMonExt")),
            CommercialObservations = Text(raw, "Obs_comerciales"),
            Observations = Text(raw, "Obs"),
            AssociatedVouchers = Details(raw, "Cmps_asoc", "Cmp_asoc", AssociatedVoucher),
            PaymentTerms = Text(raw, "Forma_pago"),
            Incoterms = Text(raw, "Incoterms"),
            IncotermsDetail = Text(raw, "Incoterms_Ds") is { } detail && detail != EmptyIncotermsDetail ? detail : null,
            Language = (int?)Parse(Text(raw, "Idioma_cbte"), 0, int.MaxValue),
            PaymentDate = Date(Text(raw, "Fecha_pago")),
            Activities = Details(raw, "Actividades", "Actividad", row => ActivityId(Text(row, "Id")) is { } id ? new WsfexActivity(id) : null),
            Result = Text(raw, "Resultado")?.ToUpperInvariant(),
            Cae = Text(raw, "Cae"),
            CaeExpiry = Date(Text(raw, "Fch_venc_Cae")),
            AuthorizedAt = Date(Text(raw, "Fecha_cbte_cae")),
            ObservationReasons = Reasons(Text(raw, "Motivos_Obs")),
        };
    }

    // --- detalles del comprobante ---

    // N12,6 necesita hasta 18 dígitos, más de los que guarda un double: se lee como decimal exacto.
    private static WsfexItem Item(XElement row) =>
        new()
        {
            Code = Text(row, "Pro_codigo"),
            Description = Text(row, "Pro_ds") ?? string.Empty,
            Quantity = Decimal(Text(row, "Pro_qty")),
            Unit = (int)Strict(Find(row, "Pro_umed"), "Pro_umed", 0, int.MaxValue),
            UnitPrice = Decimal(Text(row, "Pro_precio_uni")),
            Discount = Decimal(Text(row, "Pro_bonificacion")),
            Amount = RequiredCents(Text(row, "Pro_total_item"), "Pro_total_item"),
        };

    private static WsfexPermit? Permit(XElement row) =>
        Text(row, "Id_permiso") is { } id && Parse(Text(row, "Dst_merc"), 0, int.MaxValue) is { } destination ? new WsfexPermit(id, (int)destination) : null;

    private static WsfexAssociatedVoucher? AssociatedVoucher(XElement row)
    {
        var type = Parse(Text(row, "Cbte_tipo") ?? Text(row, "Cbte_Tipo"), 0, int.MaxValue);
        var salesPoint = Parse(Text(row, "Cbte_punto_vta"), 0, int.MaxValue);
        var number = Parse(Text(row, "Cbte_nro"), 0, long.MaxValue);
        return type is null || salesPoint is null || number is null
            ? null
            : new WsfexAssociatedVoucher((int)type, (int)salesPoint, number.Value, TaxId(Text(row, "Cbte_cuit")));
    }

    // Un detalle faltante o con alguna fila incompleta queda ausente: nunca se inventa evidencia parcial.
    private static IReadOnlyList<T>? Details<T>(XElement parent, string containerName, string rowName, Func<XElement, T?> map)
        where T : class
    {
        var rows = Rows(parent, containerName, rowName).ToList();
        if (rows.Count == 0)
        {
            return null;
        }

        var mapped = new List<T>(rows.Count);
        foreach (var row in rows)
        {
            if (map(row) is not { } value)
            {
                return null;
            }

            mapped.Add(value);
        }

        return mapped;
    }

    /// <summary><c>Motivos_Obs</c> es un C40 sin documentar: una lista de códigos numéricos son N observaciones; cualquier otro texto, una sola.</summary>
    internal static IReadOnlyList<ArcaFiscalIssue> Reasons(string? text, ArcaIssueCategory category = ArcaIssueCategory.Observation)
    {
        if (text is null)
        {
            return [];
        }

        if (!CodeList().IsMatch(text))
        {
            return [Observation(0, text, category)];
        }

        return [.. NonDigits().Split(text).Where(token => token.Length > 0).Select(token =>
        {
            var code = Parse(token, 0, int.MaxValue) is { } parsed ? (int)parsed : 0;
            return Observation(code, code.ToString(CultureInfo.InvariantCulture), category);
        })];
    }

    private static ArcaFiscalIssue Observation(int code, string message, ArcaIssueCategory category) =>
        new(code, message) { Source = ArcaIssueSource.Observation, Category = category, ResultLevel = ArcaFiscalResultLevel.Header };

    // ARCA responde el código NAES como número, que pierde su cero inicial.
    private static string? ActivityId(string? text) =>
        text is not null && text.All(char.IsAsciiDigit) && !text.All(c => c == '0') ? text.PadLeft(ActivityIdLength, '0') : null;

    // Cuit_pais_cliente y Cbte_cuit son long obligatorios en el servicio: ARCA rellena 0.
    private static string? TaxId(string? text) => text is not null && text.All(char.IsAsciiDigit) && !text.All(c => c == '0') ? text : null;

    internal static bool? Flag(string? text) => text?.ToUpperInvariant() switch
    {
        Yes => true,
        No => false,
        _ => null,
    };

    // --- lectura de XML y números ---

    /// <summary>Las filas <paramref name="rowName"/> de un contenedor; una fila nil (sin hijos) se saltea.</summary>
    private static IEnumerable<XElement> Rows(XElement parent, string containerName, string rowName) =>
        RowsOf(Find(parent, containerName), rowName);

    private static IEnumerable<XElement> Rows(XElement result, string rowName) => RowsOf(Find(result, "FEXResultGet"), rowName);

    private static IEnumerable<XElement> RowsOf(XElement? container, string rowName) =>
        container?.Elements().Where(e => e.Name.LocalName == rowName && e.HasElements) ?? [];

    // Un elemento sin hijos (por ejemplo xsi:nil) está ausente.
    internal static XElement? Record(XElement? element) => element is { HasElements: true } ? element : null;

    internal static XElement? Find(XElement? parent, string name) => parent is null ? null : SoapTransport.Child(parent, name);

    internal static string? Text(XElement? parent, string name)
    {
        var value = Find(parent, name)?.Value.Trim();
        return string.IsNullOrEmpty(value) ? null : value;
    }

    // Entero explícito: solo dígitos. Vacío, signos, fracciones y exponentes se rechazan.
    internal static long? Parse(string? text, long min, long max) =>
        long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value >= min && value <= max ? value : null;

    private static long Strict(XElement? element, string field, long min, long max) =>
        element is not null && Parse(element.Value.Trim(), min, max) is { } value
            ? value
            : throw new ArcaInvalidSoapResponseException($"Invalid WSFEX {field}");

    // Decimal exacto sin signo (cotización, cantidad, precio unitario y bonificación).
    private static decimal? Decimal(string? text) =>
        text is not null && UnsignedDecimal().IsMatch(text) && decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) ? value : null;

    // Importe de ARCA con signo, exacto y en centavos enteros: nunca pasa por double ni se redondea.
    private static long RequiredCents(string? text, string field)
    {
        if (text is not null
            && SignedDecimal().IsMatch(text)
            && decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)
            && Math.Abs(value) <= long.MaxValue / CentsPerUnit)
        {
            var cents = value * CentsPerUnit;
            if (cents == decimal.Truncate(cents))
            {
                return (long)cents;
            }
        }

        throw new ArcaInvalidSoapResponseException($"Invalid WSFEX {field}");
    }

    internal static DateOnly? Date(string? text) =>
        DateOnly.TryParseExact(text, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var value) ? value : null;

    [GeneratedRegex("^[0-9]+(\\.[0-9]+)?$")]
    private static partial Regex UnsignedDecimal();

    [GeneratedRegex("^-?[0-9]+(\\.[0-9]+)?$")]
    private static partial Regex SignedDecimal();

    [GeneratedRegex("^[0-9]+(\\s*[,;|\\s]\\s*[0-9]+)*$")]
    private static partial Regex CodeList();

    [GeneratedRegex("[^0-9]+")]
    private static partial Regex NonDigits();
}
