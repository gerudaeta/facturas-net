using System.Globalization;
using System.Xml.Linq;

namespace Facturas.Net.Internal;

/// <summary>
/// Arma los requests de WSMTXCA. El elemento de la operación se llama <c>{operación}Request</c>, declara el namespace del servicio con el prefijo
/// <c>tns</c> y sus hijos van sin namespace; <c>authRequest</c> va siempre primero (la secuencia XML lo exige). El dinero entra en centavos y se
/// escribe en unidades mayores como el original (<c>100</c>, <c>21.01</c>), sin pasar por <see cref="double"/>.
/// </summary>
internal static class WsmtxcaRequestBuilder
{
    internal const string AuthorizeOperation = "autorizarComprobante";
    internal const string LastAuthorizedOperation = "consultarUltimoComprobanteAutorizado";
    internal const string QueryOperation = "consultarComprobante";
    internal const string SalesPointsOperation = "consultarPuntosVenta";
    private const string RequestSuffix = "Request";
    private const string NamespacePrefix = "tns";
    private const string DateFormat = "yyyy-MM-dd";
    private const string MajorUnitsFormat = "0.##";
    private const string PlainDecimalFormat = "0.############################";
    private const string UnitPriceFormat = "F6";
    private const int UnitPriceScale = 6;
    private const int UnidentifiedDocumentType = (int)DocumentType.FinalConsumer;
    private const string Yes = "S";
    private const string No = "N";
    private static readonly XNamespace _ns = ArcaServiceProfiles.Get(ArcaService.Wsmtxca).Namespace;

    /// <summary>El elemento raíz de la operación con <c>authRequest</c> primero.</summary>
    internal static XElement Operation(string operation, WsaaTicket ticket, long representedTaxId, params object?[] content) =>
        new(
            _ns + (operation + RequestSuffix),
            new XAttribute(XNamespace.Xmlns + NamespacePrefix, _ns),
            Element("authRequest", Element("token", ticket.Token), Element("sign", ticket.Sign), Element("cuitRepresentada", representedTaxId)),
            content);

    internal static XElement LastAuthorized(int salesPoint, int voucherType) =>
        Element("consultaUltimoComprobanteAutorizadoRequest", Element("codigoTipoComprobante", voucherType), Element("numeroPuntoVenta", salesPoint));

    internal static XElement Query(int salesPoint, int voucherType, long number) =>
        Element("consultaComprobanteRequest", Element("codigoTipoComprobante", voucherType), Element("numeroPuntoVenta", salesPoint), Element("numeroComprobante", number));

    /// <summary>El <c>comprobanteCAERequest</c>, en el orden del SPEC; lo omitido no se escribe.</summary>
    /// <exception cref="ArcaValidationException">Si el comprobante no se puede serializar sin perder información.</exception>
    internal static XElement Voucher(WsmtxcaVoucher v)
    {
        var taxes = v.Taxes is { Count: > 0 } ? v.Taxes : null;
        if (v.Items is not { Count: > 0 })
        {
            throw ValidationErrors.InvalidValue("items", "at least one line with detail");
        }

        // Error 114 de WSMTXCA: el importe de tributos y su detalle viajan juntos o no viajan.
        if (taxes is null && v.TaxAmount != 0)
        {
            throw ValidationErrors.InvalidValue("taxes", "provided with the tribute detail when the tribute amount is not zero");
        }

        var identified = v.DocumentType != UnidentifiedDocumentType;
        return Element(
            "comprobanteCAERequest",
            Element("codigoTipoComprobante", v.VoucherType),
            Element("numeroPuntoVenta", v.SalesPoint),
            Optional("numeroComprobante", v.VoucherNumber),
            Element("fechaEmision", Date(v.VoucherDate)),
            identified ? Element("codigoTipoDocumento", v.DocumentType) : null,
            identified ? Element("numeroDocumento", v.DocumentNumber) : null,
            Element("condicionIVAReceptor", v.ReceiverVatConditionId),
            Element("importeGravado", Money(v.TaxableAmount)),
            Element("importeNoGravado", Money(v.NonTaxableAmount)),
            Element("importeExento", Money(v.ExemptAmount)),
            Element("importeSubtotal", Money(v.TaxableAmount + v.NonTaxableAmount + v.ExemptAmount)),
            taxes is null ? null : Element("importeOtrosTributos", Money(v.TaxAmount)),
            Element("importeTotal", Money(v.TotalAmount)),
            Element("codigoMoneda", v.CurrencyId),
            v.ExchangeRate is { } rate ? Element("cotizacionMoneda", Plain(rate)) : null,
            Element("codigoConcepto", v.Concept),
            OptionalDate("fechaServicioDesde", v.ServiceStartDate),
            OptionalDate("fechaServicioHasta", v.ServiceEndDate),
            OptionalDate("fechaVencimientoPago", v.PaymentDueDate),
            v.SameCurrencyForeignCancellation is { } same ? Element("cancelaEnMismaMonedaExtranjera", same ? Yes : No) : null,
            List("arrayComprobantesAsociados", v.AssociatedVouchers, a => Element(
                "comprobanteAsociado",
                Element("codigoTipoComprobante", a.Type),
                Element("numeroPuntoVenta", a.SalesPoint),
                Element("numeroComprobante", a.Number),
                Optional("cuit", a.TaxId),
                OptionalDate("fechaEmision", a.VoucherDate))),
            v.AssociatedPeriod is { } period
                ? Element("periodoComprobantesAsociados", Element("fechaDesde", Date(period.StartDate)), Element("fechaHasta", Date(period.EndDate)))
                : null,
            List("arrayCompradores", v.Buyers, b => Element(
                "comprador",
                Element("codigoTipoDocumento", b.DocumentType),
                Element("numeroDocumento", b.DocumentNumber),
                Element("porcentaje", Plain(b.Percentage)))),
            List("arrayOtrosTributos", taxes, t => Element(
                "otroTributo",
                Element("codigo", t.Id),
                Optional("descripcion", t.Description),
                Element("baseImponible", Money(t.BaseAmount)),
                Element("importe", Money(t.Amount)))),
            Element("arrayItems", v.Items.Select(Item)),
            List("arraySubtotalesIVA", v.VatSubtotals, r => Element("subtotalIVA", Element("codigo", r.Id), Element("importe", Money(r.Amount)))),
            List("arrayDatosAdicionales", v.AdditionalData, d => Element("datoAdicional", Element("t", d.Type), Element("c1", d.Value1), Optional("c2", d.Value2))),
            List("arrayActividades", v.Activities, a => Element("actividad", Element("codigo", a.Id))));
    }

    private static XElement Item(WsmtxcaItem i)
    {
        if (decimal.Round(i.UnitPrice, UnitPriceScale) != i.UnitPrice)
        {
            throw ValidationErrors.InvalidValue("items.unitPrice", "a decimal with at most 6 decimals");
        }

        return Element(
            "item",
            Optional("unidadesMtx", i.MatrixUnits),
            Optional("codigoMtx", i.MatrixCode),
            Optional("codigo", i.Code),
            Element("descripcion", i.Description),
            Element("cantidad", Plain(i.Quantity)),
            Element("codigoUnidadMedida", i.Unit),
            Element("precioUnitario", i.UnitPrice.ToString(UnitPriceFormat, CultureInfo.InvariantCulture)),
            Element("importeBonificacion", Money(i.Discount)),
            Element("codigoCondicionIVA", i.VatConditionId),
            i.VatAmount is { } vat ? Element("importeIVA", Money(vat)) : null,
            Element("importeItem", Money(i.Amount)));
    }

    /// <summary>Centavos como unidades mayores sin ceros finales (<c>12100</c> es <c>121</c>), igual que un número de JavaScript.</summary>
    internal static string Money(long cents) => ((decimal)cents / 100m).ToString(MajorUnitsFormat, CultureInfo.InvariantCulture);

    private static string Plain(decimal value) => value.ToString(PlainDecimalFormat, CultureInfo.InvariantCulture);

    private static string Date(DateOnly date) => date.ToString(DateFormat, CultureInfo.InvariantCulture);

    private static XElement Element(string name, params object?[] content) => new(XNamespace.None + name, content);

    private static XElement? Optional(string name, object? value) => value is null ? null : Element(name, value);

    private static XElement? OptionalDate(string name, DateOnly? value) => value is { } date ? Element(name, Date(date)) : null;

    // Una lista nula o vacía se omite por completo.
    private static XElement? List<T>(string name, IReadOnlyList<T>? items, Func<T, XElement> item) =>
        items is { Count: > 0 } ? Element(name, items.Select(item)) : null;
}
