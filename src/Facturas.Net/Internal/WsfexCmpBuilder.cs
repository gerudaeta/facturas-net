using System.Globalization;
using System.Xml.Linq;

namespace Facturas.Net.Internal;

/// <summary>
/// Arma y valida el <c>Cmp</c> de <c>FEXAuthorize</c> en el orden de <c>ClsFEXRequest</c> (el del WSDL, no el del input). Solo revisa la forma de cada campo:
/// qué campos exige cada tipo de comprobante es una regla de negocio del llamador y de ARCA. Una lista vacía se omite porque ARCA rechaza el contenedor vacío
/// (1720, 1820, 2100), y <c>Permiso_existente</c> viaja siempre, vacío si no hay valor.
/// </summary>
internal static class WsfexCmpBuilder
{
    internal const string AuthorizeOperation = "FEXAuthorize";
    private const string Yes = "S";
    private const string No = "N";
    private const string DateFormat = "yyyyMMdd";
    private const string DecimalFormat = "0.######";
    private const decimal MaxItemDecimal = 1_000_000_000_000m; // Pro_qty, Pro_precio_uni y Pro_bonificacion son N12,6.
    private const decimal ItemDecimalScale = 1_000_000m;
    private const int ActivityIdLength = 6;
    private const long MaxRequestId = 999_999_999_999_999;
    private const int TaxIdLength = 11;
    private static readonly int[] _voucherTypes = [19, 20, 21];
    private static readonly int[] _exportTypes = [1, 2, 4];
    private static readonly int[] _languages = [1, 2, 3];

    /// <summary>El <c>Cmp</c> con el id de request y el número indicados.</summary>
    /// <exception cref="ArcaValidationException">Si algún campo tiene una forma inválida.</exception>
    internal static XElement Build(WsfexVoucher voucher, long requestId, long number)
    {
        ArgumentNullException.ThrowIfNull(voucher);
        return WsfexRequestBuilder.Element(
            "Cmp",
            Field("Id", Integer(requestId, "requestId", 0, MaxRequestId)),
            Optional("Fecha_cbte", voucher.VoucherDate is { } date ? Date(date) : null),
            Field("Cbte_Tipo", Code(voucher.VoucherType, "voucherType", _voucherTypes)),
            Field("Punto_vta", Integer(voucher.SalesPoint, "salesPoint", 1, 99_999)),
            Field("Cbte_nro", Integer(number, "number", 1, 99_999_999)),
            Field("Tipo_expo", Code(voucher.ExportType, "exportType", _exportTypes)),
            Field("Permiso_existente", voucher.PermitExists is { } exists ? (exists ? Yes : No) : string.Empty),
            List("Permisos", voucher.Permits, Permit),
            Field("Dst_cmp", Integer(voucher.Destination, "destination", 1, 999)),
            Field("Cliente", RequiredText(voucher.ReceiverName, "receiverName")),
            Optional("Cuit_pais_cliente", TaxId(voucher.ReceiverCountryTaxId, "receiverCountryTaxId")),
            Field("Domicilio_cliente", RequiredText(voucher.ReceiverAddress, "receiverAddress")),
            Optional("Id_impositivo", voucher.ReceiverTaxId),
            Field("Moneda_Id", RequiredText(voucher.CurrencyId, "currencyId")),
            Optional("Moneda_ctz", voucher.ExchangeRate is { } rate ? ArcaDecimal.FormatExchangeRate(ArcaDecimal.NormalizeExchangeRate(rate, "exchangeRate")) : null),
            Optional("CanMisMonExt", voucher.SameCurrencyForeignCancellation is { } same ? (same ? Yes : No) : null),
            Optional("Obs_comerciales", voucher.CommercialObservations),
            Field("Imp_total", WsfeRequestBuilder.Amount(ArcaDecimal.AssertAmount(voucher.TotalAmount, "totalAmount"))),
            Optional("Obs", voucher.Observations),
            List("Cmps_asoc", voucher.AssociatedVouchers, AssociatedVoucher),
            Optional("Forma_pago", voucher.PaymentTerms),
            Optional("Incoterms", voucher.Incoterms),
            Optional("Incoterms_Ds", voucher.IncotermsDetail),
            Field("Idioma_cbte", Code(voucher.Language, "language", _languages)),
            Items(voucher.Items),
            Optional("Fecha_pago", voucher.PaymentDate is { } paymentDate ? Date(paymentDate) : null),
            List("Actividades", voucher.Activities, Activity));
    }

    /// <summary>Lanza todo error estructural que <see cref="Build"/> lanzaría, sin I/O: sirve para validar antes de guardar una reserva.</summary>
    internal static void Validate(WsfexVoucher voucher) => Build(voucher, 0, 1);

    private static XElement Field(string name, object? value) => WsfexRequestBuilder.Element(name, value);

    private static XElement? Optional(string name, string? value) => value is null ? null : Field(name, value);

    private static string Date(DateOnly date) => date.ToString(DateFormat, CultureInfo.InvariantCulture);

    private static XElement? List<T>(string container, IReadOnlyList<T>? rows, Func<T, int, XElement> map) =>
        rows is { Count: > 0 } ? WsfexRequestBuilder.Element(container, rows.Select(map)) : null;

    private static XElement Permit(WsfexPermit permit, int index) =>
        WsfexRequestBuilder.Element(
            "Permiso",
            Field("Id_permiso", RequiredText(permit.Id, $"permits[{index}].id")),
            Field("Dst_merc", Integer(permit.Destination, $"permits[{index}].destination", 1, 999)));

    private static XElement AssociatedVoucher(WsfexAssociatedVoucher voucher, int index)
    {
        var field = $"associatedVouchers[{index}]";
        return WsfexRequestBuilder.Element(
            "Cmp_asoc",
            Field("Cbte_tipo", Integer(voucher.VoucherType, $"{field}.voucherType", 1, 999)),
            Field("Cbte_punto_vta", Integer(voucher.SalesPoint, $"{field}.salesPoint", 1, 99_999)),
            Field("Cbte_nro", Integer(voucher.Number, $"{field}.number", 1, 999_999_999)),
            Optional("Cbte_cuit", TaxId(voucher.IssuerTaxId, $"{field}.issuerTaxId")));
    }

    private static XElement Activity(WsfexActivity activity, int index)
    {
        var field = $"activities[{index}].id";
        if (activity.Id is not { Length: >= 1 and <= ActivityIdLength } id || !id.All(char.IsAsciiDigit))
        {
            throw new ArcaValidationException(
                ArcaValidationCodes.InvalidValue,
                $"{field} must be an activity code.",
                field,
                "a code of up to 6 digits from getActivities()");
        }

        return WsfexRequestBuilder.Element("Actividad", Field("Id", int.Parse(id, NumberStyles.None, CultureInfo.InvariantCulture)));
    }

    private static XElement Items(IReadOnlyList<WsfexItem>? items) =>
        items is { Count: > 0 }
            ? WsfexRequestBuilder.Element("Items", items.Select(Item))
            : throw ValidationErrors.Missing("items must contain at least one item.", "items", "from 1 to 9999 items");

    private static XElement Item(WsfexItem item, int index)
    {
        var field = $"items[{index}]";
        return WsfexRequestBuilder.Element(
            "Item",
            Optional("Pro_codigo", item.Code),
            Field("Pro_ds", RequiredText(item.Description, $"{field}.description")),
            Optional("Pro_qty", ItemDecimal(item.Quantity, $"{field}.quantity")),
            Field("Pro_umed", Integer(item.Unit, $"{field}.unit", 0, 99)),
            Optional("Pro_precio_uni", ItemDecimal(item.UnitPrice, $"{field}.unitPrice")),
            Optional("Pro_bonificacion", ItemDecimal(item.Discount, $"{field}.discount")),
            Field("Pro_total_item", SignedAmount(item.Amount, $"{field}.amount")));
    }

    // La unidad 97 admite cualquier signo y la 99 exige un total negativo (regla 1810): el importe de la línea puede ser negativo.
    private static string SignedAmount(long cents, string field)
    {
        if (cents >= 0)
        {
            return WsfeRequestBuilder.Amount(ArcaDecimal.AssertAmount(cents, field));
        }

        var magnitude = cents == long.MinValue ? long.MaxValue : -cents;
        return "-" + WsfeRequestBuilder.Amount(ArcaDecimal.AssertAmount(magnitude, field));
    }

    // N12,6 en su forma exacta más corta, sin ceros finales: 0.1 queda 0.1 y 100.500000 queda 100.5. Nunca pasa por double.
    private static string? ItemDecimal(decimal? value, string field)
    {
        if (value is not { } number)
        {
            return null;
        }

        var scaled = number * ItemDecimalScale;
        if (number < 0 || number >= MaxItemDecimal || scaled != decimal.Truncate(scaled))
        {
            throw ValidationErrors.InvalidAmount(
                $"{field} must be a non-negative decimal with at most 12 integer and 6 fractional digits.",
                field,
                "a non-negative decimal with up to 12 integer and 6 fractional digits");
        }

        return number.ToString(DecimalFormat, CultureInfo.InvariantCulture);
    }

    private static long Integer(long value, string field, long min, long max) =>
        value >= min && value <= max ? value : throw ValidationErrors.InvalidValue(field, $"an integer from {min} to {max}");

    private static int Code(int value, string field, int[] allowed) =>
        Array.IndexOf(allowed, value) >= 0 ? value : throw ValidationErrors.InvalidValue(field, $"one of {string.Join(", ", allowed)}");

    private static string? TaxId(string? value, string field) =>
        value is null || (value.Length == TaxIdLength && value.All(char.IsAsciiDigit)) ? value : throw ValidationErrors.InvalidValue(field, "an 11-digit CUIT string");

    private static string RequiredText(string? value, string field) =>
        value is null
            ? throw ValidationErrors.Missing($"{field} is required.", field, "a non-empty string")
            : string.IsNullOrWhiteSpace(value) ? throw ValidationErrors.InvalidValue(field, "a non-empty string") : value;
}
