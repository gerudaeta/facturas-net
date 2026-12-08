using AwesomeAssertions;
using Facturas.Net.Internal;
using Microsoft.Extensions.Time.Testing;

namespace Facturas.Net.Tests.Issuance;

public class WsfeDerivationTests
{
    private static readonly DateOnly _today = new(2026, 9, 5);

    internal static IssueRequest Base() => new()
    {
        Issuer = IssuerCondition.RegisteredTaxpayer,
        SalesPoint = 1,
        To = Receiver.FinalConsumer(),
        Items = [LineItem.GrossWithVat(12_100, VatRate.TwentyOne)],
        Date = new DateOnly(2026, 9, 4),
    };

    private static DerivedInvoice Derive(IssueRequest request) => WsfeDerivation.Derive(request, _today);

    private static ArcaValidationException Fails(IssueRequest request) =>
        FluentActions.Invoking(() => Derive(request)).Should().Throw<ArcaValidationException>().Which;

    private static void FailsWith(IssueRequest request, string code, string field)
    {
        var error = Fails(request);
        (error.Code, error.Field).Should().Be((code, field));
    }

    public static TheoryData<IssuerCondition, VoucherClass, VoucherType> IssuerMatrix => new()
    {
        { IssuerCondition.RegisteredTaxpayer, VoucherClass.A, VoucherType.InvoiceA },
        { IssuerCondition.Monotributo, VoucherClass.C, VoucherType.InvoiceC },
        { IssuerCondition.Exempt, VoucherClass.C, VoucherType.InvoiceC },
        { IssuerCondition.NotSubjectToVat, VoucherClass.C, VoucherType.InvoiceC },
    };

    [Theory]
    [MemberData(nameof(IssuerMatrix))]
    public void NamedReceiverMatrix_ResolvesClassTypeAndCondition(IssuerCondition issuer, VoucherClass issuerClass, VoucherType issuerType)
    {
        var receivers = new (Receiver Receiver, int ConditionId)[]
        {
            (Receiver.Registered(RegisteredCondition.RegisteredTaxpayer, 20_123_456_789), 1),
            (Receiver.Registered(RegisteredCondition.Monotributo, 20_123_456_789), 6),
            (Receiver.Registered(RegisteredCondition.Exempt, 20_123_456_789), 4),
            (Receiver.Registered(RegisteredCondition.NotSubjectToVat, 20_123_456_789), 15),
            (Receiver.FinalConsumerWithCuit(20_123_456_789), 5),
        };

        foreach (var (receiver, conditionId) in receivers)
        {
            var items = issuer == IssuerCondition.RegisteredTaxpayer
                ? new[] { LineItem.NetWithVat(10_000, VatRate.TwentyOne) }
                : [LineItem.Plain(10_000)];
            var result = Derive(Base() with { Issuer = issuer, To = receiver, Items = items });

            var expectedClass = issuer == IssuerCondition.RegisteredTaxpayer
                ? (conditionId is 1 or 6 ? VoucherClass.A : VoucherClass.B)
                : issuerClass;
            var expectedType = expectedClass switch { VoucherClass.A => VoucherType.InvoiceA, VoucherClass.B => VoucherType.InvoiceB, _ => issuerType };
            result.VoucherClass.Should().Be(expectedClass);
            result.Voucher.VoucherType.Should().Be((int)expectedType);
            result.Voucher.ReceiverVatConditionId.Should().Be(conditionId);
            (result.Voucher.DocumentType, result.Voucher.DocumentNumber).Should().Be((80, 20_123_456_789L));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(13)]
    [InlineData(16)]
    public void IssuerNotDefined_IsRejected(int issuer) =>
        FailsWith(Base() with { Issuer = (IssuerCondition)issuer }, ArcaValidationCodes.InvalidValue, "issuer");

    [Fact]
    public void FinalConsumers_UnidentifiedAndByDni()
    {
        var anonymous = Derive(Base()).Voucher;
        (anonymous.DocumentType, anonymous.DocumentNumber, anonymous.ReceiverVatConditionId).Should().Be((99, 0L, 5));

        foreach (var dni in new[] { 12_345_678L, 123_456_789L })
        {
            var voucher = Derive(Base() with { To = Receiver.FinalConsumerWithDni(dni) }).Voucher;
            (voucher.DocumentType, voucher.DocumentNumber).Should().Be((96, dni));
        }
    }

    [Theory]
    [InlineData(ReceiverVatCondition.RegisteredTaxpayer)]
    [InlineData(ReceiverVatCondition.Monotributo)]
    [InlineData(ReceiverVatCondition.Exempt)]
    [InlineData(ReceiverVatCondition.NotSubjectToVat)]
    public void NamedCondition_RequiresCuit(ReceiverVatCondition condition)
    {
        var error = Fails(Base() with { To = new Receiver { Condition = condition, Dni = 12_345_678, IsNamed = true } });

        (error.Code, error.Field, error.Message, error.Expected).Should().Be(
            (ArcaValidationCodes.MissingField, "to.cuit", "to.cuit is required for this receiver (WSFE 10063 for class A).", "an 11-digit CUIT"));
    }

    [Fact]
    public void NamedFinalConsumer_RejectsCuitAndDniTogether() =>
        FailsWith(
            Base() with { To = new Receiver { Condition = ReceiverVatCondition.FinalConsumer, Cuit = 20_123_456_789, Dni = 12_345_678, IsNamed = true } },
            ArcaValidationCodes.InvalidValue,
            "to");

    [Theory]
    [InlineData(0L, null)]
    [InlineData(-5L, null)]
    [InlineData(201_234_567_890L, null)]
    [InlineData(2_012_345_678L, null)]
    [InlineData(null, -1L)]
    [InlineData(null, 0L)]
    [InlineData(null, 123_456_789_012L)]
    public void InvalidDocuments_AreRejected(long? cuit, long? dni) =>
        FailsWith(
            Base() with { To = new Receiver { Condition = ReceiverVatCondition.FinalConsumer, Cuit = cuit, Dni = dni, IsNamed = true } },
            ArcaValidationCodes.InvalidValue,
            cuit is null ? "to.dni" : "to.cuit");

    [Fact]
    public void FinalConsumerThreshold_AppliesAtTheExactAmountAndRespectsAssertedTotals()
    {
        var at = Base() with { Items = [LineItem.GrossWithVat(1_000_000_000, VatRate.TwentyOne)] };
        var error = Fails(at);
        (error.Code, error.Field, error.Message, error.Expected).Should().Be(
            (ArcaValidationCodes.MissingField, "to", "The final consumer must be identified for this amount.", "cuit or dni for operations at or above ARS 10,000,000 (RG 5866)"));

        FluentActions.Invoking(() => Derive(at with { Total = 999_999_999 })).Should().NotThrow();
        FluentActions.Invoking(() => Derive(at with { To = Receiver.FinalConsumerWithDni(12_345_678) })).Should().NotThrow();
        FailsWith(
            Base() with { Items = [LineItem.GrossWithVat(999_999_999, VatRate.TwentyOne)], Total = 1_000_000_000 },
            ArcaValidationCodes.MissingField,
            "to");
    }

    [Fact]
    public void FinalConsumerThreshold_ComparesForeignCurrencyPesoEquivalentsExactly()
    {
        var usd = Base() with
        {
            Currency = Currency.Usd,
            ExchangeRate = 1000m,
            Items = [LineItem.GrossWithVat(1_000_000, VatRate.TwentyOne)],
        };

        FailsWith(usd, ArcaValidationCodes.MissingField, "to");
        FluentActions.Invoking(() => Derive(usd with { ExchangeRate = 999.999999m })).Should().NotThrow();
        FailsWith(usd with { ExchangeRate = 1000.000001m }, ArcaValidationCodes.MissingField, "to");
        FluentActions.Invoking(() => Derive(usd with { To = Receiver.FinalConsumerWithCuit(20_123_456_789) })).Should().NotThrow();
    }

    [Fact]
    public void Currency_DefaultsToPesosWithRateOne()
    {
        var pesos = Derive(Base()).Voucher;
        (pesos.CurrencyId, pesos.ExchangeRate).Should().Be(("PES", (decimal?)1m));

        Derive(Base() with { ExchangeRate = 1.000000m }).Voucher.ExchangeRate.Should().Be(1m);

        var dollars = Derive(Base() with { Currency = Currency.Usd, ExchangeRate = 1200.5m }).Voucher;
        (dollars.CurrencyId, dollars.ExchangeRate).Should().Be(("DOL", (decimal?)1200.5m));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("1.0000001")]
    [InlineData("10000")]
    public void ForeignCurrency_RejectsMissingOrInvalidRates(string? rate)
    {
        var request = Base() with { Currency = Currency.Usd, ExchangeRate = rate is null ? null : decimal.Parse(rate, System.Globalization.CultureInfo.InvariantCulture) };

        var error = Fails(request);

        error.Field.Should().Be("exchangeRate");
        error.Code.Should().Be(rate is null ? ArcaValidationCodes.MissingField : ArcaValidationCodes.InvalidExchangeRate);
    }

    [Fact]
    public void OtherCurrency_RequiresAnExplicitRate() =>
        FailsWith(Base() with { Currency = Currency.FromId("EUR") }, ArcaValidationCodes.InvalidValue, "exchangeRate");

    [Fact]
    public void PesoRateOtherThanOne_IsRejected()
    {
        var error = Fails(Base() with { ExchangeRate = 2m });

        (error.Code, error.Field, error.Message, error.Expected).Should().Be(
            (ArcaValidationCodes.InvalidExchangeRate, "exchangeRate", "exchangeRate must be 1 for ARS.", "1 for ARS"));
    }

    [Theory]
    [InlineData("2026-09-04T23:30:00Z", "2026-09-04")]
    [InlineData("2026-09-04T00:30:00Z", "2026-09-03")]
    [InlineData("2026-09-04T02:59:59Z", "2026-09-03")]
    [InlineData("2026-09-04T03:00:00Z", "2026-09-04")]
    [InlineData("2027-01-01T01:00:00Z", "2026-12-31")]
    public void FiscalClock_UsesBuenosAiresCalendarDates(string now, string expected)
    {
        var clock = new FakeTimeProvider(DateTimeOffset.Parse(now, System.Globalization.CultureInfo.InvariantCulture));

        FiscalClock.Today(clock).Should().Be(DateOnly.Parse(expected, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void WithoutDate_UsesTheInjectedToday() =>
        Derive(Base() with { Date = null }).Voucher.VoucherDate.Should().Be(_today);

    [Fact]
    public void Concept_ProductsByDefaultServicesWhenThereIsAServicePeriod()
    {
        Derive(Base()).Voucher.Concept.Should().Be((int)Concept.Products);

        var voucher = Derive(Base() with { Service = new ServicePeriod(new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 30), new DateOnly(2026, 10, 1)) }).Voucher;

        (voucher.Concept, voucher.ServiceStartDate, voucher.ServiceEndDate, voucher.PaymentDueDate).Should().Be(
            (2, (DateOnly?)new DateOnly(2026, 9, 1), (DateOnly?)new DateOnly(2026, 9, 30), (DateOnly?)new DateOnly(2026, 10, 1)));
    }

    [Fact]
    public void ExplicitConcept_OverridesTheDerivedOne()
    {
        var service = new ServicePeriod(new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 4), new DateOnly(2026, 9, 30));

        Derive(Base() with { Service = service, Concept = Concept.ProductsAndServices }).Voucher.Concept.Should().Be(3);
        FailsWith(Base() with { Concept = Concept.Services }, ArcaValidationCodes.InvalidValue, "service");
        FailsWith(Base() with { Service = service, Concept = Concept.Products }, ArcaValidationCodes.InvalidValue, "service");
        FailsWith(Base() with { Concept = (Concept)7 }, ArcaValidationCodes.InvalidValue, "concept");
    }

    [Fact]
    public void ServicePeriod_ChecksOrderAndDueDate()
    {
        var error = Fails(Base() with { Service = new ServicePeriod(new DateOnly(2026, 9, 2), new DateOnly(2026, 9, 1), new DateOnly(2026, 10, 1)) });
        (error.Code, error.Field, error.Message, error.Expected).Should().Be(
            (ArcaValidationCodes.InvalidValue, "service.to", "service.to must be a date on or after service.from.", "a date on or after service.from"));

        error = Fails(Base() with { Service = new ServicePeriod(new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 30), new DateOnly(2026, 9, 3)) });
        (error.Field, error.Expected).Should().Be(("service.dueDate", "a date on or after date"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(100_000)]
    public void SalesPointOutOfRange_IsRejected(int salesPoint)
    {
        var error = Fails(Base() with { SalesPoint = salesPoint });

        (error.Code, error.Field, error.Expected).Should().Be((ArcaValidationCodes.InvalidValue, "salesPoint", "an integer from 1 through 99999"));
    }

    [Fact]
    public void SalesPointBounds_AreAccepted()
    {
        Derive(Base() with { SalesPoint = 1 }).Voucher.SalesPoint.Should().Be(1);
        Derive(Base() with { SalesPoint = 99_999 }).Voucher.SalesPoint.Should().Be(99_999);
    }

    [Theory]
    [InlineData(ReceiverVatCondition.RegisteredTaxpayer, VoucherClass.A)]
    [InlineData(ReceiverVatCondition.SocialMonotributo, VoucherClass.A)]
    [InlineData(ReceiverVatCondition.PromotedIndependentMonotributo, VoucherClass.A)]
    [InlineData(ReceiverVatCondition.Monotributo, VoucherClass.A)]
    [InlineData(ReceiverVatCondition.Exempt, VoucherClass.B)]
    [InlineData(ReceiverVatCondition.ForeignCustomer, VoucherClass.B)]
    [InlineData(ReceiverVatCondition.UncategorizedSubject, VoucherClass.B)]
    public void NumericReceiver_ClassIsAOnlyForTheRegisteredIds(ReceiverVatCondition condition, VoucherClass expected)
    {
        var request = Base() with
        {
            To = new Receiver { Condition = condition, Cuit = 20_123_456_789 },
            Items = [LineItem.NetWithVat(10_000, VatRate.TwentyOne)],
        };

        var result = Derive(request);

        result.VoucherClass.Should().Be(expected);
        result.Voucher.ReceiverVatConditionId.Should().Be((int)condition);
    }

    [Fact]
    public void NumericReceiver_NonRegisteredIssuerIsAlwaysClassC()
    {
        var request = Base() with
        {
            Issuer = IssuerCondition.Monotributo,
            To = new Receiver { Condition = ReceiverVatCondition.RegisteredTaxpayer, Cuit = 20_123_456_789 },
            Items = [LineItem.Plain(10_000)],
        };

        Derive(request).VoucherClass.Should().Be(VoucherClass.C);
    }

    [Fact]
    public void NumericReceiver_NeedsAnExplicitDocumentAndNeverCuitWithDni()
    {
        var conditionOnly = new Receiver { Condition = ReceiverVatCondition.FinalConsumer };
        FailsWith(Base() with { To = conditionOnly }, ArcaValidationCodes.InvalidValue, "to");
        FailsWith(Base() with { To = conditionOnly with { Cuit = 20_123_456_789, Dni = 1 } }, ArcaValidationCodes.InvalidValue, "to");
        FailsWith(Base() with { To = conditionOnly with { Cuit = 20_123_456_789, Document = new ReceiverDocument(94, 1) } }, ArcaValidationCodes.InvalidValue, "to");
        FailsWith(Base() with { To = conditionOnly with { Cuit = 2_012_345 } }, ArcaValidationCodes.InvalidValue, "to.document");
        FailsWith(Base() with { To = new Receiver { Condition = (ReceiverVatCondition)2, Dni = 1 } }, ArcaValidationCodes.InvalidValue, "to.condition");
    }

    [Fact]
    public void NumericReceiver_AcceptsDniAndExplicitDocuments()
    {
        var dni = Derive(Base() with { To = new Receiver { Condition = ReceiverVatCondition.FinalConsumer, Dni = 12_345_678 } }).Voucher;
        (dni.DocumentType, dni.DocumentNumber).Should().Be((96, 12_345_678L));

        var passport = Derive(Base() with { To = new Receiver { Condition = ReceiverVatCondition.ForeignCustomer, Document = new ReceiverDocument(94, 987_654) } }).Voucher;
        (passport.DocumentType, passport.DocumentNumber, passport.ReceiverVatConditionId).Should().Be((94, 987_654L, 9));
    }

    [Theory]
    [InlineData(-1, 1L, "to.document")]
    [InlineData(100, 1L, "to.document")]
    [InlineData(94, 123_456_789_012L, "to.document")]
    [InlineData(94, -1L, "to.document")]
    [InlineData(80, 12_345L, "to.document.number")]
    public void NumericReceiver_ChecksTheExplicitDocument(int type, long number, string field) =>
        FailsWith(
            Base() with { To = new Receiver { Condition = ReceiverVatCondition.ForeignCustomer, Document = new ReceiverDocument(type, number) } },
            ArcaValidationCodes.InvalidValue,
            field);

    [Fact]
    public void RetentionLegend_UsesTheTypeFiftyOneFamilyForClassAOnly()
    {
        var registered = Receiver.Registered(RegisteredCondition.RegisteredTaxpayer, 20_123_456_789);
        var request = Base() with { Family = InvoiceFamily.RetentionLegend, To = registered, Items = [LineItem.NetWithVat(10_000, VatRate.TwentyOne)] };

        Derive(request).Voucher.VoucherType.Should().Be((int)VoucherType.InvoiceARetentionLegend);

        var error = Fails(Base() with { Family = InvoiceFamily.RetentionLegend });
        (error.Code, error.Field, error.Message).Should().Be(
            (ArcaValidationCodes.InvalidValue, "family", "Invoice family does not support this class."));
    }

    [Theory]
    [InlineData(InvoiceFamily.Fce)]
    [InlineData((InvoiceFamily)9)]
    public void FamiliesNotSupported_AreRejected(InvoiceFamily family) =>
        FailsWith(Base() with { Family = family }, ArcaValidationCodes.InvalidValue, "family");

    [Fact]
    public void DueDate_OverridesAndIsCheckedAgainstTheVoucherDate()
    {
        Derive(Base() with { DueDate = new DateOnly(2026, 9, 10) }).Voucher.PaymentDueDate.Should().Be(new DateOnly(2026, 9, 10));
        FailsWith(Base() with { DueDate = new DateOnly(2026, 9, 3) }, ArcaValidationCodes.InvalidValue, "dueDate");
    }

    [Fact]
    public void PaidInForeignCurrency_OnlyWithForeignCurrency()
    {
        var voucher = Derive(Base() with { Currency = Currency.Usd, ExchangeRate = 1200m, PaidInForeignCurrency = true }).Voucher;
        voucher.SameCurrencyForeignCancellation.Should().BeTrue();

        Derive(Base() with { Currency = Currency.Usd, ExchangeRate = 1200m, PaidInForeignCurrency = false }).Voucher
            .SameCurrencyForeignCancellation.Should().BeFalse();
        FailsWith(Base() with { PaidInForeignCurrency = true }, ArcaValidationCodes.InvalidValue, "paidInForeignCurrency");
    }

    [Fact]
    public void OptionalFieldsBuyersAndActivities_AreValidatedAndCarried()
    {
        var ok = Derive(Base() with
        {
            OptionalFields = [new WsfeOptionalField("2101", "x")],
            Buyers = [new WsfeBuyer(80, 20_123_456_789, 100m)],
            Activities = [new WsfeActivity(620_100)],
        }).Voucher;
        (ok.OptionalFields!.Count, ok.Buyers!.Count, ok.Activities!.Count).Should().Be((1, 1, 1));

        FailsWith(Base() with { OptionalFields = [new WsfeOptionalField("abc", "x")] }, ArcaValidationCodes.InvalidValue, "optionalFields");
        FailsWith(Base() with { Buyers = [new WsfeBuyer(0, 1, 50m)] }, ArcaValidationCodes.InvalidValue, "buyers.documentType");
        FailsWith(Base() with { Buyers = [new WsfeBuyer(80, 0, 50m)] }, ArcaValidationCodes.InvalidValue, "buyers.documentNumber");
        FailsWith(Base() with { Buyers = [new WsfeBuyer(80, 1, 100.5m)] }, ArcaValidationCodes.InvalidValue, "buyers.percentage");
        FailsWith(Base() with { Buyers = [new WsfeBuyer(80, 1, 0m)] }, ArcaValidationCodes.InvalidValue, "buyers.percentage");
        FailsWith(Base() with { Activities = [new WsfeActivity(0)] }, ArcaValidationCodes.InvalidValue, "activities.id");
    }

    [Fact]
    public void ValidationOrder_FieldChecksComeBeforeIssuerAndReceiver()
    {
        var request = Base() with
        {
            Issuer = (IssuerCondition)0,
            Taxes = [new Tribute(0, 1, 1m, 1)],
        };

        Fails(request).Field.Should().Be("taxes.id");
        FailsWith(Base() with { Issuer = (IssuerCondition)0, SalesPoint = 0 }, ArcaValidationCodes.InvalidValue, "issuer");
    }

    [Fact]
    public void ItemsAndAmounts_NeverTogether() =>
        FailsWith(Base() with { Amounts = new VoucherAmounts { Net = 1, Vat = 0 } }, ArcaValidationCodes.InvalidValue, "amounts");

    [Fact]
    public void ClassCWithVatBreakdown_IsRejected()
    {
        var request = Base() with
        {
            Issuer = IssuerCondition.Monotributo,
            Items = null,
            Amounts = new VoucherAmounts { Net = 10_000, Vat = 2_100, VatRates = [new VoucherVatRate(5, 10_000, 2_100)] },
        };

        FailsWith(request, ArcaValidationCodes.InvalidValue, "amounts");
    }

    [Fact]
    public void ReviewedAmounts_AndTaxes_AreTheHeaderVerbatim()
    {
        var request = Base() with
        {
            Date = new DateOnly(2026, 9, 6),
            To = Receiver.Registered(RegisteredCondition.RegisteredTaxpayer, 20_123_456_789),
            Items = null,
            Amounts = new VoucherAmounts { Net = 10_000, Vat = 2_099, VatRates = [new VoucherVatRate(5, 10_000, 2_099)] },
            Taxes = [new Tribute(2, 10_000, 3m, 300) { Description = "IIBB" }],
            Total = 12_399,
        };

        var result = Derive(request);

        (result.Voucher.NetAmount, result.Voucher.VatAmount, result.Voucher.TaxAmount, result.Voucher.TotalAmount).Should().Be((10_000L, 2_099L, 300L, 12_399L));
        result.Voucher.Taxes.Should().Equal(new WsfeTax(2, "IIBB", 10_000, 3m, 300));
        result.Amounts.Should().Be(new IssueAmounts(12_399, 12_399, 0));
        result.Voucher.VoucherNumber.Should().Be(0);
    }

    [Fact]
    public void AssertedTotalOutsideTolerance_IsAnAmountMismatch() =>
        FailsWith(Base() with { Total = 12_103 }, ArcaValidationCodes.AmountMismatch, "total");

    [Fact]
    public void InvariantFailureException_HasAStableCode() =>
        new ArcaInvariantException("x").Code.Should().Be("ARCA_ISSUE_INVARIANT");
}
