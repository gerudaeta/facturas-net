using System.Globalization;

namespace Facturas.Net.Internal;

/// <summary>
/// Identidad fiscal de un comprobante de exportación: los campos que ARCA guarda y que deciden si el comprobante hallado es el que se envió. Se
/// compara en una forma canónica porque ARCA no devuelve los textos y decimales tal como se mandaron (XML normaliza CRLF, recorta espacios y
/// reescribe decimales; el detalle de incoterms ausente vuelve como <c>"0"</c>). Los comprobantes asociados se comparan solo por tipo, punto de venta y número.
/// </summary>
internal static class ExportIdentity
{
    // Dividir por 1 con 28 decimales descarta los ceros finales: 1450.50 y 1450.5 son el mismo valor.
    private const decimal ScaleStripper = 1.0000000000000000000000000000m;
    private const string AbsentIncotermsDetail = "0";
    private const int ActivityDigits = 6;
    private const char Separator = '\u001f';

    /// <summary>Indica si el comprobante hallado tiene la misma identidad fiscal que el enviado.</summary>
    internal static bool Same(WsfexVoucher sent, WsfexVoucherInfo found) => Of(sent).SequenceEqual(Of(found), StringComparer.Ordinal);

    internal static IReadOnlyList<string> Of(WsfexVoucher voucher) => Fields(
        voucher.VoucherType,
        voucher.SalesPoint,
        voucher.VoucherDate,
        voucher.ExportType,
        voucher.PermitExists,
        voucher.Permits,
        voucher.Destination,
        voucher.ReceiverName,
        voucher.ReceiverCountryTaxId,
        voucher.ReceiverAddress,
        voucher.ReceiverTaxId,
        voucher.CurrencyId,
        voucher.ExchangeRate,
        voucher.SameCurrencyForeignCancellation,
        voucher.CommercialObservations,
        voucher.TotalAmount,
        voucher.Observations,
        voucher.AssociatedVouchers,
        voucher.PaymentTerms,
        voucher.Incoterms,
        voucher.IncotermsDetail,
        voucher.Language,
        voucher.Items,
        voucher.PaymentDate,
        voucher.Activities);

    internal static IReadOnlyList<string> Of(WsfexVoucherInfo voucher) => Fields(
        voucher.VoucherType,
        voucher.SalesPoint,
        voucher.VoucherDate,
        voucher.ExportType,
        voucher.PermitExists,
        voucher.Permits,
        voucher.Destination,
        voucher.ReceiverName,
        voucher.ReceiverCountryTaxId,
        voucher.ReceiverAddress,
        voucher.ReceiverTaxId,
        voucher.CurrencyId,
        voucher.ExchangeRate,
        voucher.SameCurrencyForeignCancellation,
        voucher.CommercialObservations,
        voucher.TotalAmount,
        voucher.Observations,
        voucher.AssociatedVouchers,
        voucher.PaymentTerms,
        voucher.Incoterms,
        voucher.IncotermsDetail,
        voucher.Language,
        voucher.Items,
        voucher.PaymentDate,
        voucher.Activities);

    private static List<string> Fields(
        int voucherType,
        int salesPoint,
        DateOnly? date,
        int? exportType,
        bool? permitExists,
        IReadOnlyList<WsfexPermit>? permits,
        int destination,
        string receiverName,
        string? receiverCountryTaxId,
        string receiverAddress,
        string? receiverTaxId,
        string currencyId,
        decimal? exchangeRate,
        bool? sameCurrency,
        string? commercialObservations,
        long total,
        string? observations,
        IReadOnlyList<WsfexAssociatedVoucher>? associated,
        string? paymentTerms,
        string? incoterms,
        string? incotermsDetail,
        int? language,
        IReadOnlyList<WsfexItem> items,
        DateOnly? paymentDate,
        IReadOnlyList<WsfexActivity>? activities)
    {
        var fields = new List<string>
        {
            Number(voucherType),
            Number(salesPoint),
            Date(date),
            Number(exportType),
            Flag(permitExists),
            Number(permits?.Count ?? 0),
        };
        foreach (var permit in permits ?? [])
        {
            fields.Add(Text(permit.Id));
            fields.Add(Number(permit.Destination));
        }

        fields.Add(Number(destination));
        fields.Add(Text(receiverName));
        fields.Add(Text(receiverCountryTaxId));
        fields.Add(Text(receiverAddress));
        fields.Add(Text(receiverTaxId));
        fields.Add(Text(currencyId));
        fields.Add(Decimal(exchangeRate));
        fields.Add(Flag(sameCurrency));
        fields.Add(Text(commercialObservations));
        fields.Add(Number(total));
        fields.Add(Text(observations));
        fields.Add(Number(associated?.Count ?? 0));
        foreach (var voucher in associated ?? [])
        {
            fields.Add(Number(voucher.VoucherType));
            fields.Add(Number(voucher.SalesPoint));
            fields.Add(Number(voucher.Number));
        }

        fields.Add(Text(paymentTerms));
        fields.Add(Text(incoterms));
        var detail = Text(incotermsDetail);
        fields.Add(detail == AbsentIncotermsDetail ? string.Empty : detail);
        fields.Add(Number(language));
        fields.Add(Number(items.Count));
        foreach (var item in items)
        {
            fields.Add(Text(item.Code));
            fields.Add(Text(item.Description));
            fields.Add(Decimal(item.Quantity ?? 0m));
            fields.Add(Number(item.Unit));
            fields.Add(Decimal(item.UnitPrice ?? 0m));
            fields.Add(Decimal(item.Discount ?? 0m));
            fields.Add(Number(item.Amount));
        }

        fields.Add(Date(paymentDate));
        fields.Add(Number(activities?.Count ?? 0));
        foreach (var activity in activities ?? [])
        {
            fields.Add(Activity(activity.Id));
        }

        return fields;
    }

    private static string Number(long? value) => value?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;

    private static string Decimal(decimal? value) => value is { } number ? (number / ScaleStripper).ToString("G29", CultureInfo.InvariantCulture) : string.Empty;

    private static string Date(DateOnly? value) => value?.ToString("yyyyMMdd", CultureInfo.InvariantCulture) ?? string.Empty;

    private static string Flag(bool? value) => value is { } flag ? (flag ? "1" : "0") : string.Empty;

    // XML devuelve un salto de línea como LF y recorta los bordes; un texto ausente y uno vacío son lo mismo.
    private static string Text(string? value) =>
        value is null ? string.Empty : value.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Trim().Replace(Separator, ' ');

    // El id de actividad se devuelve relleno a 6 dígitos.
    private static string Activity(string id)
    {
        var text = Text(id);
        return text.Length > 0 && text.All(char.IsAsciiDigit) ? text.PadLeft(ActivityDigits, '0') : text;
    }
}
