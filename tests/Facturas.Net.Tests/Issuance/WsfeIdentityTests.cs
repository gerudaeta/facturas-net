using AwesomeAssertions;
using Facturas.Net.Internal;

namespace Facturas.Net.Tests.Issuance;

public class WsfeIdentityTests
{
    private static WsfeVoucher Sent() => new()
    {
        SalesPoint = 1,
        VoucherType = 6,
        Concept = 2,
        DocumentType = 99,
        DocumentNumber = 0,
        VoucherNumber = 77,
        VoucherDate = new DateOnly(2026, 9, 4),
        TotalAmount = 23_149,
        NonTaxableAmount = 0,
        NetAmount = 20_000,
        ExemptAmount = 0,
        TaxAmount = 0,
        VatAmount = 3_149,
        CurrencyId = "PES",
        ReceiverVatConditionId = 5,
        ExchangeRate = 1m,
        ServiceStartDate = new DateOnly(2026, 9, 1),
        ServiceEndDate = new DateOnly(2026, 9, 30),
        PaymentDueDate = new DateOnly(2026, 10, 1),
        VatRates = [new WsfeVatRate(5, 10_000, 2_100), new WsfeVatRate(4, 10_000, 1_049)],
    };

    private static WsfeVoucherInfo Found() => new(
        VoucherNumber: 77,
        VoucherDate: new DateOnly(2026, 9, 4),
        SalesPoint: 1,
        VoucherType: 6,
        Concept: 2,
        DocumentType: 99,
        DocumentNumber: "0",
        ReceiverVatConditionId: 5,
        TotalAmount: 23_149,
        NonTaxableAmount: 0,
        NetAmount: 20_000,
        ExemptAmount: 0,
        TaxAmount: 0,
        VatAmount: 3_149,
        CurrencyId: "PES",
        ExchangeRate: 1m,
        Result: WsfeResult.Approved,
        Cae: "74123456789012",
        CaeExpiry: new DateOnly(2026, 9, 14),
        ServiceStartDate: new DateOnly(2026, 9, 1),
        ServiceEndDate: new DateOnly(2026, 9, 30),
        PaymentDueDate: new DateOnly(2026, 10, 1),
        VatRates: [new WsfeVatRate(5, 10_000, 2_100), new WsfeVatRate(4, 10_000, 1_049)],
        Taxes: null,
        AssociatedVouchers: null,
        AssociatedPeriod: null,
        SameCurrencyForeignCancellation: null,
        OptionalFields: null,
        Buyers: null,
        Activities: null);

    private static IdentityMatch Match(WsfeVoucher sent, WsfeVoucherInfo found, long number = 77) => WsfeIdentity.Match(sent, number, found);

    [Fact]
    public void Match_AuthorizedIdentityWithReorderedRatesAndNormalizedDocument_Matches()
    {
        var found = Found() with { DocumentNumber = "000", VatRates = [.. Found().VatRates!.Reverse()] };

        Match(Sent(), found).Should().Be(new IdentityMatch(IdentityVerdict.Match));
    }

    public static TheoryData<string, Func<WsfeVoucherInfo, WsfeVoucherInfo>, Func<WsfeVoucherInfo, WsfeVoucherInfo>, Func<WsfeVoucher, WsfeVoucher>> FieldCases => new()
    {
        { "voucherType", f => f with { VoucherType = 1 }, f => f with { VoucherType = null }, s => s with { VoucherType = 1 } },
        { "salesPoint", f => f with { SalesPoint = 2 }, f => f with { SalesPoint = null }, s => s with { SalesPoint = 2 } },
        { "date", f => f with { VoucherDate = new DateOnly(2026, 9, 5) }, f => f with { VoucherDate = null }, s => s with { VoucherDate = new DateOnly(2026, 9, 5) } },
        { "concept", f => f with { Concept = 1 }, f => f with { Concept = null }, s => s with { Concept = 1 } },
        { "documentType", f => f with { DocumentType = 80 }, f => f with { DocumentType = null }, s => s with { DocumentType = 80 } },
        { "documentNumber", f => f with { DocumentNumber = "1" }, f => f with { DocumentNumber = null }, s => s with { DocumentNumber = 1 } },
        { "receiverVatConditionId", f => f with { ReceiverVatConditionId = 1 }, f => f with { ReceiverVatConditionId = null }, s => s with { ReceiverVatConditionId = 1 } },
        { "currencyId", f => f with { CurrencyId = "DOL" }, f => f with { CurrencyId = null }, s => s with { CurrencyId = "DOL" } },
        { "exchangeRate", f => f with { ExchangeRate = 1.000_001m }, f => f with { ExchangeRate = null }, s => s with { ExchangeRate = 1.000_001m } },
        { "totalAmount", f => f with { TotalAmount = 23_150 }, f => f with { TotalAmount = null }, s => s with { TotalAmount = 23_150 } },
        { "netAmount", f => f with { NetAmount = 20_001 }, f => f with { NetAmount = null }, s => s with { NetAmount = 20_001 } },
        { "vatAmount", f => f with { VatAmount = 3_150 }, f => f with { VatAmount = null }, s => s with { VatAmount = 3_150 } },
        { "exemptAmount", f => f with { ExemptAmount = 1 }, f => f with { ExemptAmount = null }, s => s with { ExemptAmount = 1 } },
        { "nonTaxableAmount", f => f with { NonTaxableAmount = 1 }, f => f with { NonTaxableAmount = null }, s => s with { NonTaxableAmount = 1 } },
        { "taxAmount", f => f with { TaxAmount = 1 }, f => f with { TaxAmount = null }, s => s with { TaxAmount = 1 } },
        { "serviceStartDate", f => f with { ServiceStartDate = new DateOnly(2026, 9, 2) }, f => f with { ServiceStartDate = null }, s => s with { ServiceStartDate = new DateOnly(2026, 9, 2) } },
        { "serviceEndDate", f => f with { ServiceEndDate = new DateOnly(2026, 9, 29) }, f => f with { ServiceEndDate = null }, s => s with { ServiceEndDate = new DateOnly(2026, 9, 29) } },
        { "paymentDueDate", f => f with { PaymentDueDate = new DateOnly(2026, 10, 2) }, f => f with { PaymentDueDate = null }, s => s with { PaymentDueDate = new DateOnly(2026, 10, 2) } },
    };

    [Theory]
    [MemberData(nameof(FieldCases))]
    public void Match_DetectsConflictsAndMissingFields_InBothDirections(
        string field,
        Func<WsfeVoucherInfo, WsfeVoucherInfo> differs,
        Func<WsfeVoucherInfo, WsfeVoucherInfo> missing,
        Func<WsfeVoucher, WsfeVoucher> sentDiffers)
    {
        Match(Sent(), differs(Found())).Should().Match<IdentityMatch>(m => m.Verdict == IdentityVerdict.Conflict && m.Reason!.StartsWith(field, StringComparison.Ordinal));
        Match(Sent(), missing(Found())).Should().Match<IdentityMatch>(m => m.Verdict == IdentityVerdict.Incomplete);
        Match(sentDiffers(Sent()), Found()).Should().Match<IdentityMatch>(m => m.Verdict == IdentityVerdict.Conflict);
    }

    [Fact]
    public void Match_DifferentVoucherNumber_IsAConflict()
    {
        Match(Sent(), Found() with { VoucherNumber = 78 }).Should().Match<IdentityMatch>(m => m.Verdict == IdentityVerdict.Conflict && m.Reason!.StartsWith("number", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(100_000_000)]
    [InlineData(long.MaxValue)]
    public void Match_InvalidVoucherNumber_IsIncompleteEvidence(long number)
    {
        Match(Sent(), Found() with { VoucherNumber = number }).Should().Be(new IdentityMatch(IdentityVerdict.Incomplete, "Cannot verify number"));
        Match(Sent(), Found(), number).Should().Be(new IdentityMatch(IdentityVerdict.Incomplete, "Cannot verify number"));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(99_999_999)]
    public void Match_ValidVoucherNumberBoundaries_Match(long number)
    {
        Match(Sent() with { VoucherNumber = number }, Found() with { VoucherNumber = number }, number).Verdict.Should().Be(IdentityVerdict.Match);
    }

    [Fact]
    public void Match_PesoWithoutExplicitExchangeRate_ExpectsOne()
    {
        Match(Sent() with { ExchangeRate = null }, Found()).Verdict.Should().Be(IdentityVerdict.Match);
        Match(Sent() with { ExchangeRate = null }, Found() with { ExchangeRate = 2m }).Verdict.Should().Be(IdentityVerdict.Conflict);
    }

    [Fact]
    public void Match_ForeignCurrencyWithoutExplicitExchangeRate_IsIncomplete()
    {
        Match(Sent() with { CurrencyId = "DOL", ExchangeRate = null }, Found() with { CurrencyId = "DOL" }).Verdict.Should().Be(IdentityVerdict.Incomplete);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Match_OneCentVatMismatch_IsAConflictNamingTheField(bool baseAmount)
    {
        var rates = Found().VatRates!.ToList();
        rates[0] = baseAmount ? rates[0] with { BaseAmount = rates[0].BaseAmount + 1 } : rates[0] with { Amount = rates[0].Amount + 1 };

        var result = Match(Sent(), Found() with { VatRates = rates });

        result.Verdict.Should().Be(IdentityVerdict.Conflict);
        result.Reason.Should().Contain(baseAmount ? "baseAmount" : "amount");
    }

    [Fact]
    public void Match_VatRates_RequireCompleteDetailAndRejectMissingExtraAndDuplicateIds()
    {
        Match(Sent(), Found() with { VatRates = null }).Verdict.Should().Be(IdentityVerdict.Incomplete);
        IReadOnlyList<WsfeVatRate>[] shapes =
        [
            [],
            [new WsfeVatRate(5, 10_000, 2_100)],
            [new WsfeVatRate(5, 10_000, 2_100), new WsfeVatRate(5, 10_000, 1_049)],
            [new WsfeVatRate(5, 10_000, 2_100), new WsfeVatRate(9, 10_000, 1_049)],
        ];
        foreach (var vatRates in shapes)
        {
            Match(Sent(), Found() with { VatRates = vatRates }).Verdict.Should().Be(IdentityVerdict.Conflict);
        }
    }

    [Fact]
    public void Match_NoVatRatesSentAndNoneFound_Matches()
    {
        var sent = Sent() with { VatRates = null, VatAmount = 0, TotalAmount = 20_000, Concept = 1, VoucherType = 11, ServiceStartDate = null, ServiceEndDate = null, PaymentDueDate = null };
        var found = Found() with { VatRates = null, VatAmount = 0, TotalAmount = 20_000, Concept = 1, VoucherType = 11, ServiceStartDate = null, ServiceEndDate = null, PaymentDueDate = null };

        Match(sent, found).Verdict.Should().Be(IdentityVerdict.Match);
    }

    [Fact]
    public void Match_ProductsConceptChecksThePaymentDueDateOnlyWhenSent()
    {
        var sent = Sent() with { Concept = 1, ServiceStartDate = null, ServiceEndDate = null, PaymentDueDate = null };
        var found = Found() with { Concept = 1, ServiceStartDate = null, ServiceEndDate = null, PaymentDueDate = null };
        Match(sent, found).Verdict.Should().Be(IdentityVerdict.Match);

        Match(sent with { PaymentDueDate = new DateOnly(2026, 10, 1) }, found).Verdict.Should().Be(IdentityVerdict.Incomplete);
        Match(sent with { PaymentDueDate = new DateOnly(2026, 10, 1) }, found with { PaymentDueDate = new DateOnly(2026, 10, 2) }).Verdict.Should().Be(IdentityVerdict.Conflict);
    }

    public static TheoryData<string, Func<WsfeVoucherInfo, WsfeVoucherInfo>> IncompleteAuthorization => new()
    {
        { "cae missing", f => f with { Cae = null } },
        { "cae blank", f => f with { Cae = " " } },
        { "caeExpiry missing", f => f with { CaeExpiry = null } },
        { "result rejected", f => f with { Result = WsfeResult.Rejected } },
        { "result missing", f => f with { Result = null } },
        { "result unknown", f => f with { Result = WsfeResult.Unknown } },
    };

    [Theory]
    [MemberData(nameof(IncompleteAuthorization))]
    public void Match_WithoutExplicitAuthorization_IsIncomplete(string _, Func<WsfeVoucherInfo, WsfeVoucherInfo> mutate)
    {
        Match(Sent(), mutate(Found())).Verdict.Should().Be(IdentityVerdict.Incomplete);
    }

    [Fact]
    public void Match_ApprovedWithObservations_Matches()
    {
        Match(Sent(), Found() with { Result = WsfeResult.ApprovedWithObservations }).Verdict.Should().Be(IdentityVerdict.Match);
    }

    [Fact]
    public void Match_UnsupportedConcept_IsIncomplete()
    {
        Match(Sent() with { Concept = 9 }, Found() with { Concept = 9 }).Should().Be(new IdentityMatch(IdentityVerdict.Incomplete, "Cannot verify unsupported concept"));
    }

    [Fact]
    public void Match_ConflictWinsOverAnEarlierMissingField()
    {
        Match(Sent(), Found() with { SalesPoint = null, TotalAmount = 1 }).Verdict.Should().Be(IdentityVerdict.Conflict);
    }

    [Fact]
    public void Match_ExtensionsNotReturnedByArca_AreIncompleteNotMatched()
    {
        var sent = Sent() with { OptionalFields = [new WsfeOptionalField("27", "SCA")] };

        Match(sent, Found()).Should().Match<IdentityMatch>(m => m.Verdict == IdentityVerdict.Incomplete && m.Reason!.Contains("optionalFields"));
    }

    [Fact]
    public void Match_Extensions_CompareTaxesBuyersActivitiesPeriodAndForeignFlagIgnoringOrder()
    {
        var sent = Sent() with
        {
            Taxes = [new WsfeTax(2, "IIBB", 10_000, 3.5m, 350), new WsfeTax(99, null, 1, 0m, 0)],
            Buyers = [new WsfeBuyer(80, 1, 60m), new WsfeBuyer(80, 2, 40m)],
            Activities = [new WsfeActivity(1), new WsfeActivity(2)],
            AssociatedPeriod = new WsfePeriod(new DateOnly(2026, 8, 1), new DateOnly(2026, 8, 31)),
            SameCurrencyForeignCancellation = true,
            OptionalFields = [new WsfeOptionalField("27", "SCA")],
            TaxAmount = 350,
            TotalAmount = 23_499,
        };
        var found = Found() with
        {
            TaxAmount = 350,
            TotalAmount = 23_499,
            Taxes = [new WsfeTax(99, "other description", 1, 0.00m, 0), new WsfeTax(2, null, 10_000, 3.50m, 350)],
            Buyers = [new WsfeBuyer(80, 2, 40m), new WsfeBuyer(80, 1, 60.0m)],
            Activities = [new WsfeActivity(2), new WsfeActivity(1)],
            AssociatedPeriod = new WsfePeriod(new DateOnly(2026, 8, 1), new DateOnly(2026, 8, 31)),
            SameCurrencyForeignCancellation = true,
            OptionalFields = [new WsfeOptionalField("27", "SCA")],
        };

        Match(sent, found).Verdict.Should().Be(IdentityVerdict.Match);
        Match(sent, found with { Taxes = [new WsfeTax(2, null, 10_000, 3.5m, 351), new WsfeTax(99, null, 1, 0m, 0)] }).Should().Match<IdentityMatch>(m => m.Verdict == IdentityVerdict.Conflict && m.Reason!.StartsWith("taxes", StringComparison.Ordinal));
        Match(sent, found with { Buyers = [new WsfeBuyer(80, 2, 40m)] }).Reason.Should().StartWith("buyers");
        Match(sent, found with { Activities = [new WsfeActivity(3), new WsfeActivity(1)] }).Reason.Should().StartWith("activities");
        Match(sent, found with { AssociatedPeriod = new WsfePeriod(new DateOnly(2026, 8, 1), new DateOnly(2026, 8, 30)) }).Reason.Should().StartWith("associatedPeriod");
        Match(sent, found with { SameCurrencyForeignCancellation = false }).Reason.Should().StartWith("sameCurrencyForeignCancellation");
        Match(sent, found with { OptionalFields = [new WsfeOptionalField("27", "ABC")] }).Reason.Should().StartWith("optionalFields");
        Match(sent, found with { Taxes = null }).Verdict.Should().Be(IdentityVerdict.Incomplete);
    }

    [Fact]
    public void Match_AssociatedVouchers_ComparesCountKeysAndMetadata()
    {
        var association = new WsfeAssociatedVoucher(1, 2, 30, "20123456786", new DateOnly(2026, 8, 1));
        var sent = Sent() with { AssociatedVouchers = [association] };
        var found = Found() with { AssociatedVouchers = [new WsfeAssociatedVoucher(1, 2, 30, "020123456786", new DateOnly(2026, 8, 1))] };

        Match(sent, found).Verdict.Should().Be(IdentityVerdict.Match);
        Match(sent, Found() with { AssociatedVouchers = null }).Should().Match<IdentityMatch>(m => m.Verdict == IdentityVerdict.Incomplete && m.Reason == "Cannot verify associatedVouchers");
        Match(sent, Found() with { AssociatedVouchers = [] }).Reason.Should().Be("associatedVouchers count differs");
        Match(sent, Found() with { AssociatedVouchers = [association with { Number = 31 }] }).Reason.Should().Be("associatedVouchers differ from the sent input");
        Match(sent, Found() with { AssociatedVouchers = [association with { TaxId = "27000000014" }] }).Reason.Should().Be("associatedVouchers.taxId differs");
        Match(sent, Found() with { AssociatedVouchers = [association with { VoucherDate = new DateOnly(2026, 8, 2) }] }).Reason.Should().Be("associatedVouchers.voucherDate differs");
        Match(sent, Found() with { AssociatedVouchers = [association with { TaxId = null }] }).Should().Match<IdentityMatch>(m => m.Verdict == IdentityVerdict.Incomplete && m.Reason == "Cannot verify associatedVouchers.taxId");
        Match(sent, Found() with { AssociatedVouchers = [association with { TaxId = "not digits" }] }).Verdict.Should().Be(IdentityVerdict.Incomplete);
    }

    [Fact]
    public void ToSummary_ProjectsOnlyNormalizedEvidenceAndClonesVatRows()
    {
        var found = Found();

        var summary = WsfeIdentity.ToSummary(found);

        summary.Should().BeEquivalentTo(new VoucherSummary(77)
        {
            SalesPoint = 1,
            VoucherType = 6,
            Date = new DateOnly(2026, 9, 4),
            Concept = 2,
            DocumentType = 99,
            DocumentNumber = "0",
            ReceiverVatConditionId = 5,
            CurrencyId = "PES",
            ExchangeRate = 1m,
            TotalAmount = 23_149,
            NetAmount = 20_000,
            VatAmount = 3_149,
            ExemptAmount = 0,
            NonTaxableAmount = 0,
            TaxAmount = 0,
            VatRates = found.VatRates,
            ServiceStartDate = new DateOnly(2026, 9, 1),
            ServiceEndDate = new DateOnly(2026, 9, 30),
            PaymentDueDate = new DateOnly(2026, 10, 1),
            Result = WsfeResult.Approved,
            Cae = "74123456789012",
            CaeExpiry = new DateOnly(2026, 9, 14),
        });
        summary.VatRates.Should().NotBeSameAs(found.VatRates);
    }

    [Fact]
    public void ToSummary_AbsentFieldsStayAbsent()
    {
        var bare = new WsfeVoucherInfo(
            77, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null);

        WsfeIdentity.ToSummary(bare).Should().Be(new VoucherSummary(77));
    }
}
