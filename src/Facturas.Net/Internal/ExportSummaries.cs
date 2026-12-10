namespace Facturas.Net.Internal;

/// <summary>Proyecta un comprobante consultado en WSFEX a su resumen público.</summary>
internal static class ExportSummaries
{
    internal static ExportVoucherSummary From(WsfexVoucherInfo info) =>
        new(info.Number)
        {
            SalesPoint = info.SalesPoint,
            VoucherType = info.VoucherType,
            RequestId = info.Id,
            Date = info.VoucherDate,
            ExportType = info.ExportType,
            Destination = info.Destination,
            ReceiverName = Present(info.ReceiverName),
            ReceiverAddress = Present(info.ReceiverAddress),
            ReceiverTaxId = info.ReceiverTaxId,
            ReceiverCountryTaxId = info.ReceiverCountryTaxId,
            CurrencyId = Present(info.CurrencyId),
            ExchangeRate = info.ExchangeRate,
            TotalAmount = info.TotalAmount,
            Result = info.Result,
            Cae = info.Cae,
            CaeExpiry = info.CaeExpiry,
        };

    private static string? Present(string value) => value.Length == 0 ? null : value;
}
