using System.Globalization;
using AwesomeAssertions;
using Facturas.Net.Internal;
using Facturas.Net.Tests.Support;

namespace Facturas.Net.Tests.Export;

/// <summary>Los registros del store de exportación (reserva v2 y marcador de id) y la huella de idempotencia de <see cref="ExportIssueRequest"/>.</summary>
public class ExportStoreRecordsTests
{
    private const string Message = "Invalid ARCA reservation record; preserve it for reconciliation.";

    private static readonly DateTimeOffset _now = new(2026, 10, 2, 15, 0, 0, TimeSpan.Zero);

    private static ExportAttemptRecord Record(WsfexVoucher? sent = null, long requestId = 41, long number = 3) => new()
    {
        V = StoreRecords.ExportVersion,
        Operation = StoreOperation.Issue,
        Service = StoreRecords.ExportService,
        RepresentedTaxId = "20304050607",
        SalesPoint = (sent ?? WsfexVouchers.GoodsInvoice()).SalesPoint,
        VoucherType = (sent ?? WsfexVouchers.GoodsInvoice()).VoucherType,
        Number = number,
        RequestId = requestId,
        InputHash = new string('a', 64),
        Sent = sent ?? WsfexVouchers.GoodsInvoice(),
        CreatedAt = _now,
    };

    [Fact]
    public void AnAttemptRecord_RoundTripsEveryVoucherShape()
    {
        foreach (var sent in new[] { WsfexVouchers.GoodsInvoice(), WsfexVouchers.ServicesInvoice(), WsfexVouchers.FullDebitNote(), WsfexVouchers.CreditNote() })
        {
            var record = Record(sent);

            var read = StoreRecords.ReadExportAttempt(StoreRecords.Serialize(record), Message);

            read.Should().BeEquivalentTo(record);
        }
    }

    [Fact]
    public void AnAttemptRecord_IsVersion2WithTheWsfexService()
    {
        var json = StoreRecords.Serialize(Record());

        json.Should().Contain("\"v\":2").And.Contain("\"service\":\"wsfex\"").And.Contain("\"requestId\":41").And.Contain("\"number\":3");
    }

    [Theory]
    [InlineData("{\"v\":2,\"service\":\"wsfex\"}")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("null")]
    public void ACorruptRecord_IsAConfigurationError(string json) =>
        ((Action)(() => StoreRecords.ReadExportAttempt(json, Message))).Should().Throw<ArcaConfigurationException>().WithMessage(Message);

    [Fact]
    public void ARecordOfAnotherService_IsAnIdempotencyMismatch_WithTheCallersMessage()
    {
        var domestic = "{\"v\":1,\"service\":\"wsmtxca\"}";
        var untagged = "{\"v\":1}";

        var tagged = ((Action)(() => StoreRecords.ReadExportAttempt(domestic, "use RecoverAsync"))).Should().Throw<ArcaValidationException>().Which;
        var plain = ((Action)(() => StoreRecords.ReadExportAttempt(untagged, "use RecoverAsync"))).Should().Throw<ArcaValidationException>().Which;

        tagged.Code.Should().Be(ArcaValidationCodes.IdempotencyMismatch);
        tagged.Message.Should().Be("use RecoverAsync");
        plain.Code.Should().Be(ArcaValidationCodes.IdempotencyMismatch);
    }

    [Fact]
    public void ARecordThatDisagreesWithItsVoucher_IsRejected()
    {
        var wrongPoint = Record() with { SalesPoint = 4 };
        var wrongVersion = Record() with { V = 1 };
        var wrongNumber = Record() with { Number = 0 };
        var wrongId = Record() with { RequestId = -1 };
        var wrongHash = Record() with { InputHash = string.Empty };
        var overMax = Record() with { RequestId = 1_000_000_000_000_000 };

        foreach (var record in new[] { wrongPoint, wrongVersion, wrongNumber, wrongId, wrongHash, overMax })
        {
            ((Action)(() => StoreRecords.ReadExportAttempt(StoreRecords.Serialize(record), Message))).Should().Throw<ArcaConfigurationException>();
        }

        var unknownOperation = StoreRecords.Serialize(Record()).Replace("\"Issue\"", "\"Bogus\"", StringComparison.Ordinal);
        ((Action)(() => StoreRecords.ReadExportAttempt(unknownOperation, Message))).Should().Throw<ArcaConfigurationException>();
    }

    [Fact]
    public void TheDomesticReader_RefusesAnExportRecord_BeforeParsingIt()
    {
        var json = StoreRecords.Serialize(Record());

        var error = ((Action)(() => StoreRecords.ReadAttempt(json))).Should().Throw<ArcaValidationException>().Which;

        error.Code.Should().Be(ArcaValidationCodes.IdempotencyMismatch);
        error.Message.Should().Be("The idempotency key was already used for an export voucher.");
    }

    [Fact]
    public void AMarker_RoundTrips_AndRejectsEveryOtherShape()
    {
        StoreRecords.ReadRequestIdMarker(null).Should().Be(0);
        StoreRecords.ReadRequestIdMarker(StoreRecords.SerializeMarker(77)).Should().Be(77);
        StoreRecords.SerializeMarker(77).Should().Be("{\"v\":1,\"id\":77}");

        foreach (var bad in new[] { string.Empty, "x", "{}", "{\"v\":1}", "{\"v\":2,\"id\":1}", "{\"v\":1,\"id\":-1}", "{\"v\":1,\"id\":\"3\"}", "[]" })
        {
            ((Action)(() => StoreRecords.ReadRequestIdMarker(bad))).Should().Throw<ArcaConfigurationException>().WithMessage("Invalid WSFEX request id marker; preserve it for reconciliation.");
        }
    }

    [Fact]
    public void TheStoreKeys_FollowTheReferencesFormat()
    {
        StoreKeys.WsfexLock(ArcaEnvironment.Test, "20123456786").Should().Be("arca:v1:lock:wsfex:test:20123456786");
        StoreKeys.WsfexRequestId(ArcaEnvironment.Production, "20123456786").Should().Be("arca:v1:wsfex:request-id:production:20123456786");
    }

    [Fact]
    public void TheFingerprint_IsStable_AndDependsOnTheInputTheOperationAndTheIssuer()
    {
        var request = WsfexFixture.Services();
        var hash = InputFingerprint.Compute(StoreOperation.Issue, request, null);

        hash.Should().MatchRegex("^[0-9a-f]{64}$");
        InputFingerprint.Compute(StoreOperation.Issue, WsfexFixture.Services(), null).Should().Be(hash);
        InputFingerprint.Compute(StoreOperation.Issue, WsfexFixture.Goods(), null).Should().NotBe(hash);
        InputFingerprint.Compute(StoreOperation.Issue, WsfexFixture.Other(), null).Should().NotBe(hash);
        InputFingerprint.Compute(StoreOperation.CreditNote, request, null).Should().NotBe(hash);
        InputFingerprint.Compute(StoreOperation.Issue, request, "20304050607").Should().NotBe(hash);
        InputFingerprint.Compute(StoreOperation.Issue, request with { Date = new DateOnly(2026, 10, 2) }, null).Should().NotBe(hash);
        InputFingerprint.Compute(StoreOperation.Issue, request with { Items = [.. request.Items, request.Items[0]] }, null).Should().NotBe(hash);
        InputFingerprint.Compute(StoreOperation.Issue, request with { Export = new ExportOfOther { PaymentDate = new DateOnly(2026, 10, 15) } }, null).Should().NotBe(hash);
        InputFingerprint.Compute(StoreOperation.Issue, request with { Export = new ExportOfServices { PaymentDate = new DateOnly(2026, 10, 16) } }, null).Should().NotBe(hash);
    }

    [Fact]
    public void TheFingerprint_SeesEveryField_OfTheScopesAndTheReceiver()
    {
        var goods = WsfexFixture.Goods();
        var baseline = InputFingerprint.Compute(StoreOperation.Issue, goods, null);
        var scope = (ExportOfGoods)goods.Export;
        var variants = new[]
        {
            goods with { Export = scope with { Incoterms = "CIF" } },
            goods with { Export = scope with { IncotermsDetail = "Puerto" } },
            goods with { Export = scope with { Permits = [new WsfexPermit("09052EC01006154G", 203)] } },
            goods with { To = goods.To with { CountryTaxId = "50000000016" } },
            goods with { To = goods.To with { Country = 204 } },
            goods with { PaidInForeignCurrency = true },
            goods with { Language = ExportLanguage.English },
            goods with { Observations = "x" },
            goods with { CommercialObservations = "x" },
            goods with { Total = 4000 },
            goods with { PaymentTerms = "Contado" },
            goods with { Currency = Currency.FromId("EUR") },
            goods with { ExchangeRate = 1450.75m },
            goods with { SalesPoint = 6 },
        };

        variants.Select(v => InputFingerprint.Compute(StoreOperation.Issue, v, null)).Should().OnlyHaveUniqueItems().And.NotContain(baseline);
    }

    [Fact]
    public void TheFingerprint_IgnoresDecimalSpelling_AndTheCulture()
    {
        var request = WsfexFixture.Services();
        var spelled = request with { ExchangeRate = 1450.500m, Items = [request.Items[0] with { UnitPrice = 750.00m, Quantity = 2.0m }] };
        var original = CultureInfo.CurrentCulture;
        try
        {
            var invariant = InputFingerprint.Compute(StoreOperation.Issue, request, null);
            CultureInfo.CurrentCulture = new CultureInfo("es-AR");

            InputFingerprint.Compute(StoreOperation.Issue, request, null).Should().Be(invariant);
            InputFingerprint.Compute(StoreOperation.Issue, spelled, null).Should().Be(invariant);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Fact]
    public void TheFingerprint_RefusesAnIncompleteRequestAsAValidationError()
    {
        var request = WsfexFixture.Services();

        ((Action)(() => InputFingerprint.Compute(StoreOperation.Issue, request with { Export = null! }, null))).Should().Throw<ArcaValidationException>();
        ((Action)(() => InputFingerprint.Compute(StoreOperation.Issue, request with { To = null! }, null))).Should().Throw<ArcaValidationException>();
        ((Action)(() => InputFingerprint.Compute(StoreOperation.Issue, request with { Items = null! }, null))).Should().Throw<ArcaValidationException>();
        ((Action)(() => InputFingerprint.Compute(StoreOperation.Issue, null!, null))).Should().Throw<ArgumentNullException>();
    }
}
