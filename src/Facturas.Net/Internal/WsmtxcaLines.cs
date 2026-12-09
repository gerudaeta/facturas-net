namespace Facturas.Net.Internal;

/// <summary>Líneas WSMTXCA derivadas y el IVA por condición de IVA (id de alícuota) ya conciliado, para los subtotales de la cabecera.</summary>
/// <param name="Lines">Una línea por ítem, en el mismo orden.</param>
/// <param name="VatByCondition">IVA en centavos por id de alícuota; sin exentos ni no gravados.</param>
internal sealed record WsmtxcaSettlement(IReadOnlyList<WsmtxcaItem> Lines, IReadOnlyDictionary<int, long> VatByCondition);

/// <summary>
/// Líneas de WSMTXCA a partir de los mismos ítems que la cabecera (<c>deriveWsmtxcaSettlement</c> del SDK original): el IVA de cada línea se
/// redondea half-even y se concilia con el IVA agrupado de la cabecera moviendo un centavo por vez (round-robin) entre líneas de la misma
/// alícuota, sin IVA negativo y con cada línea a no más de un centavo de su fórmula. El ajuste del total afirmado lo absorbe una línea por alícuota.
/// </summary>
internal static class WsmtxcaLines
{
    private const int ConditionExempt = 2;
    private const int ConditionUntaxed = 1;
    private const int MaxCodeLength = 50;
    private const int MaxMatrixUnits = 999_999;
    private const int MaxUnitPriceDecimals = 6;
    private const int BasisPointsDenominator = 10_000;
    private const int UnitBonus = 99;
    private const int UnitDeposit = 97;
    private const string InvariantMessage = "The derived WSMTXCA VAT does not fit its lines. This is an SDK invariant failure.";

    /// <summary>Deriva las líneas.</summary>
    /// <param name="voucherClass">Clase del comprobante; el IVA por línea solo se informa en la clase A.</param>
    /// <param name="items">Los ítems de la cabecera.</param>
    /// <param name="vatAdjustment">Ajuste de IVA de la cabecera (<see cref="IssueAmounts.VatAdjustment"/>).</param>
    /// <exception cref="ArcaValidationException">Detalle de línea inválido o total que no cabe en las fórmulas de los ítems.</exception>
    /// <exception cref="ArcaInvariantException">El IVA conciliado no cabe en sus líneas (defecto del SDK).</exception>
    internal static WsmtxcaSettlement Derive(VoucherClass voucherClass, IReadOnlyList<LineItem>? items, long vatAdjustment)
    {
        if (items is null or { Count: 0 })
        {
            throw ValidationErrors.InvalidValue("items", "a non-empty array of items");
        }

        var drafts = new List<Draft>(items.Count);
        var groups = new Dictionary<VatRate, RateGroup>();
        var order = new List<VatRate>();
        for (var index = 0; index < items.Count; index++)
        {
            var path = $"items[{index}]";
            var item = items[index] ?? throw ValidationErrors.InvalidValue(path, "an item object");
            drafts.Add(MakeDraft(item, path, groups, order));
        }

        Reconcile(drafts, groups, order);
        Absorb(drafts, vatAdjustment);

        var lines = drafts
            .Select(d => d.Line with { Amount = d.Amount, VatAmount = voucherClass == VoucherClass.A ? d.Vat : null })
            .ToList();
        var byCondition = new Dictionary<int, long>();
        foreach (var draft in drafts.Where(d => d.Rate is not null))
        {
            var id = (int)draft.Rate!.Value;
            byCondition[id] = byCondition.GetValueOrDefault(id) + draft.Vat;
        }

        return new WsmtxcaSettlement(lines, byCondition);
    }

    private static Draft MakeDraft(LineItem item, string path, Dictionary<VatRate, RateGroup> groups, List<VatRate> order)
    {
        // El detalle se valida antes que el dinero, como en el original.
        var line = BuildLine(item, path);
        var (amount, vatRate) = WsfeAmounts.VatItemAmount(item, path);
        if (!ArcaDecimal.TryGetBasisPoints(vatRate, out var basisPoints))
        {
            var condition = vatRate == VatRate.Exempt ? ConditionExempt : ConditionUntaxed;
            return new Draft(line with { VatConditionId = condition }, amount, 0, null, 0, null, null, new Formula(amount, 1));
        }

        if (!groups.TryGetValue(vatRate, out var group))
        {
            group = new RateGroup();
            groups[vatRate] = group;
            order.Add(vatRate);
        }

        var isGross = item.Kind == LineItemKind.Gross;
        if (isGross)
        {
            group.Gross += amount;
        }
        else
        {
            group.Net += amount;
        }

        // Una línea gross ya incluye su IVA; una net lo suma.
        var vat = isGross
            ? amount - (long)ArcaDecimal.RoundHalfEven((Int128)amount * BasisPointsDenominator, BasisPointsDenominator + basisPoints)
            : (long)ArcaDecimal.RoundHalfEven((Int128)amount * basisPoints, BasisPointsDenominator);
        return new Draft(
            line with { VatConditionId = (int)vatRate },
            isGross ? amount : amount + vat,
            vat,
            vatRate,
            basisPoints,
            item.Kind,
            isGross ? new Formula((Int128)amount * basisPoints, BasisPointsDenominator + basisPoints) : new Formula((Int128)amount * basisPoints, BasisPointsDenominator),
            isGross ? new Formula(amount, 1) : new Formula((Int128)amount * (BasisPointsDenominator + basisPoints), BasisPointsDenominator));
    }

    // El IVA agrupado de la cabecera puede diferir en centavos de la suma de las líneas de una alícuota: se reparte entre ellas de a un centavo.
    private static void Reconcile(List<Draft> drafts, Dictionary<VatRate, RateGroup> groups, List<VatRate> order)
    {
        foreach (var rate in order)
        {
            ArcaDecimal.TryGetBasisPoints(rate, out var basisPoints);
            var group = groups[rate];
            var netFromGross = (long)ArcaDecimal.RoundHalfEven(group.Gross * BasisPointsDenominator, BasisPointsDenominator + basisPoints);
            var netVat = (long)ArcaDecimal.RoundHalfEven(group.Net * basisPoints, BasisPointsDenominator);
            Settle(drafts, d => d.Rate == rate && d.Kind == LineItemKind.Net, netVat - SumVat(drafts, rate, LineItemKind.Net), movesItem: true);
            // El importe de una línea gross es fijo: su IVA se mueve dentro de él.
            Settle(drafts, d => d.Rate == rate && d.Kind == LineItemKind.Gross, (long)group.Gross - netFromGross - SumVat(drafts, rate, LineItemKind.Gross), movesItem: false);
        }
    }

    private static long SumVat(List<Draft> drafts, VatRate rate, LineItemKind kind) =>
        drafts.Where(d => d.Rate == rate && d.Kind == kind).Sum(d => d.Vat);

    private static void Settle(List<Draft> drafts, Func<Draft, bool> of, long amount, bool movesItem)
    {
        var targets = drafts.Where(of).ToList();
        var remaining = amount;
        var cursor = 0;
        while (remaining != 0)
        {
            var step = remaining > 0 ? 1 : -1;
            Draft? target = null;
            for (var offset = 0; offset < targets.Count; offset++)
            {
                var index = (cursor + offset) % targets.Count;
                if (CanMove(targets[index], step, movesItem))
                {
                    target = targets[index];
                    cursor = (index + 1) % targets.Count;
                    break;
                }
            }

            if (target is null)
            {
                throw new ArcaInvariantException(InvariantMessage);
            }

            Apply(target, step, movesItem);
            remaining -= step;
        }
    }

    private static bool CanMove(Draft draft, int step, bool movesItem)
    {
        var vat = draft.Vat + step;
        if (vat < 0 || (draft.BasisPoints == 0 && draft.Rate is not null && vat != 0))
        {
            return false;
        }

        if (draft.VatFormula is { } formula && !WithinAbsoluteCent(vat, formula))
        {
            return false;
        }

        return !movesItem || WithinAbsoluteCent(draft.Amount + step, draft.AmountFormula);
    }

    private static bool WithinAbsoluteCent(long value, Formula formula) =>
        Int128.Abs(value * formula.Denominator - formula.Numerator) <= formula.Denominator;

    private static void Apply(Draft draft, int step, bool movesItem)
    {
        draft.Vat += step;
        if (movesItem)
        {
            draft.Amount += step;
        }
    }

    // El ajuste del total afirmado lo absorbe, a lo sumo, una línea elegible por alícuota positiva (nunca la de 0 %).
    private static void Absorb(List<Draft> drafts, long adjustment)
    {
        if (adjustment == 0)
        {
            return;
        }

        var step = adjustment > 0 ? 1 : -1;
        var remaining = adjustment;
        foreach (var rate in drafts.Where(d => d.Rate is not null && d.BasisPoints > 0).Select(d => d.Rate!.Value).Distinct().ToList())
        {
            var target = drafts.Find(d => d.Rate == rate && CanMove(d, step, movesItem: true));
            if (target is null)
            {
                continue;
            }

            Apply(target, step, movesItem: true);
            remaining -= step;
            if (remaining == 0)
            {
                return;
            }
        }

        throw new ArcaValidationException(
            ArcaValidationCodes.AmountMismatch,
            "total cannot be reconciled with WSMTXCA item formulas within ARCA's tolerance.",
            "total");
    }

    // Detalle de línea: descripción, cantidad, unidad y precio siempre; GTIN con sus unidades salvo en las unidades 97 y 99 (reglas 500-505 y 520).
    private static WsmtxcaItem BuildLine(LineItem item, string path)
    {
        if (string.IsNullOrWhiteSpace(item.Description))
        {
            throw ValidationErrors.InvalidValue($"{path}.description", "a non-empty description");
        }

        if (item.Quantity is not > 0)
        {
            throw ValidationErrors.InvalidValue($"{path}.quantity", "a positive quantity");
        }

        if (item.Unit is not >= 0)
        {
            throw ValidationErrors.InvalidValue($"{path}.unit", "an ARCA unit of measure code");
        }

        if (item.UnitPrice is not { } price || price < 0 || decimal.Round(price, MaxUnitPriceDecimals) != price)
        {
            throw ValidationErrors.InvalidValue($"{path}.unitPrice", "a major-unit decimal string with at most six decimals");
        }

        if (item.Code is { Length: > MaxCodeLength })
        {
            throw ValidationErrors.InvalidValue($"{path}.code", "at most 50 characters");
        }

        if (item.MatrixCode is not null && string.IsNullOrWhiteSpace(item.MatrixCode))
        {
            throw ValidationErrors.InvalidValue($"{path}.matrixCode", "a GTIN or ARCA generic code");
        }

        if (item.MatrixUnits is not null and not (>= 1 and <= MaxMatrixUnits))
        {
            throw ValidationErrors.InvalidValue($"{path}.matrixUnits", "a whole number from 1 to 999999");
        }

        if ((item.MatrixCode is null) != (item.MatrixUnits is null))
        {
            throw ValidationErrors.InvalidValue(
                item.MatrixCode is null ? $"{path}.matrixCode" : $"{path}.matrixUnits", "matrixCode and matrixUnits together");
        }

        if (item.MatrixCode is null && item.Unit is not (UnitDeposit or UnitBonus))
        {
            throw ValidationErrors.InvalidValue(
                $"{path}.matrixCode", "a GTIN or ARCA generic code with matrixUnits, unless unit is 97 or 99");
        }

        return new WsmtxcaItem
        {
            MatrixUnits = item.MatrixUnits,
            MatrixCode = item.MatrixCode,
            Code = item.Code,
            Description = item.Description,
            Quantity = item.Quantity.Value,
            Unit = item.Unit.Value,
            UnitPrice = price,
            Discount = ArcaDecimal.AssertAmount(item.Discount ?? 0, $"{path}.discount"),
            VatConditionId = 0,
            Amount = 0,
        };
    }

    private readonly record struct Formula(Int128 Numerator, Int128 Denominator);

    private sealed class RateGroup
    {
        internal Int128 Net { get; set; }

        internal Int128 Gross { get; set; }
    }

    private sealed class Draft(
        WsmtxcaItem line,
        long amount,
        long vat,
        VatRate? rate,
        int basisPoints,
        LineItemKind? kind,
        Formula? vatFormula,
        Formula amountFormula)
    {
        internal WsmtxcaItem Line { get; } = line;

        internal long Amount { get; set; } = amount;

        internal long Vat { get; set; } = vat;

        internal VatRate? Rate { get; } = rate;

        internal int BasisPoints { get; } = basisPoints;

        internal LineItemKind? Kind { get; } = kind;

        internal Formula? VatFormula { get; } = vatFormula;

        internal Formula AmountFormula { get; } = amountFormula;
    }
}
