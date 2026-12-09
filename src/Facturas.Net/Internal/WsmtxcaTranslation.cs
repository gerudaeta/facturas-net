using System.Globalization;

namespace Facturas.Net.Internal;

/// <summary>Cabecera WSFE con el IVA por alícuota ya conciliado con las líneas, y las líneas WSMTXCA que la componen.</summary>
/// <param name="Header">Comprobante derivado, con <see cref="WsfeVoucher.VatRates"/> tomado de las líneas.</param>
/// <param name="Lines">Líneas derivadas de los ítems.</param>
internal sealed record PreparedWsmtxca(WsfeVoucher Header, IReadOnlyList<WsmtxcaItem> Lines);

/// <summary>
/// Preparación y traducción de un comprobante derivado a <see cref="WsmtxcaVoucher"/> (<c>attachLines</c>, <c>assertWsmtxcaVoucherType</c> y
/// <c>wsmtxcaRequest</c> del SDK original). Todo es puro: ninguna validación toca ARCA.
/// </summary>
internal static class WsmtxcaTranslation
{
    private const int CbuOptionalId = 2101;
    private const int AliasOptionalId = 2102;
    private const int CbuAdditionalType = 21;

    /// <summary>
    /// Regla 100: WSMTXCA autoriza solo clases A y B. Se evalúa donde se prepara un comprobante nuevo, antes de las líneas y de cualquier consulta.
    /// </summary>
    /// <exception cref="ArcaValidationException">Clase C o tipo no soportado; campo <c>voucherType</c>.</exception>
    internal static void AssertVoucherType(int voucherType)
    {
        var type = (VoucherType)voucherType;
        if (!Enum.IsDefined(type) || type is VoucherType.ExportInvoiceE or VoucherType.ExportDebitNoteE or VoucherType.ExportCreditNoteE)
        {
            throw ValidationErrors.InvalidValue("voucherType", "an invoice or note type the SDK issues");
        }

        if (VoucherClasses.Of(voucherType) == VoucherClass.C)
        {
            throw new ArcaValidationException(
                ArcaValidationCodes.InvalidValue,
                "WSMTXCA authorizes class A and B vouchers only; issue class C through WSFE",
                "voucherType");
        }
    }

    /// <summary>
    /// Punto de entrada de Preview/Issue/notas con WSMTXCA: valida el tipo, deriva las líneas de los ítems y reemplaza el IVA por alícuota de la
    /// cabecera por el conciliado línea a línea.
    /// </summary>
    /// <param name="derived">Resultado de <see cref="WsfeDerivation.Derive"/> (o de la derivación de una nota).</param>
    /// <param name="items">Los ítems de los que salió la cabecera; <see langword="null"/> si vino de un desglose revisado, que no tiene líneas.</param>
    /// <exception cref="ArcaValidationException">Clase C, desglose revisado, detalle de línea inválido o total que no cabe en las líneas.</exception>
    /// <exception cref="ArcaInvariantException">El IVA conciliado no cabe en sus líneas.</exception>
    internal static PreparedWsmtxca Prepare(DerivedInvoice derived, IReadOnlyList<LineItem>? items)
    {
        ArgumentNullException.ThrowIfNull(derived);
        AssertVoucherType(derived.Voucher.VoucherType);
        if (items is null)
        {
            throw new ArcaValidationException(
                ArcaValidationCodes.InvalidValue,
                "WSMTXCA needs items with line detail; a reviewed amounts breakdown has no lines.",
                "amounts");
        }

        var settlement = WsmtxcaLines.Derive(derived.VoucherClass, items, derived.Amounts.VatAdjustment);
        var rates = derived.Voucher.VatRates?
            .Select(r => r with { Amount = settlement.VatByCondition.GetValueOrDefault(r.Id) })
            .ToList();
        return new PreparedWsmtxca(derived.Voucher with { VatRates = rates }, settlement.Lines);
    }

    /// <summary>Arma el <c>comprobanteCAERequest</c> tipado.</summary>
    /// <param name="header">Cabecera derivada (<see cref="PreparedWsmtxca.Header"/>).</param>
    /// <param name="lines">Líneas (<see cref="PreparedWsmtxca.Lines"/>).</param>
    /// <param name="number">Número reservado; <see langword="null"/> mientras no se conoce, y entonces no se envía.</param>
    /// <param name="allowItemTolerance">
    /// Con <see langword="true"/> la suma de las líneas puede diferir un centavo de la cabecera: es la diferencia histórica de líneas autorizadas
    /// leídas de ARCA o de reservas antiguas. Las líneas recién derivadas siempre coinciden exactamente.
    /// </param>
    /// <exception cref="ArcaValidationException">Sin líneas, o importe de tributos sin su detalle (error 114).</exception>
    /// <exception cref="ArcaInvariantException">Las líneas no suman la cabecera sin tributos.</exception>
    internal static WsmtxcaVoucher ToRequest(WsfeVoucher header, IReadOnlyList<WsmtxcaItem> lines, long? number = null, bool allowItemTolerance = false)
    {
        ArgumentNullException.ThrowIfNull(header);
        if (lines is not { Count: > 0 })
        {
            throw new ArcaValidationException(ArcaValidationCodes.InvalidValue, "WSMTXCA requires items with line detail", "items");
        }

        var itemTotal = lines.Sum(l => l.Amount);
        var expected = header.TotalAmount - header.TaxAmount;
        if (allowItemTolerance ? !ArcaDecimal.IsWithinTolerance(itemTotal, expected) : itemTotal != expected)
        {
            throw new ArcaInvariantException(
                "The derived WSMTXCA items do not sum to the voucher header excluding tributes. This is an SDK invariant failure.");
        }

        // Error 114 de WSMTXCA: el importe de tributos y su detalle viajan juntos o no viajan.
        var taxes = header.Taxes is { Count: > 0 } ? header.Taxes : null;
        if (taxes is null && header.TaxAmount != 0)
        {
            throw new ArcaValidationException(ArcaValidationCodes.InvalidValue, "Tribute amount requires tribute details", "taxes");
        }

        return new WsmtxcaVoucher
        {
            VoucherType = header.VoucherType,
            SalesPoint = header.SalesPoint,
            VoucherNumber = number,
            VoucherDate = header.VoucherDate,
            DocumentType = header.DocumentType,
            DocumentNumber = header.DocumentNumber,
            ReceiverVatConditionId = header.ReceiverVatConditionId,
            TaxableAmount = header.NetAmount,
            NonTaxableAmount = header.NonTaxableAmount,
            ExemptAmount = header.ExemptAmount,
            TaxAmount = header.TaxAmount,
            TotalAmount = header.TotalAmount,
            CurrencyId = header.CurrencyId,
            ExchangeRate = header.ExchangeRate,
            Concept = header.Concept,
            ServiceStartDate = header.ServiceStartDate,
            ServiceEndDate = header.ServiceEndDate,
            PaymentDueDate = header.PaymentDueDate,
            SameCurrencyForeignCancellation = header.SameCurrencyForeignCancellation,
            AssociatedVouchers = header.AssociatedVouchers,
            AssociatedPeriod = header.AssociatedPeriod,
            Buyers = header.Buyers,
            Taxes = taxes,
            Items = lines,
            VatSubtotals = header.VatRates,
            AdditionalData = AdditionalData(header.OptionalFields),
            Activities = header.Activities,
        };
    }

    // 2101 y 2102 (CBU y alias de una FCE) viajan juntos como t=21 con c1 y c2; el resto, como t=id con c1. Un 2102 sin 2101 no viaja.
    private static List<WsmtxcaAdditionalData>? AdditionalData(IReadOnlyList<WsfeOptionalField>? fields)
    {
        if (fields is not { Count: > 0 })
        {
            return null;
        }

        var byId = fields.ToDictionary(f => f.Id, f => f.Value);
        var data = new List<WsmtxcaAdditionalData>();
        var cbu = CbuOptionalId.ToString(CultureInfo.InvariantCulture);
        if (byId.TryGetValue(cbu, out var cbuValue))
        {
            data.Add(new WsmtxcaAdditionalData(CbuAdditionalType, cbuValue, byId.GetValueOrDefault(AliasOptionalId.ToString(CultureInfo.InvariantCulture))));
        }

        foreach (var field in fields)
        {
            var id = int.Parse(field.Id, CultureInfo.InvariantCulture);
            if (id is not (CbuOptionalId or AliasOptionalId))
            {
                data.Add(new WsmtxcaAdditionalData(id, field.Value));
            }
        }

        return data;
    }
}
