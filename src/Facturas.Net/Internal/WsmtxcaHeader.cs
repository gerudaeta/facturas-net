using System.Globalization;
using System.Xml.Linq;

namespace Facturas.Net.Internal;

/// <summary>
/// Proyecta un comprobante consultado por WSMTXCA a la forma de WSFE (<c>wsmtxcaHeader</c> del SDK original), con sus líneas y el elemento tal cual lo
/// informó ARCA: así las notas, el resumen y la reconciliación trabajan con un solo tipo. Un detalle que no se puede leer entero queda ausente.
/// </summary>
internal static class WsmtxcaHeader
{
    private const string PesoId = Currency.PesoId;
    private const string Yes = "S";
    private const string No = "N";

    /// <summary>El comprobante consultado en la forma de WSFE, con <see cref="WsfeVoucherInfo.Raw"/> y <see cref="WsfeVoucherInfo.Lines"/>.</summary>
    internal static WsfeVoucherInfo ToInfo(WsmtxcaVoucherInfo found)
    {
        ArgumentNullException.ThrowIfNull(found);
        var raw = found.Raw;
        var lines = Lines(raw);
        return new WsfeVoucherInfo(
            found.VoucherNumber ?? 0,
            found.InvoiceDate,
            found.SalesPoint,
            found.VoucherType,
            found.Concept,
            found.DocumentType,
            found.DocumentNumber,
            found.ReceiverVatConditionId,
            found.TotalAmount,
            found.NonTaxableAmount,
            found.TaxableAmount,
            found.ExemptAmount,
            found.TaxAmount,
            found.VatAmount,
            found.CurrencyId,
            found.ExchangeRate,
            // consultarComprobante solo consulta comprobantes autorizados y no devuelve el resultado: el CAE lo prueba.
            string.IsNullOrEmpty(found.Cae) ? null : WsfeResult.Approved,
            found.Cae,
            found.CaeExpiry,
            Date(raw, "fechaServicioDesde"),
            Date(raw, "fechaServicioHasta"),
            Date(raw, "fechaVencimientoPago"),
            VatRates(raw, lines),
            Taxes(raw),
            Associated(raw),
            null,
            SameCurrency(raw, found.CurrencyId),
            Optionals(raw),
            Buyers(raw),
            Activities(raw))
        {
            Raw = raw,
            Lines = lines,
        };
    }

    private static DateOnly? Date(XElement raw, string name) => WsmtxcaResponseMapper.ParseDate(WsmtxcaResponseMapper.Text(WsmtxcaResponseMapper.Child(raw, name)));

    // Una lista con filas que no son objetos, o sin ninguna fila, es "sin datos": como rows() del original.
    private static List<XElement>? Rows(XElement raw, string container, string item)
    {
        if (WsmtxcaResponseMapper.Child(raw, container) is not { } holder)
        {
            return null;
        }

        var rows = holder.Elements().Where(e => e.Name.LocalName == item).ToList();
        return rows.Count == 0 || rows.Any(r => !r.HasElements) ? null : rows;
    }

    private static string? Text(XElement row, string name) => WsmtxcaResponseMapper.Text(WsmtxcaResponseMapper.Child(row, name));

    private static bool Has(XElement row, string name) => WsmtxcaResponseMapper.Child(row, name) is not null;

    private static int? Int(XElement row, string name) =>
        int.TryParse(Text(row, name), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value) ? value : null;

    private static long? Long(XElement row, string name) =>
        long.TryParse(Text(row, name), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value) ? value : null;

    private static decimal? Dec(XElement row, string name) =>
        decimal.TryParse(Text(row, name), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) ? value : null;

    private static long? Cents(XElement row, string name) => WsmtxcaResponseMapper.Cents(WsmtxcaResponseMapper.Child(row, name));

    private static List<T>? Map<T>(List<XElement>? rows, Func<XElement, T?> map)
        where T : class
    {
        if (rows is null)
        {
            return null;
        }

        var mapped = rows.Select(map).ToList();
        return mapped.Any(m => m is null) ? null : [.. mapped.OfType<T>()];
    }

    private static List<WsmtxcaItem>? Lines(XElement raw) => Map(Rows(raw, "arrayItems", "item"), Line);

    private static WsmtxcaItem? Line(XElement row)
    {
        var quantity = Dec(row, "cantidad");
        var unitPrice = Dec(row, "precioUnitario");
        var unit = Int(row, "codigoUnidadMedida");
        var vat = Int(row, "codigoCondicionIVA");
        var amount = Cents(row, "importeItem");
        var discount = Has(row, "importeBonificacion") ? Cents(row, "importeBonificacion") : 0;
        var vatAmount = Has(row, "importeIVA") ? Cents(row, "importeIVA") : null;
        if (quantity is null || unitPrice is null || unit is null || vat is null || amount is null || discount is null || (Has(row, "importeIVA") && vatAmount is null))
        {
            return null;
        }

        return new WsmtxcaItem
        {
            Description = Text(row, "descripcion") ?? string.Empty,
            Quantity = quantity.Value,
            Unit = unit.Value,
            UnitPrice = unitPrice.Value,
            Discount = discount.Value,
            VatConditionId = vat.Value,
            VatAmount = vatAmount,
            Amount = amount.Value,
            Code = Text(row, "codigo"),
            MatrixCode = Text(row, "codigoMtx"),
            MatrixUnits = Int(row, "unidadesMtx"),
        };
    }

    // La base de cada alícuota sale de las líneas de esa condición, menos su IVA.
    private static List<WsfeVatRate>? VatRates(XElement raw, IReadOnlyList<WsmtxcaItem>? lines) =>
        Map(Rows(raw, "arraySubtotalesIVA", "subtotalIVA"), row =>
            Int(row, "codigo") is { } id && Cents(row, "importe") is { } amount
                ? new WsfeVatRate(id, (lines ?? []).Where(l => l.VatConditionId == id).Sum(l => l.Amount) - amount, amount)
                : null);

    private static List<WsfeTax>? Taxes(XElement raw) =>
        Map(Rows(raw, "arrayOtrosTributos", "otroTributo"), row =>
            Int(row, "codigo") is { } id && Cents(row, "baseImponible") is { } baseAmount && Cents(row, "importe") is { } amount
                ? new WsfeTax(id, Text(row, "descripcion"), baseAmount, 0m, amount)
                : null);

    private static bool? SameCurrency(XElement raw, string? currencyId) =>
        currencyId is not (null or PesoId) ? Text(raw, "cancelaEnMismaMonedaExtranjera") switch { Yes => true, No => false, _ => null } : null;

    private static List<WsfeOptionalField>? Optionals(XElement raw) =>
        Map(Rows(raw, "arrayDatosAdicionales", "datoAdicional"), row => Text(row, "t") is { } id && Text(row, "c1") is { } value ? new WsfeOptionalField(id, value) : null);

    private static List<WsfeActivity>? Activities(XElement raw) =>
        Map(Rows(raw, "arrayActividades", "actividad"), row => Long(row, "codigo") is { } id ? new WsfeActivity(id) : null);

    private static List<WsfeBuyer>? Buyers(XElement raw) =>
        Map(Rows(raw, "arrayCompradores", "comprador"), row =>
            Int(row, "codigoTipoDocumento") is { } type && Long(row, "numeroDocumento") is { } number && Dec(row, "porcentaje") is { } percentage
                ? new WsfeBuyer(type, number, percentage)
                : null);

    private static List<WsfeAssociatedVoucher>? Associated(XElement raw) =>
        Map(Rows(raw, "arrayComprobantesAsociados", "comprobanteAsociado"), row =>
            Int(row, "codigoTipoComprobante") is { } type && Int(row, "numeroPuntoVenta") is { } salesPoint && Long(row, "numeroComprobante") is { } number
                ? new WsfeAssociatedVoucher(type, salesPoint, number, Text(row, "cuit"), WsmtxcaResponseMapper.ParseDate(Text(row, "fechaEmision")))
                : null);
}
