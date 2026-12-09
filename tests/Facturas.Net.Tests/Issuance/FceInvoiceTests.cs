using System.Text.Json;
using AwesomeAssertions;
using Facturas.Net.Internal;
using Facturas.Net.Tests.Support;

namespace Facturas.Net.Tests.Issuance;

/// <summary>Facturas FCE MiPyME y sus campos: <c>issuance-fields.test.ts</c>, los casos FCE de <c>wsfe-derive.test.ts</c> e <c>issuance-complete.test.ts</c> del SDK original.</summary>
public class FceInvoiceTests
{
    private const string Cbu = "1234567890123456789012";
    private static readonly DateOnly _today = new(2026, 9, 5);

    private static IssueRequest Fce(FceOptions? fce = null) => WsfeDerivationTests.Base() with
    {
        Family = InvoiceFamily.Fce,
        To = Receiver.Registered(RegisteredCondition.RegisteredTaxpayer, 20_123_456_789),
        Items = [LineItem.NetWithVat(10_000, VatRate.TwentyOne)],
        DueDate = new DateOnly(2026, 9, 30),
        Fce = fce ?? new FceOptions { Cbu = Cbu },
    };

    private static DerivedInvoice Derive(IssueRequest request) => WsfeDerivation.Derive(request, _today);

    private static ArcaValidationException Fails(IssueRequest request) =>
        FluentActions.Invoking(() => Derive(request)).Should().Throw<ArcaValidationException>().Which;

    private static void FailsWith(IssueRequest request, string field, string? message = null)
    {
        var error = Fails(request);
        (error.Code, error.Field).Should().Be((ArcaValidationCodes.InvalidValue, field));
        if (message is not null)
        {
            error.Message.Should().Be(message);
        }
    }

    // --- Familia y tipos -----------------------------------------------------------------------------------------------------------------

    [Fact]
    public void FamilyTypes_MatchTheFixtureCases()
    {
        using var document = JsonDocument.Parse(Fixtures.Read("Issue/fce-family-types.cases.json"));
        var cases = document.RootElement.GetProperty("cases").EnumerateArray().ToList();
        cases.Should().HaveCount(7);

        foreach (var row in cases)
        {
            var family = row[0].GetString() switch
            {
                "ordinary" => InvoiceFamily.Ordinary,
                "retention_legend" => InvoiceFamily.RetentionLegend,
                _ => InvoiceFamily.Fce,
            };
            var monotributo = row[1].GetString() == "monotributo";
            var receiver = row[2].GetString() == "consumidor_final"
                ? Receiver.FinalConsumerWithCuit(20_123_456_789)
                : Receiver.Registered(RegisteredCondition.RegisteredTaxpayer, 20_123_456_789);
            var request = WsfeDerivationTests.Base() with
            {
                Family = family,
                Issuer = monotributo ? IssuerCondition.Monotributo : IssuerCondition.RegisteredTaxpayer,
                To = receiver,
                Items = monotributo ? [LineItem.Plain(12_100)] : [LineItem.NetWithVat(10_000, VatRate.TwentyOne)],
                DueDate = new DateOnly(2026, 9, 30),
                Fce = family == InvoiceFamily.Fce ? new FceOptions { Cbu = Cbu } : null,
            };

            var derived = Derive(request);

            derived.Voucher.VoucherType.Should().Be(row[3].GetInt32());
            derived.Amounts.SentTotal.Should().Be(12_100);
        }
    }

    [Theory]
    [InlineData(VoucherType.InvoiceA, InvoiceFamily.Ordinary, VoucherClass.A, VoucherKind.Invoice)]
    [InlineData(VoucherType.DebitNoteB, InvoiceFamily.Ordinary, VoucherClass.B, VoucherKind.DebitNote)]
    [InlineData(VoucherType.CreditNoteC, InvoiceFamily.Ordinary, VoucherClass.C, VoucherKind.CreditNote)]
    [InlineData(VoucherType.InvoiceARetentionLegend, InvoiceFamily.RetentionLegend, VoucherClass.A, VoucherKind.Invoice)]
    [InlineData(VoucherType.FceInvoiceB, InvoiceFamily.Fce, VoucherClass.B, VoucherKind.Invoice)]
    [InlineData(VoucherType.FceCreditNoteC, InvoiceFamily.Fce, VoucherClass.C, VoucherKind.CreditNote)]
    public void VoucherTypeInfo_DescribesTheTypesTheSdkIssues(VoucherType type, InvoiceFamily family, VoucherClass voucherClass, VoucherKind kind) =>
        VoucherTypeInfo.Of(type).Should().Be(new VoucherTypeInfo(family, voucherClass, kind));

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(99)]
    [InlineData((int)VoucherType.ExportInvoiceE)]
    public void VoucherTypeInfo_RejectsTheRest(int type)
    {
        var error = FluentActions.Invoking(() => VoucherTypeInfo.Of((VoucherType)type)).Should().Throw<ArcaValidationException>().Which;

        (error.Code, error.Field).Should().Be((ArcaValidationCodes.InvalidValue, "voucherType"));
    }

    // --- FceOptions y opcionales ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void Fce_OnAnotherFamily_IsRejected() =>
        FailsWith(WsfeDerivationTests.Base() with { Fce = new FceOptions { Cbu = Cbu } }, "fce");

    [Fact]
    public void Fce_MapsToTheOptionalFieldsAfterTheInputOnes()
    {
        var fce = new FceOptions { Cbu = Cbu, Alias = "EMISOR.ALIAS", Transfer = FceTransfer.Sca, Reference = "ref 1" };
        var request = Fce(fce) with { OptionalFields = [new WsfeOptionalField("5", "x")] };

        var voucher = Derive(request).Voucher;

        voucher.OptionalFields.Should().Equal(
            new WsfeOptionalField("5", "x"),
            new WsfeOptionalField("2101", Cbu),
            new WsfeOptionalField("2102", "EMISOR.ALIAS"),
            new WsfeOptionalField("27", "SCA"),
            new WsfeOptionalField("23", "ref 1"));
    }

    [Fact]
    public void Transfer_Adc_IsEncodedAsAdc() =>
        Derive(Fce(new FceOptions { Cbu = Cbu, Transfer = FceTransfer.Adc })).Voucher.OptionalFields.Should().Contain(new WsfeOptionalField("27", "ADC"));

    [Fact]
    public void Cbu_CanComeFromTheOptionalFieldsInstead() =>
        Derive(Fce(new FceOptions()) with { OptionalFields = [new WsfeOptionalField("2101", Cbu)] }).Voucher.VoucherType.Should().Be(201);

    [Fact]
    public void OptionalFieldsAndFce_CannotRepeatAnId() =>
        FailsWith(Fce() with { OptionalFields = [new WsfeOptionalField("2101", Cbu)] }, "fce");

    [Theory]
    [InlineData("123")]
    [InlineData("123456789012345678901a")]
    [InlineData("12345678901234567890123")]
    [InlineData("")]
    public void Cbu_MustBe22Digits(string cbu) => FailsWith(Fce(new FceOptions { Cbu = cbu }), "fce.cbu");

    [Theory]
    [InlineData("short")]
    [InlineData("an.alias.that.is.too.long")]
    [InlineData("with space")]
    [InlineData("ñandú.alias")]
    public void Alias_MustBeSixToTwentyAllowedCharacters(string alias) => FailsWith(Fce(new FceOptions { Cbu = Cbu, Alias = alias }), "fce.alias");

    [Theory]
    [InlineData("abcdef")]
    [InlineData("A.b-c.1234567890123")]
    public void Alias_AcceptsTheLimits(string alias) =>
        Derive(Fce(new FceOptions { Cbu = Cbu, Alias = alias })).Voucher.OptionalFields.Should().Contain(new WsfeOptionalField("2102", alias));

    [Fact]
    public void Transfer_MustBeADefinedValue() => FailsWith(Fce(new FceOptions { Cbu = Cbu, Transfer = (FceTransfer)9 }), "fce.transfer");

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Reference_MustNotBeBlank(string reference) => FailsWith(Fce(new FceOptions { Cbu = Cbu, Reference = reference }), "fce.reference");

    // --- Anulación en la factura y duplicados --------------------------------------------------------------------------------------------

    [Fact]
    public void Invoice_RejectsTheAnnulmentOptional() =>
        FailsWith(Fce(new FceOptions { Cbu = Cbu, Annulment = true }), "fce.cbu");

    [Fact]
    public void Invoice_RequiresTheCbu() => FailsWith(Fce(new FceOptions { Alias = "EMISOR.ALIAS" }), "fce.cbu");

    [Fact]
    public void Invoice_RequiresADueDateEvenForProducts()
    {
        var request = Fce() with { DueDate = null };
        FailsWith(request, "dueDate");

        Derive(request with { Service = new ServicePeriod(new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 4), new DateOnly(2026, 9, 30)) })
            .Voucher.PaymentDueDate.Should().Be(new DateOnly(2026, 9, 30));
    }

    [Fact]
    public void MoreThanOneAnnulmentOptional_IsRejected() =>
        FailsWith(Fce() with { OptionalFields = [new WsfeOptionalField("22", "S"), new WsfeOptionalField("22", "N")] }, "optionalFields");

    [Theory]
    [InlineData("X")]
    [InlineData("s")]
    public void AnnulmentOptional_MustBeSOrN(string value)
    {
        FailsWith(Fce() with { OptionalFields = [new WsfeOptionalField("22", value)] }, "fce.annulment");

        // validateIssuanceFields lo exige también fuera de la familia FCE.
        FailsWith(WsfeDerivationTests.Base() with { OptionalFields = [new WsfeOptionalField("22", value)] }, "fce.annulment");
    }

    [Theory]
    [InlineData(false, "S", "FCE annulment conflicts between fce and optionalFields.")]
    [InlineData(true, "N", "FCE annulment conflicts between fce and optionalFields.")]
    [InlineData(false, "N", "FCE annulment is duplicated in fce and optionalFields.")]
    [InlineData(true, "S", "FCE annulment is duplicated in fce and optionalFields.")]
    public void AnnulmentInBothForms_IsDuplicatedOrConflicting(bool annulment, string value, string message) =>
        FailsWith(Fce(new FceOptions { Cbu = Cbu, Annulment = annulment }) with { OptionalFields = [new WsfeOptionalField("22", value)] }, "fce.annulment", message);

    // --- Ventana de fechas FCE (solo WSFE) -----------------------------------------------------------------------------------------------

    private static readonly DateOnly _windowToday = new(2026, 9, 26);

    private static void Assert(string date, VoucherType type, Concept concept, IssuanceService service = IssuanceService.Wsfe) =>
        VoucherDateWindow.Assert(DateOnly.Parse(date, System.Globalization.CultureInfo.InvariantCulture), type, concept, service, _windowToday);

    [Theory]
    [InlineData(VoucherType.FceInvoiceA)]
    [InlineData(VoucherType.FceInvoiceB)]
    [InlineData(VoucherType.FceInvoiceC)]
    public void FceInvoice_IsNarrowedToFiveDaysBeforeAndOneAfterOnWsfe(VoucherType type)
    {
        FluentActions.Invoking(() => Assert("2026-09-21", type, Concept.Services)).Should().NotThrow();
        FluentActions.Invoking(() => Assert("2026-09-27", type, Concept.Services)).Should().NotThrow();
        FluentActions.Invoking(() => Assert("2026-09-20", type, Concept.Services)).Should().Throw<ArcaValidationException>();
        FluentActions.Invoking(() => Assert("2026-09-28", type, Concept.Services)).Should().Throw<ArcaValidationException>();
        FluentActions.Invoking(() => Assert("2026-09-28", type, Concept.Services, IssuanceService.Wsmtxca)).Should().NotThrow();
    }

    [Theory]
    [InlineData(VoucherType.FceDebitNoteA)]
    [InlineData(VoucherType.FceCreditNoteA)]
    [InlineData(VoucherType.FceDebitNoteB)]
    [InlineData(VoucherType.FceCreditNoteB)]
    [InlineData(VoucherType.FceDebitNoteC)]
    [InlineData(VoucherType.FceCreditNoteC)]
    public void FceNote_IsNarrowedToFiveDaysBeforeOnWsfe(VoucherType type)
    {
        FluentActions.Invoking(() => Assert("2026-09-21", type, Concept.Services)).Should().NotThrow();
        FluentActions.Invoking(() => Assert("2026-10-06", type, Concept.Services)).Should().NotThrow();
        FluentActions.Invoking(() => Assert("2026-09-20", type, Concept.Services)).Should().Throw<ArcaValidationException>();
        FluentActions.Invoking(() => Assert("2026-09-16", type, Concept.Services, IssuanceService.Wsmtxca)).Should().NotThrow();
    }

    [Fact]
    public void For_ReturnsThePerTypeWindow()
    {
        var now = new DateOnly(2026, 9, 26);

        VoucherDateWindow.For(VoucherType.InvoiceC, Concept.Products, now).Should().Be(new VoucherDateWindow(new DateOnly(2026, 9, 21), new DateOnly(2026, 9, 30)));
        VoucherDateWindow.For(VoucherType.InvoiceB, Concept.Services, now).Should().Be(new VoucherDateWindow(new DateOnly(2026, 9, 16), new DateOnly(2026, 10, 6)));
        VoucherDateWindow.For(VoucherType.FceInvoiceA, Concept.Services, now).Should().Be(new VoucherDateWindow(new DateOnly(2026, 9, 21), new DateOnly(2026, 9, 27)));
        VoucherDateWindow.For(VoucherType.FceInvoiceA, Concept.Services, now, IssuanceService.Wsmtxca).Should().Be(new VoucherDateWindow(new DateOnly(2026, 9, 16), new DateOnly(2026, 10, 6)));
        VoucherDateWindow.For(VoucherType.FceCreditNoteB, Concept.ProductsAndServices, now).Should().Be(new VoucherDateWindow(new DateOnly(2026, 9, 21), new DateOnly(2026, 10, 6)));
    }

    [Fact]
    public void For_RejectsAnUnsupportedTypeServiceOrConcept()
    {
        var now = new DateOnly(2026, 9, 26);

        FluentActions.Invoking(() => VoucherDateWindow.For((VoucherType)99, Concept.Products, now)).Should().Throw<ArcaValidationException>().Which.Field.Should().Be("voucherType");
        FluentActions.Invoking(() => VoucherDateWindow.For(VoucherType.InvoiceB, (Concept)0, now)).Should().Throw<ArcaValidationException>().Which.Field.Should().Be("concept");
        FluentActions.Invoking(() => VoucherDateWindow.For(VoucherType.InvoiceB, Concept.Products, now, (IssuanceService)9)).Should().Throw<ArcaValidationException>().Which.Field.Should().Be("service");
    }

    [Fact]
    public void Assert_FailsWithTheWindowOfThePerTypeRule()
    {
        var error = FluentActions.Invoking(() => Assert("2026-10-10", VoucherType.FceCreditNoteA, Concept.ProductsAndServices)).Should().Throw<ArcaValidationException>().Which;

        error.Window.Should().Be((new DateOnly(2026, 9, 21), new DateOnly(2026, 10, 6)));
    }

    [Fact]
    public void ClientPreview_AppliesTheFceWindow()
    {
        using var fixture = new IssueFixture();
        var request = Fce() with { Date = new DateOnly(2026, 3, 10), DueDate = new DateOnly(2026, 3, 30) };

        FluentActions.Invoking(() => fixture.Client.Preview(request)).Should().Throw<ArcaValidationException>().Which.Code.Should().Be(ArcaValidationCodes.DateOutsideWindow);
        fixture.Client.Preview(request with { Date = new DateOnly(2026, 3, 5) }).VoucherType.Should().Be(VoucherType.FceInvoiceA);
        fixture.Client.GetDateWindow(VoucherType.FceInvoiceA, Concept.Services).Should().Be(new VoucherDateWindow(new DateOnly(2026, 2, 27), new DateOnly(2026, 3, 5)));
    }

    // --- Reconciliación ------------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(VoucherType.FceInvoiceC, true)]
    [InlineData(VoucherType.FceDebitNoteA, true)]
    [InlineData(VoucherType.FceCreditNoteB, true)]
    [InlineData(VoucherType.FceCreditNoteC, true)]
    [InlineData(VoucherType.FceInvoiceA, false)]
    [InlineData(VoucherType.FceInvoiceB, false)]
    public void Validator_SkipsTheNetBaseCheckOnlyForFceNotesAndFceInvoiceC(VoucherType type, bool skipped)
    {
        var derived = Derive(Fce());
        var voucher = derived.Voucher with { VoucherType = (int)type, VatRates = [new WsfeVatRate(5, 9_000, 2_100)] };

        var act = () => WsfeVoucherValidator.Validate(voucher);

        if (skipped)
        {
            act.Should().NotThrow();
        }
        else
        {
            act.Should().Throw<ArcaValidationException>().Which.Field.Should().Be("netAmount");
        }
    }
}
