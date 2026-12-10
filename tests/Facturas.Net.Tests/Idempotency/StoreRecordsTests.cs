using System.Text.Json.Nodes;
using AwesomeAssertions;
using Facturas.Net.Internal;

namespace Facturas.Net.Tests.Idempotency;

public class StoreRecordsTests
{
    private const string AttemptMessage = "Invalid ARCA reservation record; preserve it for reconciliation.";
    private const string SequenceMessage = "Invalid ARCA sequence record; delete the sequence key to resume.";
    private const string SettledMessage = "Invalid ARCA settled record; preserve it for reconciliation.";

    private static readonly DateTimeOffset _now = new(2026, 9, 4, 12, 30, 0, TimeSpan.Zero);

    private static WsfeVoucher Sent(long number = 77) => new()
    {
        SalesPoint = 1,
        VoucherType = 6,
        Concept = 2,
        DocumentType = 80,
        DocumentNumber = 30717329654,
        VoucherNumber = number,
        VoucherDate = new DateOnly(2026, 9, 4),
        TotalAmount = 12_450,
        NonTaxableAmount = 0,
        NetAmount = 10_000,
        ExemptAmount = 0,
        TaxAmount = 350,
        VatAmount = 2_100,
        CurrencyId = "PES",
        ReceiverVatConditionId = 5,
        ExchangeRate = 1m,
        ServiceStartDate = new DateOnly(2026, 9, 1),
        ServiceEndDate = new DateOnly(2026, 9, 30),
        PaymentDueDate = new DateOnly(2026, 10, 1),
        VatRates = [new WsfeVatRate(5, 10_000, 2_100)],
        Taxes = [new WsfeTax(2, "IIBB", 10_000, 3.5m, 350)],
        OptionalFields = [new WsfeOptionalField("2101", "0170099220000000000000")],
    };

    private static AttemptRecord Attempt() => new()
    {
        V = StoreRecords.CurrentVersion,
        Operation = StoreOperation.Issue,
        RepresentedTaxId = "30500010912",
        SalesPoint = 1,
        VoucherType = 6,
        Number = 77,
        InputHash = "abc123",
        Sent = Sent(),
        CreatedAt = _now,
    };

    [Fact]
    public void Attempt_RoundTripsEveryField()
    {
        var record = Attempt() with { RejectedAt = _now.AddMinutes(1) };

        var read = StoreRecords.ReadAttempt(StoreRecords.Serialize(record));

        read.Should().BeEquivalentTo(record);
    }

    [Fact]
    public void Attempt_WithoutRepresentedTaxIdOrRejection_RoundTrips()
    {
        var record = Attempt() with { RepresentedTaxId = null };

        var read = StoreRecords.ReadAttempt(StoreRecords.Serialize(record));

        read.RepresentedTaxId.Should().BeNull();
        read.RejectedAt.Should().BeNull();
        read.Sent.Should().BeEquivalentTo(record.Sent);
    }

    [Fact]
    public void Attempt_WithTributeWithoutDescription_RoundTrips()
    {
        var record = Attempt() with { Sent = Sent() with { Taxes = [new WsfeTax(2, null, 10_000, 3.5m, 350)] } };

        var read = StoreRecords.ReadAttempt(StoreRecords.Serialize(record));

        read.Sent.Taxes.Should().BeEquivalentTo(record.Sent.Taxes);
    }

    [Fact]
    public void Sequence_RoundTripsAndKeepsOptionalFields()
    {
        var open = new SequenceRecord { V = StoreRecords.CurrentVersion, Key = "inv-1", Number = 12, ClaimedAt = _now };
        var resolved = open with { IssuerTaxId = "20123456786", ResolvedAt = _now.AddSeconds(2) };

        StoreRecords.ReadSequence(StoreRecords.Serialize(open)).Should().BeEquivalentTo(open);
        StoreRecords.ReadSequence(StoreRecords.Serialize(resolved)).Should().BeEquivalentTo(resolved);
    }

    [Fact]
    public void Settled_ConflictAndSuperseded_RoundTrip()
    {
        var conflict = new SettledRecord
        {
            V = StoreRecords.CurrentVersion,
            Kind = SettledKind.Conflict,
            Number = 77,
            Found = new VoucherSummary(77) { SalesPoint = 1, Date = new DateOnly(2026, 9, 4), TotalAmount = 12_450, Result = WsfeResult.Approved, VatRates = [new WsfeVatRate(5, 10_000, 2_100)] },
            SettledAt = _now,
        };
        var superseded = new SettledRecord
        {
            V = StoreRecords.CurrentVersion,
            Kind = SettledKind.Superseded,
            Number = 77,
            By = "inv-2",
            ByTaxId = "20123456786",
            SettledAt = _now,
        };

        StoreRecords.ReadSettled(StoreRecords.Serialize(conflict)).Should().BeEquivalentTo(conflict);
        StoreRecords.ReadSettled(StoreRecords.Serialize(superseded)).Should().BeEquivalentTo(superseded);
    }

    [Fact]
    public void Serialization_NeverContainsSecretsOrTheFingerprintedRequest()
    {
        var json = StoreRecords.Serialize(Attempt());

        json.Should().NotContainEquivalentOf("token").And.NotContainEquivalentOf("sign\"");
    }

    public static TheoryData<string, Action<JsonObject>> CorruptAttempts => new()
    {
        { "unsupported version", o => o["v"] = 2 },
        { "missing version", o => o.Remove("v") },
        { "unknown operation", o => o["operation"] = "Refund" },
        { "numeric operation outside the enum", o => o["operation"] = 99 },
        { "combined operation", o => o["operation"] = "Issue, CreditNote" },
        { "missing inputHash", o => o.Remove("inputHash") },
        { "null inputHash", o => o["inputHash"] = null },
        { "missing sent", o => o.Remove("sent") },
        { "number zero", o => o["number"] = 0 },
        { "number above the limit", o => o["number"] = 100_000_000 },
        { "number as text", o => o["number"] = "seven" },
        { "salesPoint differs from sent", o => o["salesPoint"] = 2 },
        { "voucherType differs from sent", o => o["voucherType"] = 1 },
        { "sent number differs from the reserved number", o => o["number"] = 78 },
        { "rejectedAt not a date", o => o["rejectedAt"] = "yesterday" },
        { "createdAt missing", o => o.Remove("createdAt") },
        { "sent fails WSFE validation", o => o["sent"]!["totalAmount"] = 5 },
    };

    [Theory]
    [MemberData(nameof(CorruptAttempts))]
    public void ReadAttempt_CorruptRecord_ThrowsConfigurationErrorWithTheOriginalMessage(string _, Action<JsonObject> corrupt)
    {
        var json = JsonNode.Parse(StoreRecords.Serialize(Attempt()))!.AsObject();
        corrupt(json);

        var act = () => StoreRecords.ReadAttempt(json.ToJsonString());

        act.Should().Throw<ArcaConfigurationException>().WithMessage(AttemptMessage);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    public void ReadAttempt_NotAnObjectOfTheRightShape_Throws(string json)
    {
        var act = () => StoreRecords.ReadAttempt(json);

        act.Should().Throw<ArcaConfigurationException>().WithMessage(AttemptMessage);
    }

    public static TheoryData<string, Action<JsonObject>> CorruptSequences => new()
    {
        { "wrong version", o => o["v"] = 2 },
        { "key missing", o => o.Remove("key") },
        { "key not a string", o => o["key"] = 4 },
        { "issuerTaxId not a string", o => o["issuerTaxId"] = 20123456786 },
        { "number not an integer", o => o["number"] = 1.5 },
        { "number missing", o => o.Remove("number") },
        { "claimedAt missing", o => o.Remove("claimedAt") },
    };

    [Theory]
    [MemberData(nameof(CorruptSequences))]
    public void ReadSequence_CorruptRecord_ThrowsWithTheOriginalMessage(string _, Action<JsonObject> corrupt)
    {
        var json = JsonNode.Parse(StoreRecords.Serialize(new SequenceRecord { V = StoreRecords.CurrentVersion, Key = "k", IssuerTaxId = "20123456786", Number = 3, ClaimedAt = _now }))!.AsObject();
        corrupt(json);

        var act = () => StoreRecords.ReadSequence(json.ToJsonString());

        act.Should().Throw<ArcaConfigurationException>().WithMessage(SequenceMessage);
    }

    public static TheoryData<string, Action<JsonObject>> CorruptSettled => new()
    {
        { "wrong version", o => o["v"] = 7 },
        { "unknown future kind", o => o["kind"] = "Voided" },
        { "number not an integer", o => o["number"] = "x" },
        { "settledAt missing", o => o.Remove("settledAt") },
    };

    [Theory]
    [MemberData(nameof(CorruptSettled))]
    public void ReadSettled_CorruptRecord_ThrowsWithTheOriginalMessage(string _, Action<JsonObject> corrupt)
    {
        var json = JsonNode.Parse(StoreRecords.Serialize(new SettledRecord { V = StoreRecords.CurrentVersion, Kind = SettledKind.Superseded, Number = 3, By = "k2", SettledAt = _now }))!.AsObject();
        corrupt(json);

        var act = () => StoreRecords.ReadSettled(json.ToJsonString());

        act.Should().Throw<ArcaConfigurationException>().WithMessage(SettledMessage);
    }

    [Fact]
    public void ReadSettled_KindWithoutItsPayload_Throws()
    {
        var conflictWithoutFound = new SettledRecord { V = StoreRecords.CurrentVersion, Kind = SettledKind.Conflict, Number = 3, SettledAt = _now };
        var supersededWithoutBy = new SettledRecord { V = StoreRecords.CurrentVersion, Kind = SettledKind.Superseded, Number = 3, SettledAt = _now };

        FluentActions.Invoking(() => StoreRecords.ReadSettled(StoreRecords.Serialize(conflictWithoutFound))).Should().Throw<ArcaConfigurationException>().WithMessage(SettledMessage);
        FluentActions.Invoking(() => StoreRecords.ReadSettled(StoreRecords.Serialize(supersededWithoutBy))).Should().Throw<ArcaConfigurationException>().WithMessage(SettledMessage);
    }

    [Fact]
    public void CorruptRecords_KeepTheCauseButNeverTheRawJsonInTheMessage()
    {
        var act = () => StoreRecords.ReadAttempt("{\"secret\":\"do-not-leak\"");

        var failure = act.Should().Throw<ArcaConfigurationException>().Which;
        failure.InnerException.Should().NotBeNull();
        failure.Message.Should().NotContain("do-not-leak");
    }
}
