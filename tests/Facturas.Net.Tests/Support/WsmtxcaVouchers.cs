namespace Facturas.Net.Tests.Support;

/// <summary>Comprobantes WSMTXCA tipados armados a mano a partir de los <c>comprobante-*.request.asserted.json</c>.</summary>
internal static class WsmtxcaVouchers
{
    internal static WsmtxcaVoucher FacturaA() => new()
    {
        VoucherType = 1,
        SalesPoint = 4,
        VoucherNumber = 12,
        VoucherDate = new DateOnly(2026, 3, 4),
        DocumentType = 80,
        DocumentNumber = 30717329654,
        ReceiverVatConditionId = 1,
        TaxableAmount = 10000,
        NonTaxableAmount = 0,
        ExemptAmount = 0,
        TaxAmount = 0,
        TotalAmount = 12100,
        CurrencyId = "PES",
        ExchangeRate = 1m,
        Concept = 1,
        Items =
        [
            new WsmtxcaItem
            {
                MatrixCode = "7790001001054",
                MatrixUnits = 1,
                Description = "Ventas varias",
                Quantity = 1m,
                Unit = 7,
                UnitPrice = 100m,
                VatConditionId = 5,
                VatAmount = 2100,
                Amount = 12100,
            },
        ],
        VatSubtotals = [new WsfeVatRate(5, 10000, 2100)],
    };

    /// <summary>Todos los bloques opcionales, en el orden del SPEC.</summary>
    internal static WsmtxcaVoucher Full() => FacturaA() with
    {
        DocumentType = 80,
        TaxAmount = 300,
        TotalAmount = 12400,
        ExchangeRate = 1050.5m,
        ServiceStartDate = new DateOnly(2026, 3, 1),
        ServiceEndDate = new DateOnly(2026, 3, 31),
        PaymentDueDate = new DateOnly(2026, 4, 10),
        SameCurrencyForeignCancellation = true,
        AssociatedVouchers = [new WsfeAssociatedVoucher(1, 4, 9, "20304050607", new DateOnly(2026, 2, 1))],
        AssociatedPeriod = new WsfePeriod(new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 28)),
        Buyers = [new WsfeBuyer(80, 20304050607, 50.5m)],
        Taxes = [new WsfeTax(2, "IIBB", 10000, 3m, 300)],
        AdditionalData = [new WsmtxcaAdditionalData(21, "1234567890123456789012", "EMISOR.ALIAS"), new WsmtxcaAdditionalData(27, "SCA")],
        Activities = [new WsfeActivity(620100)],
        Items =
        [
            new WsmtxcaItem
            {
                MatrixUnits = 2,
                MatrixCode = "7790001001054",
                Code = "A-1",
                Description = "Producto <uno> & más",
                Quantity = 1.5m,
                Unit = 7,
                UnitPrice = 66.666667m,
                Discount = 50,
                VatConditionId = 5,
                VatAmount = 2100,
                Amount = 12100,
            },
        ],
    };
}
