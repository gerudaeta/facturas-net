using System.Globalization;
using System.Xml.Linq;

namespace Facturas.Net.Internal;

/// <summary>Arma los elementos de request de WSFEv1 en el orden del WSDL oficial. El dinero entra en centavos y se escribe con 2 decimales.</summary>
internal static class WsfeRequestBuilder
{
    private const string DateFormat = "yyyyMMdd";
    internal const string RateFormat = "0.######";
    private const string TwoDecimals = "F2";
    private const string Yes = "S";
    private const string No = "N";
    private static readonly XNamespace _ns = ArcaServiceProfiles.Get(ArcaService.Wsfe).Namespace;

    /// <summary>Elemento hijo de una operación, en el namespace del servicio.</summary>
    internal static XElement Element(string name, object? content) => new(_ns + name, content);

    /// <summary>El elemento de la operación; el contenido nulo se ignora.</summary>
    internal static XElement Operation(string name, params object?[] content) => new(_ns + name, content);

    internal static XElement Auth(WsaaTicket ticket, long taxId) =>
        Operation("Auth", Element("Token", ticket.Token), Element("Sign", ticket.Sign), Element("Cuit", taxId));

    internal static XElement AuthorizeRequest(WsfeVoucher voucher) =>
        Operation(
            "FeCAEReq",
            Operation("FeCabReq", Element("CantReg", 1), Element("PtoVta", voucher.SalesPoint), Element("CbteTipo", voucher.VoucherType)),
            Operation("FeDetReq", Detail(voucher)));

    internal static XElement VoucherQuery(int salesPoint, int voucherType, long number) =>
        Operation("FeCompConsReq", Element("CbteTipo", voucherType), Element("CbteNro", number), Element("PtoVta", salesPoint));

    /// <summary>Importe en centavos como decimal con exactamente 2 decimales, sin pasar por <see cref="double"/>.</summary>
    internal static string Amount(long cents) => ((decimal)cents / 100m).ToString(TwoDecimals, CultureInfo.InvariantCulture);

    private static XElement Detail(WsfeVoucher v) =>
        Operation(
            "FECAEDetRequest",
            Element("Concepto", v.Concept),
            Element("DocTipo", v.DocumentType),
            Element("DocNro", v.DocumentNumber),
            Element("CbteDesde", v.VoucherNumber),
            Element("CbteHasta", v.VoucherNumber),
            Element("CbteFch", Date(v.VoucherDate)),
            Element("ImpTotal", Amount(v.TotalAmount)),
            Element("ImpTotConc", Amount(v.NonTaxableAmount)),
            Element("ImpNeto", Amount(v.NetAmount)),
            Element("ImpOpEx", Amount(v.ExemptAmount)),
            Element("ImpTrib", Amount(v.TaxAmount)),
            Element("ImpIVA", Amount(v.VatAmount)),
            Optional("FchServDesde", v.ServiceStartDate is { } start ? Date(start) : null),
            Optional("FchServHasta", v.ServiceEndDate is { } end ? Date(end) : null),
            Optional("FchVtoPago", v.PaymentDueDate is { } due ? Date(due) : null),
            Element("MonId", v.CurrencyId),
            Optional("MonCotiz", v.ExchangeRate?.ToString(RateFormat, CultureInfo.InvariantCulture)),
            Optional("CanMisMonExt", v.SameCurrencyForeignCancellation is { } same ? (same ? Yes : No) : null),
            Element("CondicionIVAReceptorId", v.ReceiverVatConditionId),
            List("CbtesAsoc", v.AssociatedVouchers, a => Operation(
                "CbteAsoc",
                Element("Tipo", a.Type),
                Element("PtoVta", a.SalesPoint),
                Element("Nro", a.Number),
                Optional("Cuit", a.TaxId),
                Optional("CbteFch", a.VoucherDate is { } date ? Date(date) : null))),
            List("Tributos", v.Taxes, t => Operation(
                "Tributo",
                Element("Id", t.Id),
                Optional("Desc", t.Description),
                Element("BaseImp", Amount(t.BaseAmount)),
                Element("Alic", t.Rate.ToString(TwoDecimals, CultureInfo.InvariantCulture)),
                Element("Importe", Amount(t.Amount)))),
            List("Iva", v.VatRates, r => Operation("AlicIva", Element("Id", r.Id), Element("BaseImp", Amount(r.BaseAmount)), Element("Importe", Amount(r.Amount)))),
            List("Opcionales", v.OptionalFields, o => Operation("Opcional", Element("Id", o.Id), Element("Valor", o.Value))),
            List("Compradores", v.Buyers, b => Operation(
                "Comprador",
                Element("DocTipo", b.DocumentType),
                Element("DocNro", b.DocumentNumber),
                Element("Porcentaje", b.Percentage.ToString(RateFormat, CultureInfo.InvariantCulture)))),
            v.AssociatedPeriod is { } period
                ? Operation("PeriodoAsoc", Element("FchDesde", Date(period.StartDate)), Element("FchHasta", Date(period.EndDate)))
                : null,
            List("Actividades", v.Activities, a => Operation("Actividad", Element("Id", a.Id))));

    private static string Date(DateOnly date) => date.ToString(DateFormat, CultureInfo.InvariantCulture);

    private static XElement? Optional(string name, string? value) => value is null ? null : Element(name, value);

    // Una lista nula o vacía se omite por completo.
    private static XElement? List<T>(string name, IReadOnlyList<T>? items, Func<T, XElement> item) =>
        items is { Count: > 0 } ? Operation(name, items.Select(item)) : null;
}
