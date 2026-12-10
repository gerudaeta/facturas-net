using AwesomeAssertions;
using Facturas.Net.Internal;

namespace Facturas.Net.Tests.Export;

/// <summary>Derivación de la factura E: el mismo input que el original da el mismo comprobante de cable y los mismos errores.</summary>
public class ExportDerivationTests
{
    private static readonly DateOnly _today = new(2026, 10, 2);

    internal static ExportIssueRequest Services() => new()
    {
        SalesPoint = 5,
        To = new ExportReceiver { Country = 203, Name = "Joao Da Silva", Address = "Rua 76 km 34.5 Alagoas", TaxId = "PJ54482221-l" },
        Export = new ExportOfServices { PaymentDate = new DateOnly(2026, 10, 15) },
        Currency = Currency.Usd,
        ExchangeRate = 1450.5m,
        PaymentTerms = "Transferencia bancaria",
        Items = [new ExportItem { Description = "Desarrollo de software", Unit = 7, Quantity = 2, UnitPrice = 750m, Amount = 150_000 }],
    };

    internal static ExportIssueRequest Goods() => Services() with
    {
        Export = new ExportOfGoods { Incoterms = "FOB" },
        Items = [new ExportItem { Description = "Yerba mate 1 kg", Unit = 1, Quantity = 10, UnitPrice = 4.5m, Discount = 500, Amount = 4000 }],
    };

    public static TheoryData<string, ExportIssueRequest, string, string> Rejections()
    {
        var item = Services().Items[0];
        return new()
        {
            { "missing rate", Services() with { ExchangeRate = null }, ArcaValidationCodes.MissingField, "exchangeRate" },
            { "ARS rate other than 1", Services() with { Currency = Currency.Ars, ExchangeRate = 2m }, ArcaValidationCodes.InvalidValue, "exchangeRate" },
            { "foreign payment in pesos", Services() with { Currency = Currency.Ars, ExchangeRate = null, PaidInForeignCurrency = true }, ArcaValidationCodes.InvalidValue, "paidInForeignCurrency" },
            { "no tax id", Services() with { To = Services().To with { TaxId = null } }, ArcaValidationCodes.MissingField, "to.taxId" },
            { "short country tax id", Services() with { To = Services().To with { CountryTaxId = "123" } }, ArcaValidationCodes.InvalidValue, "to.countryTaxId" },
            { "empty payment terms", Services() with { PaymentTerms = "" }, ArcaValidationCodes.MissingField, "paymentTerms" },
            { "payment before the voucher", Services() with { Export = new ExportOfServices { PaymentDate = new DateOnly(2026, 10, 1) } }, ArcaValidationCodes.InvalidValue, "export.paymentDate" },
            { "lowercase incoterm", Goods() with { Export = new ExportOfGoods { Incoterms = "fob" } }, ArcaValidationCodes.InvalidValue, "export.incoterms" },
            { "empty permit list", Goods() with { Export = new ExportOfGoods { Incoterms = "FOB", Permits = [] } }, ArcaValidationCodes.InvalidValue, "export.permits" },
            { "amount off its product", Services() with { Items = [item with { Amount = 149_000 }] }, ArcaValidationCodes.AmountMismatch, "items[0].amount" },
            { "positive discount line", Services() with { Items = [new ExportItem { Description = "Descuento", Unit = 99, Amount = 100 }] }, ArcaValidationCodes.InvalidValue, "items[0].amount" },
            { "priced unit without quantity", Services() with { Items = [new ExportItem { Description = "Horas", Unit = 7, Amount = 100 }] }, ArcaValidationCodes.InvalidValue, "items[0].quantity" },
            { "total off the sum", Services() with { Total = 1 }, ArcaValidationCodes.AmountMismatch, "total" },
            { "sales point out of range", Services() with { SalesPoint = 99_999 }, ArcaValidationCodes.InvalidValue, "salesPoint" },
            { "country out of range", Services() with { To = Services().To with { Country = 1000 } }, ArcaValidationCodes.InvalidValue, "to.country" },
            { "blank receiver name", Services() with { To = Services().To with { Name = " " } }, ArcaValidationCodes.MissingField, "to.name" },
            { "long receiver name", Services() with { To = Services().To with { Name = new string('x', 201) } }, ArcaValidationCodes.InvalidValue, "to.name" },
            { "long address", Services() with { To = Services().To with { Address = new string('x', 301) } }, ArcaValidationCodes.InvalidValue, "to.address" },
            { "long payment terms", Services() with { PaymentTerms = new string('x', 51) }, ArcaValidationCodes.InvalidValue, "paymentTerms" },
            { "long observations", Services() with { Observations = new string('x', 1001) }, ArcaValidationCodes.InvalidValue, "observations" },
            { "long commercial observations", Services() with { CommercialObservations = new string('x', 4001) }, ArcaValidationCodes.InvalidValue, "commercialObservations" },
            { "long incoterm detail", Goods() with { Export = new ExportOfGoods { Incoterms = "FOB", IncotermsDetail = new string('x', 21) } }, ArcaValidationCodes.InvalidValue, "export.incotermsDetail" },
            { "malformed permit id", Goods() with { Export = new ExportOfGoods { Incoterms = "FOB", Permits = [new WsfexPermit("123", 203)] } }, ArcaValidationCodes.InvalidValue, "export.permits[0].id" },
            { "permit destination out of range", Goods() with { Export = new ExportOfGoods { Incoterms = "FOB", Permits = [new WsfexPermit("09052EC01006154G", 0)] } }, ArcaValidationCodes.InvalidValue, "export.permits[0].destination" },
            {
                "duplicate permit and destination",
                Goods() with { Export = new ExportOfGoods { Incoterms = "FOB", Permits = [new WsfexPermit("09052EC01006154G", 203), new WsfexPermit("09052EC01006154G", 203)] } },
                ArcaValidationCodes.InvalidValue,
                "export.permits"
            },
            { "no export", Services() with { Export = null! }, ArcaValidationCodes.MissingField, "export" },
            { "empty items", Services() with { Items = [] }, ArcaValidationCodes.InvalidValue, "items" },
            { "unit out of range", Services() with { Items = [item with { Unit = 100 }] }, ArcaValidationCodes.InvalidValue, "items[0].unit" },
            { "negative amount in an ordinary unit", Services() with { Items = [new ExportItem { Description = "Horas", Unit = 7, Amount = -1, Quantity = 1, UnitPrice = 0m }] }, ArcaValidationCodes.InvalidValue, "items[0].amount" },
            { "amount over 13 digits", Services() with { Items = [new ExportItem { Description = "Anticipo", Unit = 97, Amount = 1_000_000_000_000_000 }] }, ArcaValidationCodes.InvalidValue, "items[0].amount" },
            { "negative sum", Services() with { Items = [new ExportItem { Description = "Descuento", Unit = 99, Amount = -100 }] }, ArcaValidationCodes.InvalidValue, "items" },
            { "quantity on a discount line", Services() with { Items = [new ExportItem { Description = "Descuento", Unit = 99, Amount = -100, Quantity = 1 }] }, ArcaValidationCodes.InvalidValue, "items[0].quantity" },
            { "price on an advance", Services() with { Items = [new ExportItem { Description = "Anticipo", Unit = 97, Amount = 100, UnitPrice = 1m }] }, ArcaValidationCodes.InvalidValue, "items[0].unitPrice" },
            { "zero quantity", Services() with { Items = [item with { Quantity = 0m }] }, ArcaValidationCodes.InvalidValue, "items[0].quantity" },
            { "seven decimals of quantity", Services() with { Items = [item with { Quantity = 1.0000001m }] }, ArcaValidationCodes.InvalidValue, "items[0].quantity" },
            { "missing price", Services() with { Items = [item with { UnitPrice = null }] }, ArcaValidationCodes.InvalidValue, "items[0].unitPrice" },
            { "negative price", Services() with { Items = [item with { UnitPrice = -1m }] }, ArcaValidationCodes.InvalidValue, "items[0].unitPrice" },
            { "negative discount", Services() with { Items = [item with { Discount = -1 }] }, ArcaValidationCodes.InvalidValue, "items[0].discount" },
            { "discount over the line", Services() with { Items = [item with { Discount = 150_001, Amount = 0 }] }, ArcaValidationCodes.InvalidValue, "items[0].discount" },
            { "long item description", Services() with { Items = [item with { Description = new string('x', 4001) }] }, ArcaValidationCodes.InvalidValue, "items[0].description" },
            { "long item code", Services() with { Items = [item with { Code = new string('x', 51) }] }, ArcaValidationCodes.InvalidValue, "items[0].code" },
            { "undefined language", Services() with { Language = (ExportLanguage)9 }, ArcaValidationCodes.InvalidValue, "language" },
            { "negative total", Services() with { Total = -1 }, ArcaValidationCodes.InvalidValue, "total" },
            { "rate with seven decimals", Services() with { ExchangeRate = 1.0000001m }, ArcaValidationCodes.InvalidExchangeRate, "exchangeRate" },
        };
    }

    [Fact]
    public void Derive_AServicesInvoice_ProducesTheVoucherARCAExpects()
    {
        var prepared = ExportDerivation.Derive(Services(), _today);

        prepared.Voucher.Should().BeEquivalentTo(new WsfexVoucher
        {
            VoucherType = 19,
            SalesPoint = 5,
            VoucherDate = new DateOnly(2026, 10, 2),
            ExportType = 2,
            Destination = 203,
            ReceiverName = "Joao Da Silva",
            ReceiverAddress = "Rua 76 km 34.5 Alagoas",
            ReceiverTaxId = "PJ54482221-l",
            CurrencyId = "DOL",
            ExchangeRate = 1450.5m,
            TotalAmount = 150_000,
            PaymentTerms = "Transferencia bancaria",
            Language = 1,
            Items = [new WsfexItem { Description = "Desarrollo de software", Unit = 7, Quantity = 2m, UnitPrice = 750m, Amount = 150_000 }],
            PaymentDate = new DateOnly(2026, 10, 15),
        });
        prepared.Voucher.PermitExists.Should().BeNull();
        prepared.Amounts.Should().Be(new IssueAmounts(150_000, 150_000, 0));
    }

    [Fact]
    public void Derive_GoodsWithoutPermits_DeclareAPendingPermit()
    {
        var voucher = ExportDerivation.Derive(Goods(), _today).Voucher;

        voucher.ExportType.Should().Be(1);
        voucher.PermitExists.Should().BeFalse();
        voucher.Permits.Should().BeNull();
        voucher.Incoterms.Should().Be("FOB");
        voucher.TotalAmount.Should().Be(4000);
        voucher.Items[0].Discount.Should().Be(5m);
        voucher.Items[0].Amount.Should().Be(4000);
        voucher.PaymentDate.Should().BeNull();
    }

    [Fact]
    public void Derive_GoodsWithPermits_DeclareThemIssued()
    {
        var permits = new[] { new WsfexPermit("09052EC01006154G", 203) };

        var voucher = ExportDerivation.Derive(Goods() with { Export = new ExportOfGoods { Incoterms = "CIF", IncotermsDetail = "Puerto", Permits = permits } }, _today).Voucher;

        voucher.PermitExists.Should().BeTrue();
        voucher.Permits.Should().BeEquivalentTo(permits);
        voucher.IncotermsDetail.Should().Be("Puerto");
    }

    [Fact]
    public void Derive_MapsTheLanguageAndThePaymentInTheSameCurrency()
    {
        var voucher = ExportDerivation.Derive(Services() with { Language = ExportLanguage.English, PaidInForeignCurrency = true }, _today).Voucher;

        voucher.Language.Should().Be(2);
        voucher.SameCurrencyForeignCancellation.Should().BeTrue();
    }

    [Fact]
    public void Derive_OtherExports_UseExportType4AndNeedAPaymentDate()
    {
        var voucher = ExportDerivation.Derive(Services() with { Export = new ExportOfOther { PaymentDate = new DateOnly(2026, 10, 2) } }, _today).Voucher;

        voucher.ExportType.Should().Be(4);
        voucher.PaymentDate.Should().Be(new DateOnly(2026, 10, 2));
    }

    [Fact]
    public void Derive_PesosWithoutARate_SendRateOne()
    {
        var voucher = ExportDerivation.Derive(Services() with { Currency = Currency.Ars, ExchangeRate = null }, _today).Voucher;

        voucher.CurrencyId.Should().Be("PES");
        voucher.ExchangeRate.Should().Be(1m);
        voucher.SameCurrencyForeignCancellation.Should().BeNull();
    }

    [Fact]
    public void Derive_AGivenDate_ReplacesToday()
    {
        ExportDerivation.Derive(Services() with { Date = new DateOnly(2026, 10, 5) }, _today).Voucher.VoucherDate.Should().Be(new DateOnly(2026, 10, 5));
    }

    [Fact]
    public void Derive_AnyCurrencyWithAnExplicitRate_Passes()
    {
        var voucher = ExportDerivation.Derive(Services() with { Currency = Currency.FromId("060"), ExchangeRate = 1600.123456m }, _today).Voucher;

        voucher.CurrencyId.Should().Be("060");
        voucher.ExchangeRate.Should().Be(1600.123456m);
    }

    [Fact]
    public void Derive_AMatchingTotal_IsAccepted()
    {
        ExportDerivation.Derive(Services() with { Total = 150_000 }, _today).Amounts.Should().Be(new IssueAmounts(150_000, 150_000, 0));
    }

    [Fact]
    public void Derive_UnpricedUnits_AcceptNegativeDiscountsAndAdvancesOfEitherSign()
    {
        var items = new[]
        {
            Services().Items[0],
            new ExportItem { Description = "Descuento", Unit = 99, Amount = -50_000 },
            new ExportItem { Description = "Anticipo", Unit = 97, Amount = -1_000, Quantity = 0m },
            new ExportItem { Description = "Cargo", Unit = 0, Amount = 5_000 },
        };

        var prepared = ExportDerivation.Derive(Services() with { Items = items }, _today);

        prepared.Amounts.ComputedTotal.Should().Be(104_000);
        prepared.Voucher.Items[1].Quantity.Should().BeNull();
        prepared.Voucher.Items[1].UnitPrice.Should().BeNull();
        prepared.Voucher.Items[1].Amount.Should().Be(-50_000);
    }

    [Theory]
    [MemberData(nameof(Rejections))]
    public void Derive_RejectsInvalidInputBeforeAnyIo(string name, ExportIssueRequest request, string code, string field)
    {
        _ = name;

        FluentActions.Invoking(() => ExportDerivation.Derive(request, _today)).Should().Throw<ArcaValidationException>()
            .Which.Should().Match<ArcaValidationException>(e => e.Code == code && e.Field == field);
    }

    [Fact]
    public void Derive_AmountMismatch_ReportsTheExpectedAmountInCents()
    {
        var error = FluentActions.Invoking(() => ExportDerivation.Derive(Services() with { Items = [Services().Items[0] with { Amount = 149_000 }] }, _today))
            .Should().Throw<ArcaValidationException>().Which;

        error.Expected.Should().Be("150000");
    }

    [Fact]
    public void Derive_TotalMismatch_ReportsTheSumAsExpected()
    {
        FluentActions.Invoking(() => ExportDerivation.Derive(Services() with { Total = 1 }, _today)).Should().Throw<ArcaValidationException>()
            .Which.Expected.Should().Be("150000");
    }

    [Fact]
    public void AssertWindow_UsesTheVoucherDateOrToday_AndChecksOnlyWhenCalled()
    {
        var far = ExportDerivation.Derive(Services() with { Date = new DateOnly(2026, 12, 1), Export = new ExportOfServices { PaymentDate = new DateOnly(2026, 12, 2) } }, _today).Voucher;

        FluentActions.Invoking(() => ExportDerivation.AssertWindow(far, _today)).Should().Throw<ArcaValidationException>()
            .Which.Should().Match<ArcaValidationException>(e => e.Code == ArcaValidationCodes.DateOutsideWindow && e.Field == "date");
        FluentActions.Invoking(() => ExportDerivation.AssertWindow(far with { VoucherDate = null }, _today)).Should().NotThrow();
        FluentActions.Invoking(() => ExportDerivation.AssertWindow(far, new DateOnly(2026, 12, 3))).Should().NotThrow();
    }

    [Fact]
    public void AssertWindow_ServicesStayWithinTheMonth_GoodsDoNot()
    {
        var today = new DateOnly(2026, 10, 29);
        var nextMonth = new DateOnly(2026, 11, 2);

        FluentActions.Invoking(() => ExportDerivation.AssertWindow(ExportDerivation.Derive(Goods() with { Date = nextMonth }, today).Voucher, today)).Should().NotThrow();
        FluentActions.Invoking(() => ExportDerivation.AssertWindow(ExportDerivation.Derive(Services() with { Date = nextMonth, Export = new ExportOfServices { PaymentDate = nextMonth } }, today).Voucher, today))
            .Should().Throw<ArcaValidationException>().Which.Window.Should().Be((new DateOnly(2026, 10, 24), new DateOnly(2026, 10, 31)));
    }

    [Fact]
    public void Derive_DoesNotCheckTheDateWindow()
    {
        FluentActions.Invoking(() => ExportDerivation.Derive(Services() with { Date = new DateOnly(2030, 1, 1), Export = new ExportOfServices { PaymentDate = new DateOnly(2030, 1, 2) } }, _today))
            .Should().NotThrow();
    }
}
