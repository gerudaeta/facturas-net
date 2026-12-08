namespace Facturas.Net.Internal;

/// <summary>
/// Reconciliación de un <see cref="WsfeVoucher"/> antes de enviarlo (la parte de importes y cotización de <c>normalizeWsfeVoucherInput</c>
/// del SDK original). Una falla es un error de input, no una violación de invariante: por eso lanza <see cref="ArcaValidationException"/>.
/// </summary>
internal static class WsfeVoucherValidator
{
    // Validación 10061 de WSFE: las notas, la clase C y la clase A con leyenda no concilian ImpNeto con la base de las alícuotas.
    // El manual enumera solo los tipos ordinarios y M; la familia FCE los replica uno a uno.
    private const int LegacyReceiptType = 15;

    private static readonly HashSet<int> _noNetBaseReconciliation =
    [
        (int)VoucherType.DebitNoteA,
        (int)VoucherType.CreditNoteA,
        (int)VoucherType.DebitNoteB,
        (int)VoucherType.CreditNoteB,
        (int)VoucherType.InvoiceC,
        (int)VoucherType.DebitNoteC,
        (int)VoucherType.CreditNoteC,
        LegacyReceiptType,
        (int)VoucherType.DebitNoteARetentionLegend,
        (int)VoucherType.CreditNoteARetentionLegend,
        (int)VoucherType.FceDebitNoteA,
        (int)VoucherType.FceCreditNoteA,
        (int)VoucherType.FceDebitNoteB,
        (int)VoucherType.FceCreditNoteB,
        (int)VoucherType.FceInvoiceC,
        (int)VoucherType.FceDebitNoteC,
        (int)VoucherType.FceCreditNoteC,
    ];

    internal static void Validate(WsfeVoucher voucher)
    {
        ValidateExchangeRate(voucher);
        ValidateAmounts(voucher);
    }

    private static void ValidateExchangeRate(WsfeVoucher voucher)
    {
        if (voucher.CurrencyId == Currency.PesoId)
        {
            if (voucher.ExchangeRate is { } rate && ArcaDecimal.NormalizeExchangeRate(rate, "exchangeRate") != 1m)
            {
                throw new ArcaValidationException(
                    ArcaValidationCodes.InvalidExchangeRate,
                    "exchangeRate must be 1 when currencyId is PES.",
                    "exchangeRate",
                    "1 when currencyId is PES");
            }

            return;
        }

        if (voucher.ExchangeRate is null)
        {
            if (voucher.SameCurrencyForeignCancellation == true)
            {
                return;
            }

            throw ValidationErrors.Missing(
                "exchangeRate is required unless sameCurrencyForeignCancellation is S for a foreign-currency voucher.",
                "exchangeRate",
                "a positive exchange rate unless sameCurrencyForeignCancellation is S");
        }

        ArcaDecimal.NormalizeExchangeRate(voucher.ExchangeRate.Value, "exchangeRate");
    }

    private static void ValidateAmounts(WsfeVoucher voucher)
    {
        var total = ArcaDecimal.AssertAmount(voucher.TotalAmount, "totalAmount");
        var untaxed = ArcaDecimal.AssertAmount(voucher.NonTaxableAmount, "nonTaxableAmount");
        var net = ArcaDecimal.AssertAmount(voucher.NetAmount, "netAmount");
        var exempt = ArcaDecimal.AssertAmount(voucher.ExemptAmount, "exemptAmount");
        var tax = ArcaDecimal.AssertAmount(voucher.TaxAmount, "taxAmount");
        var vat = ArcaDecimal.AssertAmount(voucher.VatAmount, "vatAmount");

        AssertMatch(total, untaxed + net + exempt + tax + vat, "totalAmount", "the sum of nonTaxableAmount, netAmount, exemptAmount, taxAmount, and vatAmount");

        var vatRates = voucher.VatRates ?? [];
        if (vat > 0 && vatRates.Count == 0)
        {
            throw ValidationErrors.Missing(
                "vatRates is required when vatAmount is greater than zero.", "vatRates", "VAT detail whose amounts reconcile with vatAmount");
        }

        if (vatRates.Count > 0)
        {
            long rateAmounts = 0;
            long rateBases = 0;
            for (var i = 0; i < vatRates.Count; i++)
            {
                rateBases += ArcaDecimal.AssertAmount(vatRates[i].BaseAmount, $"vatRates[{i}].baseAmount");
                rateAmounts += ArcaDecimal.AssertAmount(vatRates[i].Amount, $"vatRates[{i}].amount");
            }

            AssertMatch(vat, rateAmounts, "vatAmount", "the sum of vatRates[].amount", vatRates.Count);
            if (!_noNetBaseReconciliation.Contains(voucher.VoucherType))
            {
                AssertMatch(net, rateBases, "netAmount", "the sum of vatRates[].baseAmount", vatRates.Count);
            }
        }

        var taxes = voucher.Taxes ?? [];
        if (tax > 0 && taxes.Count == 0)
        {
            throw ValidationErrors.Missing(
                "taxes is required when taxAmount is greater than zero.", "taxes", "tax detail whose amounts reconcile with taxAmount");
        }

        if (taxes.Count > 0)
        {
            long taxAmounts = 0;
            for (var i = 0; i < taxes.Count; i++)
            {
                ArcaDecimal.AssertAmount(taxes[i].BaseAmount, $"taxes[{i}].baseAmount");
                ArcaDecimal.NormalizePercentage(taxes[i].Rate, $"taxes[{i}].rate");
                taxAmounts += ArcaDecimal.AssertAmount(taxes[i].Amount, $"taxes[{i}].amount");
            }

            AssertMatch(tax, taxAmounts, "taxAmount", "the sum of taxes[].amount", taxes.Count);
        }
    }

    private static void AssertMatch(long actual, long expected, string field, string expectedDescription, long absoluteCentAllowance = 1)
    {
        if (!ArcaDecimal.IsWithinTolerance(actual, expected, absoluteCentAllowance))
        {
            throw new ArcaValidationException(
                ArcaValidationCodes.AmountMismatch,
                $"{field} does not reconcile within ARCA's documented tolerance.",
                field,
                $"within ARCA tolerance of {expectedDescription}");
        }
    }
}
