namespace Facturas.Net.Tests.Support;

/// <summary>Comprobantes WSFEX tipados, armados a mano a partir de los objetos de los tests del original.</summary>
internal static class WsfexVouchers
{
    /// <summary>Factura E de bienes del original (<c>createGoodsInvoice</c>), con el importe en centavos.</summary>
    internal static WsfexVoucher GoodsInvoice() => new()
    {
        VoucherType = 19,
        SalesPoint = 3,
        VoucherDate = new DateOnly(2026, 10, 1),
        ExportType = 1,
        PermitExists = false,
        Destination = 203,
        ReceiverName = "Joao Da Silva",
        ReceiverCountryTaxId = "50000000016",
        ReceiverAddress = "Rua 76 km 34.5 Alagoas",
        CurrencyId = "DOL",
        ExchangeRate = 1450.25m,
        TotalAmount = 50000,
        PaymentTerms = "Contado",
        Incoterms = "FOB",
        Language = 1,
        Items = [new WsfexItem { Description = "Producto", Quantity = 2m, Unit = 7, UnitPrice = 250m, Amount = 50000 }],
    };

    /// <summary>Factura E de servicios: sin permiso, sin fecha de comprobante y con el permiso vacío.</summary>
    internal static WsfexVoucher ServicesInvoice() => new()
    {
        VoucherType = 19,
        SalesPoint = 3,
        ExportType = 2,
        Destination = 203,
        ReceiverName = "Cliente",
        ReceiverAddress = "Domicilio",
        ReceiverTaxId = "X-1",
        CurrencyId = "DOL",
        SameCurrencyForeignCancellation = true,
        TotalAmount = 10000,
        Language = 2,
        Items = [new WsfexItem { Description = "Servicio", Unit = 99, Amount = 10000 }],
    };

    /// <summary>Nota de débito E con todos los campos opcionales del original (<c>createGoodsInvoice</c> con sus overrides).</summary>
    internal static WsfexVoucher FullDebitNote() => GoodsInvoice() with
    {
        VoucherType = 20,
        PermitExists = true,
        Permits = [new WsfexPermit("09052EC01006154G", 203)],
        ReceiverTaxId = "PJ54482221-l",
        SameCurrencyForeignCancellation = false,
        CommercialObservations = "Sin observaciones",
        Observations = "Nota",
        AssociatedVouchers = [new WsfexAssociatedVoucher(19, 3, 6, "20123456786")],
        IncotermsDetail = "Puerto",
        Items = [new WsfexItem { Code = "PRO1", Description = "Producto", Quantity = 2m, Unit = 7, UnitPrice = 250m, Discount = 0m, Amount = 50000 }],
        PaymentDate = new DateOnly(2026, 10, 15),
        Activities = [new WsfexActivity("011211")],
    };

    /// <summary>Nota de crédito E de bienes asociada a la factura 3-6.</summary>
    internal static WsfexVoucher CreditNote() => GoodsInvoice() with
    {
        VoucherType = 21,
        PermitExists = null,
        AssociatedVouchers = [new WsfexAssociatedVoucher(19, 3, 6, null)],
        Items = [new WsfexItem { Description = "Devolucion", Quantity = 1m, Unit = 7, UnitPrice = 250m, Amount = 25000 }],
        TotalAmount = 25000,
        PaymentTerms = null,
    };
}
