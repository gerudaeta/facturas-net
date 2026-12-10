namespace Facturas.Net.Internal;

/// <summary>Proyecta un comprobante de cable de exportación a su cabecera y vista previa públicas.</summary>
internal static class ExportPreviews
{
    internal static ExportPreview From(ExportPrepared prepared, IReadOnlyList<ExportVoucherSummary>? originals = null) =>
        new((VoucherType)prepared.Voucher.VoucherType, prepared.Voucher.VoucherDate ?? throw new ArcaInvariantException("A prepared export voucher has no date."), Header(prepared.Voucher), prepared.Amounts, prepared.Voucher)
        {
            Originals = originals,
        };

    internal static ExportHeader Header(WsfexVoucher voucher) =>
        new((ExportType)voucher.ExportType, voucher.Destination, voucher.ReceiverName, voucher.ReceiverAddress, voucher.CurrencyId, (ExportLanguage)voucher.Language)
        {
            ReceiverTaxId = voucher.ReceiverTaxId,
            ReceiverCountryTaxId = voucher.ReceiverCountryTaxId,
            ExchangeRate = voucher.ExchangeRate,
            PaidInForeignCurrency = voucher.SameCurrencyForeignCancellation,
            Incoterms = voucher.Incoterms,
            IncotermsDetail = voucher.IncotermsDetail,
            PermitExists = voucher.PermitExists,
            PaymentTerms = voucher.PaymentTerms,
            PaymentDate = voucher.PaymentDate,
        };
}
