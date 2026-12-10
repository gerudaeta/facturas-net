using System.Globalization;
using System.Xml.Linq;

namespace Facturas.Net.Internal;

/// <summary>Interpreta las respuestas de WSFEv1. Un elemento repetido o único siempre se lee como lista; el wire trae todo como texto.</summary>
internal static class WsfeResponseMapper
{
    internal const int NotFoundCode = 602;
    private const string PesosCurrencyId = "PES";
    private const string Yes = "S";
    private const string No = "N";
    private const string UnknownErrorMessage = "Unknown WSFE error";
    private const string DateFormat = "yyyyMMdd";
    private const string ApprovedCode = "A";
    private const string ApprovedWithObservationsCode = "O";
    private const string RejectedCode = "R";
    private const long MaxCatalogId = int.MaxValue;
    private static readonly ArcaService _service = ArcaService.Wsfe;

    /// <summary>Desenvuelve <c>{op}Result</c> (o el propio elemento si no está).</summary>
    internal static XElement Result(XElement bodyEntry, string operation) =>
        SoapTransport.Child(bodyEntry, operation + "Result") ?? bodyEntry;

    /// <summary>Errores globales (<c>Errors/Err</c>).</summary>
    internal static IReadOnlyList<ArcaFiscalIssue> Errors(XElement result) => Issues(result, "Errors", "Err");

    /// <summary>Eventos (<c>Events/Evt</c>).</summary>
    internal static IReadOnlyList<ArcaFiscalIssue> Events(XElement result) => Issues(result, "Events", "Evt");

    internal static bool AreAllNotFound(IReadOnlyList<ArcaFiscalIssue> errors) =>
        errors.Count > 0 && errors.All(e => e.Code == NotFoundCode);

    /// <summary>Lanza <see cref="ArcaServiceException"/> con los errores globales, si los hay.</summary>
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
        return new ArcaServiceException(
            $"({first.Code.ToString(CultureInfo.InvariantCulture)}) {first.Message}",
            first.Code.ToString(CultureInfo.InvariantCulture),
            _service,
            operation,
            errors);
    }

    internal static WsfeServerStatus ServerStatus(XElement result) =>
        new(Text(result, "AppServer") ?? "", Text(result, "DbServer") ?? "", Text(result, "AuthServer") ?? "");

    internal static long NextVoucherNumber(XElement result) =>
        Strict(Find(result, "CbteNro"), "last authorized number", 0, 99_999_999) + 1;

    internal static IReadOnlyList<WsfeCatalogEntry> Catalog(XElement result, string itemName) =>
        Items(result, "ResultGet", itemName)
            .Select(e => new WsfeCatalogEntry(CatalogId(e), Text(e, "Desc") ?? ""))
            .ToList();

    internal static IReadOnlyList<WsfeCurrencyType> Currencies(XElement result) =>
        Items(result, "ResultGet", "Moneda")
            .Select(e => new WsfeCurrencyType(Text(e, "Id") ?? "", Text(e, "Desc") ?? "", Text(e, "FchDesde") ?? "", Text(e, "FchHasta") ?? ""))
            .ToList();

    internal static IReadOnlyList<WsfeActivityType> Activities(XElement result) =>
        Items(result, "ResultGet", "ActividadesTipo")
            .Select(e => new WsfeActivityType(Strict(Find(e, "Id"), "Id", 0, long.MaxValue), Text(e, "Desc") ?? "", (int)(Loose(Find(e, "Orden")) ?? 0)))
            .ToList();

    internal static IReadOnlyList<WsfeReceiverVatCondition> ReceiverVatConditions(XElement result) =>
        Items(result, "ResultGet", "CondicionIvaReceptor")
            .Select(e => new WsfeReceiverVatCondition(CatalogId(e), Text(e, "Desc") ?? "", Text(e, "Cmp_Clase") ?? ""))
            .ToList();

    internal static IReadOnlyList<WsfeSalesPoint> SalesPoints(XElement result) =>
        Items(result, "ResultGet", "PtoVenta")
            .Select(e => new WsfeSalesPoint(
                (int)Strict(Find(e, "Nro"), "Nro", 1, 99_999),
                Text(e, "EmisionTipo"),
                string.Equals(Text(e, "Bloqueado"), Yes, StringComparison.OrdinalIgnoreCase),
                Date(Text(e, "FchBaja"))))
            .ToList();

    internal static WsfeQuotation Quotation(XElement result)
    {
        var quotation = SoapTransport.Child(result, "ResultGet");
        return new WsfeQuotation(Text(quotation, "MonId") ?? "", Decimal(Text(quotation, "MonCotiz")) ?? 0m, Date(Text(quotation, "FchCotiz")));
    }

    internal static WsfeVoucherInfo? Voucher(XElement? resultGet)
    {
        if (resultGet is null)
        {
            return null;
        }

        // Como el original, ambos números se validan si vienen, aunque se use solo uno.
        var from = Find(resultGet, "CbteDesde") is { } fromElement ? Strict(fromElement, "CbteDesde", 1, 99_999_999) : (long?)null;
        var to = Find(resultGet, "CbteHasta") is { } toElement ? Strict(toElement, "CbteHasta", 1, 99_999_999) : (long?)null;
        var number = from ?? to ?? throw new ArcaInvalidSoapResponseException("Invalid WSFE voucher number");
        var currency = Text(resultGet, "MonId");
        var foreignFlag = Text(resultGet, "CanMisMonExt");
        var period = SoapTransport.Child(resultGet, "PeriodoAsoc");
        var periodStart = Date(Text(period, "FchDesde"));
        var periodEnd = Date(Text(period, "FchHasta"));

        var taxes = Rows(resultGet, "Tributos", "Tributo", Tax);
        var optionalFields = Rows(resultGet, "Opcionales", "Opcional", OptionalField);
        var buyers = Rows(resultGet, "Compradores", "Comprador", Buyer);
        var activities = Rows(resultGet, "Actividades", "Actividad", Activity);
        var associatedPeriod = periodStart is { } s && periodEnd is { } e ? new WsfePeriod(s, e) : null;
        List<string> undecoded = [];
        MarkUndecoded(undecoded, OriginalExtensions.Taxes, resultGet, "Tributos", "Tributo", taxes is null);
        MarkUndecoded(undecoded, OriginalExtensions.OptionalFields, resultGet, "Opcionales", "Opcional", optionalFields is null);
        MarkUndecoded(undecoded, OriginalExtensions.Buyers, resultGet, "Compradores", "Comprador", buyers is null);
        MarkUndecoded(undecoded, OriginalExtensions.Activities, resultGet, "Actividades", "Actividad", activities is null);
        if (associatedPeriod is null && period is not null && period.Elements().Any(child => !string.IsNullOrWhiteSpace(child.Value)))
        {
            undecoded.Add(OriginalExtensions.AssociatedPeriod);
        }

        return new WsfeVoucherInfo(
            number,
            Date(Text(resultGet, "CbteFch")),
            (int?)StrictOptional(Find(resultGet, "PtoVta"), "PtoVta", 1, 99_999),
            (int?)StrictOptional(Find(resultGet, "CbteTipo"), "CbteTipo", 1, 999),
            (int?)Loose(Find(resultGet, "Concepto")),
            (int?)Loose(Find(resultGet, "DocTipo")),
            Text(resultGet, "DocNro"),
            (int?)Loose(Find(resultGet, "CondicionIVAReceptorId")),
            Cents(Text(resultGet, "ImpTotal")),
            Cents(Text(resultGet, "ImpTotConc")),
            Cents(Text(resultGet, "ImpNeto")),
            Cents(Text(resultGet, "ImpOpEx")),
            Cents(Text(resultGet, "ImpTrib")),
            Cents(Text(resultGet, "ImpIVA")),
            currency,
            Decimal(Text(resultGet, "MonCotiz")),
            ParseResult(Text(resultGet, "Resultado")),
            Text(resultGet, "CodAutorizacion") ?? Text(resultGet, "CAE"),
            Date(Text(resultGet, "FchVto") ?? Text(resultGet, "CAEFchVto")),
            Date(Text(resultGet, "FchServDesde")),
            Date(Text(resultGet, "FchServHasta")),
            Date(Text(resultGet, "FchVtoPago")),
            Rows(resultGet, "Iva", "AlicIva", VatRate),
            taxes,
            Rows(resultGet, "CbtesAsoc", "CbteAsoc", AssociatedVoucher),
            associatedPeriod,
            !string.Equals(currency, PesosCurrencyId, StringComparison.Ordinal) ? ParseYesNo(foreignFlag) : null,
            optionalFields,
            buyers,
            activities)
        {
            Undecoded = undecoded.Count == 0 ? null : undecoded,
        };
    }

    // Un detalle que ARCA informó con filas pero que no se pudo decodificar: una nota que lo heredara cambiaría de contenido en silencio.
    private static void MarkUndecoded(List<string> undecoded, string name, XElement resultGet, string containerName, string itemName, bool notDecoded)
    {
        if (notDecoded && Items(resultGet, containerName, itemName).Any())
        {
            undecoded.Add(name);
        }
    }

    internal static WsfeAuthorizationResponse Authorization(XElement result)
    {
        var header = SoapTransport.Child(result, "FeCabResp");
        return new WsfeAuthorizationResponse(
            header is null
                ? null
                : new WsfeAuthorizationHeader(
                    Loose(Find(header, "Cuit")),
                    (int?)Loose(Find(header, "PtoVta")),
                    (int?)Loose(Find(header, "CbteTipo")),
                    Text(header, "FchProceso"),
                    (int?)Loose(Find(header, "CantReg")),
                    ParseResult(Text(header, "Resultado")),
                    Text(header, "Reproceso")),
            [.. Items(result, "FeDetResp", "FECAEDetResponse").Select(AuthorizationDetail)],
            Errors(result),
            Events(result));
    }

    private static WsfeAuthorizationDetail AuthorizationDetail(XElement e) =>
        new(
            (int?)Loose(Find(e, "Concepto")),
            (int?)Loose(Find(e, "DocTipo")),
            Loose(Find(e, "DocNro")),
            Loose(Find(e, "CbteDesde")),
            Loose(Find(e, "CbteHasta")),
            Date(Text(e, "CbteFch")),
            ParseResult(Text(e, "Resultado")),
            Text(e, "CAE"),
            Date(Text(e, "CAEFchVto")),
            Issues(e, "Observaciones", "Obs"));

    private static WsfeVatRate? VatRate(XElement row)
    {
        var id = Loose(Find(row, "Id"));
        var baseAmount = Cents(Text(row, "BaseImp"));
        var amount = Cents(Text(row, "Importe"));
        return id is null || baseAmount is null || amount is null ? null : new WsfeVatRate((int)id, baseAmount.Value, amount.Value);
    }

    private static WsfeTax? Tax(XElement row)
    {
        var vat = VatRate(row);
        var rate = Decimal(Text(row, "Alic"));
        return vat is null || rate is null ? null : new WsfeTax(vat.Id, Text(row, "Desc"), vat.BaseAmount, rate.Value, vat.Amount);
    }

    private static WsfeAssociatedVoucher? AssociatedVoucher(XElement row)
    {
        var type = Loose(Find(row, "Tipo"));
        var salesPoint = Loose(Find(row, "PtoVta"));
        var number = Loose(Find(row, "Nro"));
        return type is null || salesPoint is null || number is null
            ? null
            : new WsfeAssociatedVoucher((int)type, (int)salesPoint, number.Value, Text(row, "Cuit"), Date(Text(row, "CbteFch")));
    }

    private static WsfeOptionalField? OptionalField(XElement row) =>
        Text(row, "Id") is { } id && Text(row, "Valor") is { } value ? new WsfeOptionalField(id, value) : null;

    private static WsfeBuyer? Buyer(XElement row)
    {
        var type = Loose(Find(row, "DocTipo"));
        var number = Loose(Find(row, "DocNro"));
        var percentage = Decimal(Text(row, "Porcentaje"));
        return type is null || number is null || percentage is null ? null : new WsfeBuyer((int)type, number.Value, percentage.Value);
    }

    private static WsfeActivity? Activity(XElement row) =>
        Loose(Find(row, "Id")) is { } id ? new WsfeActivity(id) : null;

    // Un detalle faltante o con alguna fila incompleta queda ausente: nunca se inventan ceros.
    private static IReadOnlyList<T>? Rows<T>(XElement parent, string containerName, string itemName, Func<XElement, T?> map)
        where T : class
    {
        var container = SoapTransport.Child(parent, containerName);
        var rows = container?.Elements().Where(e => e.Name.LocalName == itemName).ToList();
        if (rows is not { Count: > 0 })
        {
            return null;
        }

        var result = new List<T>(rows.Count);
        foreach (var row in rows)
        {
            if (map(row) is not { } mapped)
            {
                return null;
            }

            result.Add(mapped);
        }

        return result;
    }

    // El código es opcional y no se valida (como en el original): ausente o no numérico queda en 0 y no descarta la respuesta, que puede traer un CAE.
    private static IReadOnlyList<ArcaFiscalIssue> Issues(XElement parent, string containerName, string itemName) =>
        Items(parent, containerName, itemName)
            .Select(e => new ArcaFiscalIssue(Parse(Text(e, "Code") ?? string.Empty, 0, int.MaxValue) is { } code ? (int)code : 0, Text(e, "Msg") ?? UnknownErrorMessage))
            .ToList();

    private static IEnumerable<XElement> Items(XElement parent, string containerName, string itemName) =>
        SoapTransport.Child(parent, containerName)?.Elements().Where(e => e.Name.LocalName == itemName) ?? [];

    private static int CatalogId(XElement entry) => (int)Strict(Find(entry, "Id"), "Id", 0, MaxCatalogId);

    private static XElement? Find(XElement? parent, string name) => parent is null ? null : SoapTransport.Child(parent, name);

    private static string? Text(XElement? parent, string name)
    {
        var value = Find(parent, name)?.Value.Trim();
        return string.IsNullOrEmpty(value) ? null : value;
    }

    // Entero decimal explícito de la respuesta: solo dígitos tras recortar espacios. Vacío, signos, fracciones y exponentes se rechazan.
    private static long? Parse(string text, long min, long max) =>
        long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value >= min && value <= max ? value : null;

    private static long Strict(XElement? element, string field, long min, long max) =>
        element is not null && Parse(element.Value.Trim(), min, max) is { } value
            ? value
            : throw new ArcaInvalidSoapResponseException($"Invalid WSFE {field}");

    // Solo un campo ausente es opcional: presente y mal formado es una respuesta inválida.
    private static long? StrictOptional(XElement? element, string field, long min, long max) =>
        element is null ? null : Strict(element, field, min, max);

    // Campos accesorios: si no se pueden leer quedan ausentes.
    private static long? Loose(XElement? element) => element is null ? null : Parse(element.Value.Trim(), 0, long.MaxValue);

    private static decimal? Decimal(string? text) =>
        decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) ? value : null;

    // El importe llega como decimal (por ejemplo "121.00" o "10.5"): se lee exacto, sin double, y debe caer en centavos enteros.
    private static long? Cents(string? text)
    {
        if (Decimal(text) is not { } value)
        {
            return null;
        }

        var cents = value * 100m;
        return cents == decimal.Truncate(cents) && cents >= long.MinValue && cents <= long.MaxValue ? (long)cents : null;
    }

    private static DateOnly? Date(string? text) =>
        DateOnly.TryParseExact(text, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var value) ? value : null;

    private static bool? ParseYesNo(string? text) => text switch
    {
        Yes => true,
        No => false,
        _ => null,
    };

    private static WsfeResult? ParseResult(string? text) => text?.ToUpperInvariant() switch
    {
        null => null,
        ApprovedCode => WsfeResult.Approved,
        ApprovedWithObservationsCode => WsfeResult.ApprovedWithObservations,
        RejectedCode => WsfeResult.Rejected,
        _ => WsfeResult.Unknown,
    };
}
