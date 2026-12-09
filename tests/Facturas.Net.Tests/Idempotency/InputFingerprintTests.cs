using System.Globalization;
using AwesomeAssertions;
using Facturas.Net.Internal;

namespace Facturas.Net.Tests.Idempotency;

public class InputFingerprintTests
{
    private static IssueRequest Base() => new()
    {
        Issuer = IssuerCondition.RegisteredTaxpayer,
        SalesPoint = 1,
        To = Receiver.Registered(RegisteredCondition.RegisteredTaxpayer, 30717329654),
        Items = [LineItem.NetWithVat(10_000, VatRate.TwentyOne), LineItem.GrossWithVat(12_100, VatRate.TenAndHalf)],
        Date = new DateOnly(2026, 9, 4),
        Service = new ServicePeriod(new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 30), new DateOnly(2026, 10, 1)),
        Taxes = [new Tribute(2, 10_000, 3.5m, 350) { Description = "IIBB" }],
        OptionalFields = [new WsfeOptionalField("2101", "0170099220000000000000")],
        Buyers = [new WsfeBuyer(80, 30717329654, 50m)],
        Activities = [new WsfeActivity(620100)],
    };

    private static string Hash(IssueRequest request, StoreOperation operation = StoreOperation.Issue, string? represented = null, long? number = null) =>
        InputFingerprint.Compute(operation, request, represented, number);

    [Fact]
    public void Compute_IsA64CharLowercaseSha256Hex()
    {
        Hash(Base()).Should().MatchRegex("^[0-9a-f]{64}$");
    }

    [Fact]
    public void Compute_IsDeterministicForEqualRequestsBuiltIndependently()
    {
        Hash(Base()).Should().Be(Hash(Base()));
    }

    [Theory]
    [InlineData("de-DE")]
    [InlineData("es-AR")]
    [InlineData("ar-SA")]
    [InlineData("th-TH")]
    public void Compute_DoesNotDependOnTheCurrentCulture(string culture)
    {
        var expected = Hash(Base());
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo(culture);

            Hash(Base()).Should().Be(expected);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void Compute_GoldenValue_FlagsAnyChangeInTheFingerprintFormat()
    {
        Hash(Base(), StoreOperation.Issue, "30500010912", 77).Should().Be("9b82f09e2f96ca72208bae4284a6605037799e1bbf298c7436e90ad093de3887");
    }

    public static TheoryData<string, Func<IssueRequest, IssueRequest>> Mutations => new()
    {
        { "issuer", r => r with { Issuer = IssuerCondition.Monotributo } },
        { "salesPoint", r => r with { SalesPoint = 2 } },
        { "receiver cuit", r => r with { To = Receiver.Registered(RegisteredCondition.RegisteredTaxpayer, 20123456786) } },
        { "receiver condition", r => r with { To = Receiver.Registered(RegisteredCondition.Exempt, 30717329654) } },
        { "receiver named vs numeric", r => r with { To = new Receiver { Condition = ReceiverVatCondition.RegisteredTaxpayer, Cuit = 30717329654 } } },
        { "receiver dni", r => r with { To = Receiver.FinalConsumerWithDni(12_345_678) } },
        { "receiver document", r => r with { To = new Receiver { Condition = ReceiverVatCondition.ForeignCustomer, Document = new ReceiverDocument(94, 1) } } },
        { "item amount", r => r with { Items = [LineItem.NetWithVat(10_001, VatRate.TwentyOne), LineItem.GrossWithVat(12_100, VatRate.TenAndHalf)] } },
        { "item kind", r => r with { Items = [LineItem.GrossWithVat(10_000, VatRate.TwentyOne), LineItem.GrossWithVat(12_100, VatRate.TenAndHalf)] } },
        { "item vat", r => r with { Items = [LineItem.NetWithVat(10_000, VatRate.Five), LineItem.GrossWithVat(12_100, VatRate.TenAndHalf)] } },
        { "item order", r => r with { Items = [LineItem.GrossWithVat(12_100, VatRate.TenAndHalf), LineItem.NetWithVat(10_000, VatRate.TwentyOne)] } },
        { "items removed", r => r with { Items = [LineItem.NetWithVat(10_000, VatRate.TwentyOne)] } },
        { "amounts", r => r with { Items = null, Amounts = new VoucherAmounts { Net = 1, Vat = 0 } } },
        { "family", r => r with { Family = InvoiceFamily.RetentionLegend } },
        { "total", r => r with { Total = 1 } },
        { "date", r => r with { Date = new DateOnly(2026, 9, 5) } },
        { "date removed", r => r with { Date = null } },
        { "currency", r => r with { Currency = Currency.Usd } },
        { "exchange rate", r => r with { ExchangeRate = 1.5m } },
        { "service from", r => r with { Service = new ServicePeriod(new DateOnly(2026, 9, 2), new DateOnly(2026, 9, 30), new DateOnly(2026, 10, 1)) } },
        { "service due", r => r with { Service = new ServicePeriod(new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 30), new DateOnly(2026, 10, 2)) } },
        { "tribute amount", r => r with { Taxes = [new Tribute(2, 10_000, 3.5m, 351) { Description = "IIBB" }] } },
        { "tribute rate", r => r with { Taxes = [new Tribute(2, 10_000, 3.6m, 350) { Description = "IIBB" }] } },
        { "tribute description", r => r with { Taxes = [new Tribute(2, 10_000, 3.5m, 350) { Description = "other" }] } },
        { "concept", r => r with { Concept = Concept.ProductsAndServices } },
        { "due date", r => r with { DueDate = new DateOnly(2026, 10, 1) } },
        { "paid in foreign currency", r => r with { PaidInForeignCurrency = true } },
        { "optional field value", r => r with { OptionalFields = [new WsfeOptionalField("2101", "other")] } },
        { "buyer percentage", r => r with { Buyers = [new WsfeBuyer(80, 30717329654, 49m)] } },
        { "activity", r => r with { Activities = [new WsfeActivity(620101)] } },
        { "fce cbu", r => r with { Fce = new FceOptions { Cbu = "1234567890123456789012" } } },
        { "fce transfer", r => r with { Fce = new FceOptions { Transfer = FceTransfer.Sca } } },
    };

    [Theory]
    [MemberData(nameof(Mutations))]
    public void Compute_ChangesWhenAnyFieldChanges(string _, Func<IssueRequest, IssueRequest> mutate)
    {
        Hash(mutate(Base())).Should().NotBe(Hash(Base()));
    }

    [Fact]
    public void Compute_CoversEveryPublicPropertyOfTheRequest()
    {
        var covered = Mutations.Count();
        var properties = typeof(IssueRequest).GetProperties().Where(p => p.DeclaringType == typeof(IssueRequest) && p.Name != "EqualityContract").Count();

        covered.Should().BeGreaterThanOrEqualTo(properties);
    }

    [Fact]
    public void Compute_ChangesWithOperationRepresentedTaxIdAndNumber()
    {
        var request = Base();
        var hashes = new[]
        {
            Hash(request),
            Hash(request, StoreOperation.CreditNote),
            Hash(request, StoreOperation.DebitNote),
            Hash(request, represented: "30500010912"),
            Hash(request, represented: "30500010913"),
            Hash(request, number: 77),
            Hash(request, number: 78),
        };

        hashes.Distinct().Should().HaveCount(hashes.Length);
    }

    [Fact]
    public void Compute_DecimalScaleIsNotSignificant()
    {
        Hash(Base() with { ExchangeRate = 1m }).Should().Be(Hash(Base() with { ExchangeRate = 1.000000m }));
        Hash(Base() with { Taxes = [new Tribute(2, 10_000, 3.5m, 350)] }).Should().Be(Hash(Base() with { Taxes = [new Tribute(2, 10_000, 3.50m, 350)] }));
    }

    [Fact]
    public void Compute_ASuppliedNumberDiffersFromNoNumber()
    {
        Hash(Base(), number: 0).Should().NotBe(Hash(Base()));
    }
}
