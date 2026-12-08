namespace Facturas.Net.Internal;

/// <summary>Validación de los tributos y del desglose revisado de un <see cref="IssueRequest"/>, con los campos y mensajes del SDK original.</summary>
internal static class IssuanceValidation
{
    internal static void ValidateTaxes(IReadOnlyList<Tribute>? taxes)
    {
        if (taxes is null)
        {
            return;
        }

        foreach (var tax in taxes)
        {
            if (tax is null)
            {
                throw ValidationErrors.Bad("taxes");
            }

            if (tax.Id <= 0)
            {
                throw ValidationErrors.Bad("taxes.id");
            }

            ArcaDecimal.AssertAmount(tax.Base, "taxes.base");
            ArcaDecimal.AssertAmount(tax.Amount, "taxes.amount");
            if (tax.Rate < 0)
            {
                throw ValidationErrors.Bad("taxes.rate");
            }
        }
    }

    internal static void ValidateOptionalFields(IReadOnlyList<WsfeOptionalField>? fields)
    {
        foreach (var field in fields ?? [])
        {
            if (field is null || string.IsNullOrEmpty(field.Id) || !field.Id.All(char.IsAsciiDigit) || field.Value is null)
            {
                throw ValidationErrors.Bad("optionalFields");
            }
        }
    }

    internal static void ValidateBuyers(IReadOnlyList<WsfeBuyer>? buyers)
    {
        foreach (var buyer in buyers ?? [])
        {
            if (buyer is null)
            {
                throw ValidationErrors.Bad("buyers");
            }

            if (buyer.DocumentType <= 0)
            {
                throw ValidationErrors.Bad("buyers.documentType");
            }

            if (buyer.DocumentNumber <= 0)
            {
                throw ValidationErrors.Bad("buyers.documentNumber");
            }

            if (buyer.Percentage is <= 0 or > 100)
            {
                throw ValidationErrors.Bad("buyers.percentage");
            }
        }
    }

    internal static void ValidateActivities(IReadOnlyList<WsfeActivity>? activities)
    {
        foreach (var activity in activities ?? [])
        {
            if (activity is null || activity.Id <= 0)
            {
                throw ValidationErrors.Bad("activities.id");
            }
        }
    }

    /// <summary>Suma de los importes de los tributos, validada contra el límite de ARCA.</summary>
    internal static long TributeTotal(IReadOnlyList<Tribute>? taxes)
    {
        Int128 total = 0;
        foreach (var tax in taxes ?? [])
        {
            total += tax.Amount;
        }

        return ArcaDecimal.FitAmount(total, "taxes.total");
    }

    internal static void ValidateReviewed(VoucherAmounts amounts)
    {
        ArcaDecimal.AssertAmount(amounts.Net, "amounts.net");
        ArcaDecimal.AssertAmount(amounts.Vat, "amounts.vat");
        var rows = amounts.VatRates ?? [];
        foreach (var row in rows)
        {
            if (row is null || !IsReviewedRateId(row.Id))
            {
                throw ValidationErrors.Bad("amounts.vatRates.id");
            }

            ArcaDecimal.AssertAmount(row.Base, "amounts.vatRates.base");
            ArcaDecimal.AssertAmount(row.Amount, "amounts.vatRates.amount");
        }

        if (rows.Select(r => r.Id).Distinct().Count() != rows.Count)
        {
            throw ValidationErrors.Bad("amounts.vatRates");
        }

        ArcaDecimal.AssertAmount(amounts.Exempt ?? 0, "amounts.exempt");
        ArcaDecimal.AssertAmount(amounts.Untaxed ?? 0, "amounts.untaxed");
    }

    // Los ids de AlicIva son los de las alícuotas con porcentaje: 3, 4, 5, 6, 8 y 9.
    private static bool IsReviewedRateId(int id) => Enum.IsDefined((VatRate)id) && ArcaDecimal.TryGetBasisPoints((VatRate)id, out _);
}
