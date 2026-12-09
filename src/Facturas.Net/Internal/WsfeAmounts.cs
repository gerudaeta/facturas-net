namespace Facturas.Net.Internal;

/// <summary>Cabecera de importes de un comprobante WSFE, en centavos, lista para armar un <see cref="WsfeVoucher"/>.</summary>
/// <param name="Total">Importe total (<c>ImpTotal</c>).</param>
/// <param name="Net">Neto gravado (<c>ImpNeto</c>).</param>
/// <param name="Vat">IVA (<c>ImpIVA</c>), con el ajuste incluido.</param>
/// <param name="Untaxed">No gravado (<c>ImpTotConc</c>).</param>
/// <param name="Exempt">Exento (<c>ImpOpEx</c>).</param>
/// <param name="Tax">Tributos (<c>ImpTrib</c>).</param>
/// <param name="VatRates">Alícuotas (<c>AlicIva</c>), sin el ajuste; vacío en la clase C.</param>
/// <param name="Amounts">Total calculado, enviado y ajuste de IVA.</param>
internal sealed record HeaderAmounts(
    long Total,
    long Net,
    long Vat,
    long Untaxed,
    long Exempt,
    long Tax,
    IReadOnlyList<WsfeVatRate> VatRates,
    IssueAmounts Amounts);

/// <summary>
/// Motor puro de importes de WSFE (<c>calculateWsfeAmounts</c> del SDK original): agrupa por alícuota antes de redondear (regla 10022),
/// redondea half-even y aplica la tolerancia de IVA (regla 10023). Toda la aritmética es entera.
/// </summary>
internal static class WsfeAmounts
{
    /// <summary>
    /// Punto de entrada de la emisión: items o desglose revisado, más tributos y total afirmado.
    /// </summary>
    /// <param name="voucherClass">Clase ya derivada.</param>
    /// <param name="items">Ítems (modo calculado).</param>
    /// <param name="amounts">Desglose revisado (modo revisado); excluyente con <paramref name="items"/>.</param>
    /// <param name="taxes">Tributos.</param>
    /// <param name="total">Total afirmado con tributos; con ítems se valida, con desglose revisado se envía tal cual.</param>
    internal static HeaderAmounts Derive(
        VoucherClass voucherClass,
        IReadOnlyList<LineItem>? items,
        VoucherAmounts? amounts,
        IReadOnlyList<Tribute>? taxes,
        long? total)
    {
        IssuanceValidation.ValidateTaxes(taxes);
        if (amounts is not null)
        {
            IssuanceValidation.ValidateReviewed(amounts);
            if (items is not null)
            {
                throw ValidationErrors.InvalidValue("amounts", "used instead of items, never with items");
            }
        }

        if (amounts is not null)
        {
            return WithTaxes(Reviewed(amounts), taxes, total);
        }

        // Los tributos quedan fuera de la aritmética de ítems: el total afirmado se concilia sin ellos.
        var itemsTotal = total is { } asserted ? asserted - IssuanceValidation.TributeTotal(taxes) : (long?)null;
        return WithTaxes(Calculate(voucherClass, items, itemsTotal), taxes, null);
    }

    /// <summary>Cálculo de ítems (<c>calculateWsfeAmounts</c>). El <paramref name="total"/> afirmado va sin tributos.</summary>
    internal static HeaderAmounts Calculate(VoucherClass voucherClass, IReadOnlyList<LineItem>? items, long? total)
    {
        if (items is null or { Count: 0 })
        {
            throw ValidationErrors.InvalidValue("items", "a non-empty array of items");
        }

        if (!Enum.IsDefined(voucherClass))
        {
            throw ValidationErrors.InvalidValue("voucherClass", "A, B or C");
        }

        var isVat = voucherClass != VoucherClass.C;
        Int128 net = 0;
        Int128 exempt = 0;
        Int128 untaxed = 0;
        var order = new List<VatRate>();
        var groups = new Dictionary<VatRate, RateGroup>();
        for (var index = 0; index < items.Count; index++)
        {
            var path = $"items[{index}]";
            var item = items[index] ?? throw ValidationErrors.InvalidValue(path, "an item object");
            if (!isVat)
            {
                net += ClassCAmount(item, path);
                continue;
            }

            var (amount, vat) = VatItemAmount(item, path);
            switch (vat)
            {
                case VatRate.Exempt:
                    exempt += amount;
                    break;
                case VatRate.Untaxed:
                    untaxed += amount;
                    break;
                default:
                    if (!groups.TryGetValue(vat, out var group))
                    {
                        group = new RateGroup();
                        groups[vat] = group;
                        order.Add(vat);
                    }

                    if (item.Kind == LineItemKind.Net)
                    {
                        group.Net += amount;
                    }
                    else
                    {
                        group.Gross += amount;
                    }

                    break;
            }
        }

        Int128 vatTotal = 0;
        var vatRates = new List<WsfeVatRate>();
        // 10022: totalizar por alícuota antes de redondear; nunca redondear por línea.
        foreach (var rate in order)
        {
            ArcaDecimal.TryGetBasisPoints(rate, out var basisPoints);
            var group = groups[rate];
            var netFromGross = ArcaDecimal.RoundHalfEven(group.Gross * 10_000, 10_000 + basisPoints);
            var rateBase = group.Net + netFromGross;
            var tax = ArcaDecimal.RoundHalfEven(group.Net * basisPoints, 10_000) + group.Gross - netFromGross;
            if (rateBase == 0)
            {
                continue;
            }

            net += rateBase;
            vatTotal += tax;
            vatRates.Add(new WsfeVatRate((int)rate, ArcaDecimal.FitAmount(rateBase, "netAmount"), ArcaDecimal.FitAmount(tax, "vatAmount")));
        }

        // 10047: la clase C solo tiene ImpNeto; 10048: descomposición exacta de la cabecera.
        var computed = net + vatTotal + exempt + untaxed;
        ArcaDecimal.FitAmount(computed, "totalAmount");
        var sent = total is { } asserted ? ArcaDecimal.AssertAmount(asserted, "total") : (long)computed;
        var adjustment = sent - computed;
        // 10023: la API de alto nivel usa solo la tolerancia absoluta de un centavo por alícuota emitida.
        Int128 allowance = vatRates.Count;
        if (adjustment < -allowance || adjustment > allowance || vatTotal + adjustment < 0)
        {
            throw new ArcaValidationException(
                ArcaValidationCodes.AmountMismatch,
                "total does not match the computed amount within the VAT allowance.",
                "total",
                $"{computed} minor units (at most {allowance} minor units of VAT adjustment, with non-negative VAT)");
        }

        return new HeaderAmounts(
            sent,
            ArcaDecimal.FitAmount(net, "netAmount"),
            ArcaDecimal.FitAmount(vatTotal + adjustment, "vatAmount"),
            ArcaDecimal.FitAmount(untaxed, "nonTaxableAmount"),
            ArcaDecimal.FitAmount(exempt, "exemptAmount"),
            0,
            vatRates,
            new IssueAmounts((long)computed, sent, (long)adjustment));
    }

    /// <summary>Modo revisado: el desglose del llamador es la cabecera tal cual; no se recalcula IVA y no hay ajuste.</summary>
    internal static HeaderAmounts Reviewed(VoucherAmounts amounts)
    {
        IssuanceValidation.ValidateReviewed(amounts);
        var exempt = amounts.Exempt ?? 0;
        var untaxed = amounts.Untaxed ?? 0;
        var total = ArcaDecimal.FitAmount((Int128)amounts.Net + amounts.Vat + exempt + untaxed, "total");
        IReadOnlyList<WsfeVatRate> rows = (amounts.VatRates ?? []).Select(r => new WsfeVatRate(r.Id, r.Base, r.Amount)).ToList();
        return new HeaderAmounts(total, amounts.Net, amounts.Vat, untaxed, exempt, 0, rows, new IssueAmounts(total, total, 0));
    }

    /// <summary>
    /// Suma los tributos a la cabecera. El total enviado es <paramref name="reviewedTotal"/> si se afirmó uno (modo revisado, sin reescribir)
    /// o, si no, la suma de la cabecera; el total calculado incluye los tributos.
    /// </summary>
    internal static HeaderAmounts WithTaxes(HeaderAmounts amounts, IReadOnlyList<Tribute>? taxes, long? reviewedTotal)
    {
        var tax = IssuanceValidation.TributeTotal(taxes);
        var header = ArcaDecimal.FitAmount((Int128)amounts.Net + amounts.Vat + amounts.Exempt + amounts.Untaxed + tax, "totalAmount");
        var sent = reviewedTotal is { } asserted ? ArcaDecimal.AssertAmount(asserted, "total") : header;
        var computed = amounts.Amounts.ComputedTotal + header - amounts.Amounts.SentTotal;
        return amounts with { Total = sent, Tax = tax, Amounts = amounts.Amounts with { ComputedTotal = computed, SentTotal = sent } };
    }

    private static long ClassCAmount(LineItem item, string path) =>
        item.Kind != LineItemKind.Plain
            ? throw ValidationErrors.InvalidValue("items", "amount items for a class C voucher")
            : ArcaDecimal.AssertAmount(item.Amount, $"{path}.amount");

    internal static (long Amount, VatRate Vat) VatItemAmount(LineItem item, string path)
    {
        if (item.Kind is not (LineItemKind.Net or LineItemKind.Gross))
        {
            throw ValidationErrors.InvalidValue("items", "exactly one of net or gross, and vat, for a class A or B voucher");
        }

        var field = item.Kind == LineItemKind.Net ? "net" : "gross";
        var amount = ArcaDecimal.AssertAmount(item.Amount, $"{path}.{field}");
        if (item.Vat is not { } vat || !(vat is VatRate.Exempt or VatRate.Untaxed || ArcaDecimal.TryGetBasisPoints(vat, out _)))
        {
            throw ValidationErrors.InvalidValue($"{path}.vat", "0, 2.5, 5, 10.5, 21, 27, exempt, or untaxed");
        }

        return (amount, vat);
    }

    private sealed class RateGroup
    {
        internal Int128 Net { get; set; }

        internal Int128 Gross { get; set; }
    }
}
