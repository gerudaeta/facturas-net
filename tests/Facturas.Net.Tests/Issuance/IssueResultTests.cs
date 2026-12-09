using AwesomeAssertions;

namespace Facturas.Net.Tests.Issuance;

public class IssueResultTests
{
    private static WsfeVoucher Voucher() => new()
    {
        SalesPoint = 3,
        VoucherType = 6,
        Concept = 2,
        DocumentType = 80,
        DocumentNumber = 30717329654,
        VoucherNumber = 77,
        VoucherDate = new DateOnly(2026, 9, 4),
        TotalAmount = 23_500,
        NonTaxableAmount = 100,
        NetAmount = 20_000,
        ExemptAmount = 50,
        TaxAmount = 200,
        VatAmount = 3_150,
        CurrencyId = "PES",
        ReceiverVatConditionId = 5,
        ExchangeRate = 1m,
        ServiceStartDate = new DateOnly(2026, 9, 1),
        ServiceEndDate = new DateOnly(2026, 9, 30),
        PaymentDueDate = new DateOnly(2026, 10, 1),
        VatRates = [new WsfeVatRate(5, 10_000, 2_100), new WsfeVatRate(4, 10_000, 1_050), new WsfeVatRate(99, 1, 0)],
        Taxes = [new WsfeTax(2, "IIBB", 10_000, 2m, 200)],
    };

    [Fact]
    public void IssuedVoucher_From_BuildsCoordinatesHeaderAndTotalsFromTheSentVoucher()
    {
        var amounts = new IssueAmounts(23_500, 23_500, 0);

        var issued = IssuedVoucher.From(Voucher(), VoucherClass.B, amounts, "74123456789012", new DateOnly(2026, 9, 14));

        issued.Coordinates.Should().Be(new VoucherCoordinates(3, VoucherType.InvoiceB, 77));
        issued.VoucherClass.Should().Be(VoucherClass.B);
        issued.Date.Should().Be(new DateOnly(2026, 9, 4));
        issued.Cae.Should().Be("74123456789012");
        issued.CaeExpiry.Should().Be(new DateOnly(2026, 9, 14));
        issued.Amounts.Should().Be(amounts);
        issued.Qr.Should().BeNull();
        issued.Header.Should().Be(new FiscalHeader(Concept.Services, 80, 30717329654, 5, "PES", 1m, new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 30), new DateOnly(2026, 10, 1)));
        issued.Totals.Total.Should().Be(23_500);
        (issued.Totals.NetTaxed, issued.Totals.Untaxed, issued.Totals.Exempt, issued.Totals.Vat, issued.Totals.OtherTaxes).Should().Be((20_000L, 100L, 50L, 3_150L, 200L));
        issued.Totals.VatRates.Should().Equal(
            new VatRateTotal(5, 21m, 10_000, 2_100),
            new VatRateTotal(4, 10.5m, 10_000, 1_050),
            new VatRateTotal(99, null, 1, 0));
        issued.Totals.Taxes.Should().Equal(new TaxTotal(2, "IIBB", 10_000, 2m, 200));
    }

    [Fact]
    public void VoucherTotals_WithoutVatRatesOrTaxes_AreEmptyLists()
    {
        var totals = VoucherTotals.From(Voucher() with { VatRates = null, Taxes = null });

        totals.VatRates.Should().BeEmpty();
        totals.Taxes.Should().BeEmpty();
    }

    [Fact]
    public void IssueResult_IsAClosedHierarchyOfFourSealedOutcomes()
    {
        var subtypes = typeof(IssueResult).Assembly.GetTypes().Where(t => t != typeof(IssueResult) && typeof(IssueResult).IsAssignableFrom(t)).ToList();

        subtypes.Select(t => t.Name).Should().BeEquivalentTo("Authorized", "Rejected", "Indeterminate", "Conflict");
        subtypes.Should().OnlyContain(t => t.IsSealed);
        typeof(IssueResult).IsAbstract.Should().BeTrue();
    }

    [Fact]
    public void Authorized_DistinguishesDirectFromRecoveredByMatch()
    {
        var issued = IssuedVoucher.From(Voucher(), VoucherClass.B, new IssueAmounts(1, 1, 0), "1", new DateOnly(2026, 9, 14));
        var evidence = new AuthorizationEvidence(WsfeResult.Approved, WsfeResult.Approved, ArcaFiscalResultLevel.Detail, [], []);
        var attempt = new IndeterminateAttempt(IndeterminateReason.TransportError, evidence with { HeaderResult = null, DetailResult = null, ResultLevel = null });

        var direct = new IssueResult.Authorized(issued) { Authorization = evidence };
        var recovered = new IssueResult.Authorized(issued) { Recovery = new RecoveredAuthorization(attempt, new VoucherSummary(77)) };

        direct.RecoveredByMatch.Should().BeFalse();
        recovered.RecoveredByMatch.Should().BeTrue();
        direct.Request.Should().BeNull();
        (direct with { Request = Voucher() }).Request.Should().NotBeNull();
    }

    [Fact]
    public void IndeterminateLookup_HasADistinctShapePerCase()
    {
        IndeterminateLookup[] lookups =
        [
            new IndeterminateLookup.NotFound(),
            new IndeterminateLookup.Incomplete("Cannot verify cae"),
            new IndeterminateLookup.Failed(ArcaErrorMetadata.From(new ArcaTransportException("lost"))),
            new IndeterminateLookup.Aborted(),
            new IndeterminateLookup.Blocked("inv-1", "20123456786"),
            new IndeterminateLookup.Superseded("inv-2", "20123456786"),
        ];

        lookups.Select(l => l.GetType().Name).Should().OnlyHaveUniqueItems();
        lookups.OfType<IndeterminateLookup.Blocked>().Single().Should().Be(new IndeterminateLookup.Blocked("inv-1", "20123456786"));
    }

    [Fact]
    public void ArcaFiscalIssue_DefaultsKeepTheExistingTwoArgumentShape()
    {
        var issue = new ArcaFiscalIssue(10016, "x");

        issue.Source.Should().Be(ArcaIssueSource.Error);
        issue.Category.Should().Be(ArcaIssueCategory.Unknown);
        issue.ResultLevel.Should().BeNull();
        issue.Should().Be(new ArcaFiscalIssue(10016, "x"));
    }
}
