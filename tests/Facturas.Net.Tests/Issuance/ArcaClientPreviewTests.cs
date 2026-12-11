using System.Globalization;
using System.Text.Json;
using AwesomeAssertions;
using Facturas.Net.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace Facturas.Net.Tests.Issuance;

public class ArcaClientPreviewTests : IDisposable
{
    private static readonly TestCertificate _certificate = new();
    private readonly FakeHttpHandler _handler = new((_, _) => throw new InvalidOperationException("Preview must not perform I/O."));
    private readonly FakeHttpClientFactory _http;

    public ArcaClientPreviewTests() => _http = new FakeHttpClientFactory(_handler);

    public static TheoryData<string> InvoiceFixtures => new()
    {
        "factura-a-responsable-inscripto",
        "factura-b-consumidor-final",
        "factura-c-monotributo",
        "factura-importes-revisados-tributo",
        "factura-moneda-extranjera-servicios",
        "factura-tributos-multiples-alicuotas",
    };

    public void Dispose()
    {
        _http.Dispose();
        _handler.Dispose();
        GC.SuppressFinalize(this);
    }

    [Theory]
    [MemberData(nameof(InvoiceFixtures))]
    public void Preview_MatchesTheGoldenFixture(string name)
    {
        using var input = JsonDocument.Parse(Fixtures.Read($"Issue/{name}.input.json"));
        using var expected = JsonDocument.Parse(Fixtures.Read($"Issue/{name}.expected.json"));

        var preview = Client().Preview(FixtureMapper.ToRequest(input.RootElement));

        FixtureMapper.AssertMatches(preview, expected.RootElement);
    }

    [Fact]
    public void Preview_MixedConceptWithPaymentInForeignCurrency_MatchesTheFixtureDescription()
    {
        // No existe .input.json: la entrada está descripta en el campo "input" del expected.
        using var expected = JsonDocument.Parse(Fixtures.Read("Issue/factura-mixta-pago-moneda-extranjera.expected.json"));
        var request = new IssueRequest
        {
            Issuer = IssuerCondition.RegisteredTaxpayer,
            SalesPoint = 1,
            To = Receiver.Registered(RegisteredCondition.RegisteredTaxpayer, 20_123_456_789),
            Items = [LineItem.NetWithVat(10_000, VatRate.TwentyOne)],
            Date = new DateOnly(2026, 9, 6),
            Currency = Currency.Usd,
            ExchangeRate = 1200.125m,
            PaidInForeignCurrency = true,
            Concept = Concept.ProductsAndServices,
            Service = new ServicePeriod(new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 6), new DateOnly(2026, 9, 30)),
        };

        var preview = Client().Preview(request);

        FixtureMapper.AssertMatches(preview, expected.RootElement);
        preview.Request.SameCurrencyForeignCancellation.Should().BeTrue();
    }

    [Fact]
    public void Preview_ReturnsTheRequestWithoutNumberAndNeverTouchesTheNetwork()
    {
        var preview = Client().Preview(Basic());

        preview.Should().Match<IssuePreview>(p => p.VoucherClass == VoucherClass.B && p.VoucherType == VoucherType.InvoiceB && p.Date == new DateOnly(2026, 9, 4));
        preview.Request.VoucherNumber.Should().Be(0);
        preview.Header.ServiceStartDate.Should().BeNull();
        preview.Header.PaymentDueDate.Should().BeNull();
        _handler.Requests.Should().BeEmpty();
    }

    [Fact]
    public void Preview_FailuresAlsoDoNoIo()
    {
        FluentActions.Invoking(() => Client().Preview(Basic() with { SalesPoint = 0 })).Should().Throw<ArcaValidationException>();

        _handler.Requests.Should().BeEmpty();
    }

    [Fact]
    public void Preview_WithoutDate_UsesTodayInBuenosAires()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 9, 4, 23, 30, 0, TimeSpan.Zero));

        var preview = Client(clock).Preview(Basic() with { Date = null });

        (preview.Date, preview.Request.VoucherDate).Should().Be((new DateOnly(2026, 9, 4), new DateOnly(2026, 9, 4)));
    }

    [Fact]
    public void Preview_RejectsANullRequest() =>
        FluentActions.Invoking(() => Client().Preview(null!)).Should().Throw<ArgumentNullException>();

    public static TheoryData<string, string, string?> FailureCases => new()
    {
        { "negative net", ArcaValidationCodes.InvalidAmount, null },
        { "sales point 0", ArcaValidationCodes.InvalidValue, "salesPoint" },
        { "no items", ArcaValidationCodes.InvalidValue, "items" },
        { "date before window", ArcaValidationCodes.DateOutsideWindow, "date" },
        { "usd without rate", ArcaValidationCodes.MissingField, "exchangeRate" },
        { "total mismatch", ArcaValidationCodes.AmountMismatch, null },
        { "plain item for class B", ArcaValidationCodes.InvalidValue, "items" },
        { "gross item for monotributo", ArcaValidationCodes.InvalidValue, "items" },
        { "final consumer threshold", ArcaValidationCodes.MissingField, "to" },
        { "due date before date", ArcaValidationCodes.InvalidValue, "service.dueDate" },
    };

    [Theory]
    [MemberData(nameof(FailureCases))]
    public void Preview_ThrowsTheOriginalErrors(string scenario, string code, string? field)
    {
        var request = scenario switch
        {
            "negative net" => Basic() with { Items = [LineItem.NetWithVat(-1, VatRate.TwentyOne)] },
            "sales point 0" => Basic() with { SalesPoint = 0 },
            "no items" => Basic() with { Items = [] },
            "date before window" => Basic() with { Date = new DateOnly(2026, 8, 30) },
            "usd without rate" => Basic() with { Currency = Currency.Usd },
            "total mismatch" => Basic() with { Total = 12_103 },
            "plain item for class B" => Basic() with { Items = [LineItem.Plain(100)] },
            "gross item for monotributo" => Basic() with { Issuer = IssuerCondition.Monotributo, Items = [LineItem.GrossWithVat(100, VatRate.TwentyOne)] },
            "final consumer threshold" => Basic() with { Items = [LineItem.GrossWithVat(1_000_000_000, VatRate.TwentyOne)] },
            _ => Basic() with { Service = new ServicePeriod(new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 30), new DateOnly(2026, 9, 3)) },
        };

        var error = FluentActions.Invoking(() => Client().Preview(request)).Should().Throw<ArcaValidationException>().Which;

        error.Code.Should().Be(code);
        if (field is not null)
        {
            error.Field.Should().Be(field);
        }

        _handler.Requests.Should().BeEmpty();
    }

    [Fact]
    public void Constructor_ValidatesOptionsAndExposesWsfe()
    {
        var client = Client();

        client.Wsfe.Should().NotBeNull();
        FluentActions.Invoking(() => new ArcaClient(_http, new ArcaOptions())).Should().Throw<ArcaConfigurationException>();
        FluentActions.Invoking(() => new ArcaClient(null!, Options())).Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void GetDateWindow_UsesTheInjectedClock()
    {
        var window = Client().GetDateWindow(Concept.Products);

        window.Should().Be(new VoucherDateWindow(new DateOnly(2026, 8, 31), new DateOnly(2026, 9, 10)));
    }

    private static IssueRequest Basic() => WsfeDerivationTests.Base();

    private static ArcaOptions Options() => new()
    {
        TaxId = "20123456789",
        Environment = ArcaEnvironment.Test,
        CertificatePem = _certificate.CertificatePem,
        PrivateKeyPem = _certificate.PrivateKeyPem,
    };

    private ArcaClient Client(TimeProvider? clock = null) =>
        new(_http, Options(), clock ?? new FakeTimeProvider(new DateTimeOffset(2026, 9, 5, 15, 0, 0, TimeSpan.Zero)));
}

/// <summary>Convierte los <c>*.input.json</c> del SDK original (<c>IssueInput</c>) en un <see cref="IssueRequest"/> y compara contra los <c>*.expected.json</c>.</summary>
internal static class FixtureMapper
{
    public static IssueRequest ToRequest(JsonElement input)
    {
        var issuer = input.GetProperty("issuer").GetString() switch
        {
            "responsable_inscripto" => IssuerCondition.RegisteredTaxpayer,
            "monotributo" => IssuerCondition.Monotributo,
            "exento" => IssuerCondition.Exempt,
            _ => IssuerCondition.NotSubjectToVat,
        };
        var request = new IssueRequest
        {
            Issuer = issuer,
            SalesPoint = input.GetProperty("salesPoint").GetInt32(),
            To = ToReceiver(input.GetProperty("to")),
            Date = input.TryGetProperty("date", out var date) ? ParseDate(date.GetString()!) : null,
        };
        if (input.TryGetProperty("items", out var items))
        {
            request = request with { Items = [.. items.EnumerateArray().Select(ToItem)] };
        }

        if (input.TryGetProperty("amounts", out var amounts))
        {
            request = request with { Amounts = ToAmounts(amounts) };
        }

        if (input.TryGetProperty("taxes", out var taxes))
        {
            request = request with { Taxes = [.. taxes.EnumerateArray().Select(ToTribute)] };
        }

        if (input.TryGetProperty("total", out var total))
        {
            request = request with { Total = total.GetInt64() };
        }

        if (input.TryGetProperty("currency", out var currency))
        {
            request = request with
            {
                Currency = currency.GetString() == "USD" ? Currency.Usd : Currency.Ars,
                ExchangeRate = decimal.Parse(input.GetProperty("exchangeRate").GetString()!, CultureInfo.InvariantCulture),
            };
        }

        if (input.TryGetProperty("service", out var service))
        {
            request = request with
            {
                Service = new ServicePeriod(
                    ParseDate(service.GetProperty("from").GetString()!),
                    ParseDate(service.GetProperty("to").GetString()!),
                    ParseDate(service.GetProperty("dueDate").GetString()!)),
            };
        }

        return request;
    }

    public static void AssertMatches(IssuePreview preview, JsonElement expected)
    {
        if (expected.TryGetProperty("voucher", out var voucher))
        {
            expected = voucher;
        }

        foreach (var property in expected.EnumerateObject())
        {
            var value = property.Value;
            switch (property.Name)
            {
                case "voucherClass":
                    preview.VoucherClass.Should().Be(Enum.Parse<VoucherClass>(value.GetString()!));
                    break;
                case "voucherType":
                    ((int)preview.VoucherType).Should().Be(value.GetInt32());
                    break;
                case "receiverVatConditionId":
                    preview.Header.ReceiverVatConditionId.Should().Be(value.GetInt32());
                    break;
                case "documentType":
                    preview.Header.DocumentType.Should().Be(value.GetInt32());
                    break;
                case "documentNumber":
                    preview.Header.DocumentNumber.Should().Be(value.GetInt64());
                    break;
                case "date":
                    preview.Date.Should().Be(ParseDate(value.GetString()!));
                    break;
                case "header":
                    AssertHeader(preview.Header, value);
                    break;
                case "amounts":
                    (preview.Amounts.ComputedTotal, preview.Amounts.SentTotal, preview.Amounts.VatAdjustment).Should().Be(
                        (value.GetProperty("computedTotal").GetInt64(), value.GetProperty("sentTotal").GetInt64(), value.GetProperty("vatAdjustment").GetInt64()));
                    break;
                case "totals":
                    AssertTotals(preview.Request, value);
                    break;
                case "request":
                    AssertRequest(preview.Request, value);
                    break;
                default:
                    break;
            }
        }
    }

    private static void AssertHeader(FiscalHeader header, JsonElement expected)
    {
        (header.Concept, header.DocumentType, header.DocumentNumber, header.ReceiverVatConditionId, header.CurrencyId).Should().Be((
            (Concept)expected.GetProperty("concept").GetInt32(),
            expected.GetProperty("documentType").GetInt32(),
            long.Parse(expected.GetProperty("documentNumber").GetString()!, CultureInfo.InvariantCulture),
            expected.GetProperty("receiverVatConditionId").GetInt32(),
            expected.GetProperty("currencyId").GetString()!));
        header.ExchangeRate.Should().Be(decimal.Parse(expected.GetProperty("exchangeRate").GetString()!, CultureInfo.InvariantCulture));
        header.ServiceStartDate.Should().Be(OptionalDate(expected, "serviceStartDate"));
        header.ServiceEndDate.Should().Be(OptionalDate(expected, "serviceEndDate"));
        header.PaymentDueDate.Should().Be(OptionalDate(expected, "paymentDueDate"));
    }

    private static void AssertTotals(WsfeVoucher request, JsonElement totals)
    {
        long Cents(string name) => totals.GetProperty(name).GetInt64();
        request.TotalAmount.Should().Be(Cents("total"));
        request.NetAmount.Should().Be(Cents("netTaxed"));
        request.VatAmount.Should().Be(Cents("vat"));
        if (totals.TryGetProperty("untaxed", out var untaxed))
        {
            request.NonTaxableAmount.Should().Be(untaxed.GetInt64());
        }

        if (totals.TryGetProperty("exempt", out var exempt))
        {
            request.ExemptAmount.Should().Be(exempt.GetInt64());
        }

        if (totals.TryGetProperty("otherTaxes", out var otherTaxes))
        {
            request.TaxAmount.Should().Be(otherTaxes.GetInt64());
        }

        var rates = totals.GetProperty("vatRates").EnumerateArray()
            .Select(r => new WsfeVatRate(r.GetProperty("id").GetInt32(), r.GetProperty("base").GetInt64(), r.GetProperty("amount").GetInt64()));
        (request.VatRates ?? []).Should().Equal(rates);
        if (totals.TryGetProperty("taxes", out var taxes))
        {
            var expectedTaxes = taxes.EnumerateArray().Select(t => new WsfeTax(
                t.GetProperty("id").GetInt32(),
                t.GetProperty("description").GetString(),
                t.GetProperty("base").GetInt64(),
                t.GetProperty("rate").GetDecimal(),
                t.GetProperty("amount").GetInt64()));
            (request.Taxes ?? []).Should().Equal(expectedTaxes);
        }
    }

    // El original expresa el request en unidades mayores (decimal); el SDK lo guarda en centavos.
    private static void AssertRequest(WsfeVoucher request, JsonElement expected)
    {
        long Cents(string name) => (long)(expected.GetProperty(name).GetDecimal() * 100m);
        foreach (var property in expected.EnumerateObject())
        {
            switch (property.Name)
            {
                case "netAmount":
                    request.NetAmount.Should().Be(Cents(property.Name));
                    break;
                case "vatAmount":
                    request.VatAmount.Should().Be(Cents(property.Name));
                    break;
                case "taxAmount":
                    request.TaxAmount.Should().Be(Cents(property.Name));
                    break;
                case "totalAmount":
                    request.TotalAmount.Should().Be(Cents(property.Name));
                    break;
                case "taxes":
                    (request.Taxes ?? []).Should().Equal(property.Value.EnumerateArray().Select(t => new WsfeTax(
                        t.GetProperty("id").GetInt32(),
                        null,
                        (long)(t.GetProperty("baseAmount").GetDecimal() * 100m),
                        t.GetProperty("rate").GetDecimal(),
                        (long)(t.GetProperty("amount").GetDecimal() * 100m))), (a, b) => a.Id == b.Id && a.BaseAmount == b.BaseAmount && a.Rate == b.Rate && a.Amount == b.Amount);
                    break;
                case "concept":
                    request.Concept.Should().Be(property.Value.GetInt32());
                    break;
                case "currencyId":
                    request.CurrencyId.Should().Be(property.Value.GetString());
                    break;
                case "exchangeRate":
                    request.ExchangeRate.Should().Be(decimal.Parse(property.Value.GetString()!, CultureInfo.InvariantCulture));
                    break;
                case "serviceStartDate":
                    request.ServiceStartDate.Should().Be(ParseDate(property.Value.GetString()!));
                    break;
                default:
                    break;
            }
        }
    }

    private static DateOnly? OptionalDate(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) ? ParseDate(value.GetString()!) : null;

    private static Receiver ToReceiver(JsonElement to)
    {
        var condition = to.GetProperty("condition").GetString();
        long? cuit = to.TryGetProperty("cuit", out var c) ? long.Parse(c.GetString()!, CultureInfo.InvariantCulture) : null;
        long? dni = to.TryGetProperty("dni", out var d) ? d.GetInt64() : null;
        if (condition == "consumidor_final")
        {
            return cuit is { } number ? Receiver.FinalConsumerWithCuit(number) : dni is { } id ? Receiver.FinalConsumerWithDni(id) : Receiver.FinalConsumer();
        }

        var registered = condition switch
        {
            "responsable_inscripto" => RegisteredCondition.RegisteredTaxpayer,
            "monotributo" => RegisteredCondition.Monotributo,
            "exento" => RegisteredCondition.Exempt,
            _ => RegisteredCondition.NotSubjectToVat,
        };
        return Receiver.Registered(registered, cuit!.Value);
    }

    private static LineItem ToItem(JsonElement item)
    {
        if (item.TryGetProperty("amount", out var amount))
        {
            return LineItem.Plain(amount.GetInt64());
        }

        var vat = item.GetProperty("vat");
        var rate = vat.ValueKind == JsonValueKind.String
            ? VatRate.Exempt
            : vat.GetDecimal() switch
            {
                0m => VatRate.Zero,
                2.5m => VatRate.TwoAndHalf,
                5m => VatRate.Five,
                10.5m => VatRate.TenAndHalf,
                21m => VatRate.TwentyOne,
                _ => VatRate.TwentySeven,
            };
        return item.TryGetProperty("net", out var net) ? LineItem.NetWithVat(net.GetInt64(), rate) : LineItem.GrossWithVat(item.GetProperty("gross").GetInt64(), rate);
    }

    private static VoucherAmounts ToAmounts(JsonElement amounts) => new()
    {
        Net = amounts.GetProperty("net").GetInt64(),
        Vat = amounts.GetProperty("vat").GetInt64(),
        VatRates = [.. amounts.GetProperty("vatRates").EnumerateArray()
            .Select(r => new VoucherVatRate(r.GetProperty("id").GetInt32(), r.GetProperty("base").GetInt64(), r.GetProperty("amount").GetInt64()))],
    };

    private static Tribute ToTribute(JsonElement tax) =>
        new(tax.GetProperty("id").GetInt32(), tax.GetProperty("base").GetInt64(), tax.GetProperty("rate").GetDecimal(), tax.GetProperty("amount").GetInt64())
        {
            Description = tax.TryGetProperty("description", out var d) ? d.GetString() : null,
        };

    private static DateOnly ParseDate(string text) =>
        DateOnly.ParseExact(text, text.Contains('-', StringComparison.Ordinal) ? "yyyy-MM-dd" : "yyyyMMdd", CultureInfo.InvariantCulture);
}
