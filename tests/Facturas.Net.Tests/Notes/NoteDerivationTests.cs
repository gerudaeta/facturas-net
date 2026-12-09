using System.Xml.Linq;
using AwesomeAssertions;
using Facturas.Net.Internal;
using Facturas.Net.Tests.Support;

namespace Facturas.Net.Tests.Notes;

/// <summary>Derivación pura de notas desde los originales consultados: <c>wsfe-credit-note.test.ts</c> del SDK original.</summary>
public class NoteDerivationTests
{
    private static readonly DateOnly _today = NoteOriginals.NoteDay;
    private static readonly VoucherCoordinates _target = new(1, VoucherType.InvoiceC, 1);
    private static readonly WsfeAssociatedVoucher _associatedOriginal = new(11, 1, 1, null, NoteOriginals.OriginalDate);

    private static NoteInput Credit(NoteMode mode, DateOnly? date = null, ReceiverVatCondition? to = null, int? salesPoint = null, IReadOnlyList<VoucherCoordinates>? targets = null, IReadOnlyList<Tribute>? taxes = null) =>
        NoteValidation.Validate(new CreditNoteRequest { For = targets ?? [_target], Mode = mode, Date = date ?? _today, To = to, SalesPoint = salesPoint, Taxes = taxes });

    private static NoteInput Debit(NoteLines mode, IReadOnlyList<VoucherCoordinates> targets, DateOnly? date = null) =>
        NoteValidation.Validate(new DebitNoteRequest { For = targets, Mode = mode, Date = date ?? _today });

    private static NoteInput FullNote(DateOnly? date = null, ReceiverVatCondition? to = null) => Credit(NoteMode.All, date, to);

    private static NoteInput Partial(params LineItem[] items) => Credit(NoteMode.FromItems(items));

    private static DerivedInvoice DeriveFull(WsfeVoucherInfo original, NoteInput note) => NoteDerivation.DeriveFull(original, note, _today);

    private static DerivedInvoice DerivePartial(NoteInput note, params WsfeVoucherInfo[] originals) => NoteDerivation.DerivePartial(originals, note, _today);

    private static ArcaValidationException Fails(Action act) => FluentActions.Invoking(act).Should().Throw<ArcaValidationException>().Which;

    private static DerivedInvoice Reviewed(WsfeVoucherInfo original, VoucherAmounts amounts, long? total = null, IReadOnlyList<Tribute>? taxes = null) =>
        DerivePartial(Credit(NoteMode.FromAmounts(amounts, total), taxes: taxes), original);

    // Lo mismo que emite una factura con estos ítems: la nota debe dar los mismos importes.
    private static DerivedInvoice AsInvoice(IReadOnlyList<LineItem> items, long? total = null) =>
        WsfeDerivation.Derive(
            new IssueRequest
            {
                Issuer = IssuerCondition.RegisteredTaxpayer,
                SalesPoint = 1,
                Date = _today,
                To = Receiver.FinalConsumer(),
                Items = items,
                Total = total,
            },
            _today);

    // --- Nota total -----------------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ForeignCurrencyCancellationFlag_IsPreserved(bool flag)
    {
        var foreign = NoteOriginals.Invoice() with { CurrencyId = "DOL", ExchangeRate = 1200.5m, SameCurrencyForeignCancellation = flag };

        var results = new[]
        {
            DeriveFull(foreign, FullNote()),
            DerivePartial(Partial(LineItem.GrossWithVat(12_100, VatRate.TwentyOne)), foreign),
        };

        foreach (var result in results)
        {
            (result.Voucher.CurrencyId, result.Voucher.ExchangeRate, result.Voucher.SameCurrencyForeignCancellation).Should().Be(("DOL", 1200.5m, flag));
        }
    }

    [Theory]
    [InlineData(1, 3, VoucherClass.A)]
    [InlineData(6, 8, VoucherClass.B)]
    [InlineData(11, 13, VoucherClass.C)]
    public void FullNote_MapsTheOriginalTypeToItsCreditNoteType(int invoiceType, int creditType, VoucherClass voucherClass)
    {
        var original = invoiceType == 11 ? NoteOriginals.ClassC() : NoteOriginals.Invoice() with { VoucherType = invoiceType };

        var result = DeriveFull(original, FullNote());

        result.VoucherClass.Should().Be(voucherClass);
        result.Voucher.VoucherType.Should().Be(creditType);
        result.Voucher.AssociatedVouchers.Should().Equal(new WsfeAssociatedVoucher(invoiceType, 1, 1, null, NoteOriginals.OriginalDate));
        FluentActions.Invoking(() => WsfeVoucherValidator.Validate(result.Voucher)).Should().NotThrow();
    }

    [Fact]
    public void FullNote_CopiesEveryAmountAndTheVatDetailWithoutRounding()
    {
        var original = NoteOriginals.Invoice();

        var voucher = DeriveFull(original, FullNote()).Voucher;

        (voucher.TotalAmount, voucher.NetAmount, voucher.VatAmount, voucher.NonTaxableAmount, voucher.ExemptAmount, voucher.TaxAmount)
            .Should().Be((original.TotalAmount!.Value, original.NetAmount!.Value, original.VatAmount!.Value, original.NonTaxableAmount!.Value, original.ExemptAmount!.Value, original.TaxAmount!.Value));
        voucher.VatRates.Should().Equal(original.VatRates!);
        voucher.VatRates.Should().NotBeSameAs(original.VatRates);
        (voucher.CurrencyId, voucher.ExchangeRate, voucher.DocumentType, voucher.ReceiverVatConditionId)
            .Should().Be((original.CurrencyId!, original.ExchangeRate!.Value, original.DocumentType!.Value, original.ReceiverVatConditionId!.Value));
        DeriveFull(original, FullNote()).Amounts.Should().Be(new IssueAmounts(23_650, 23_650, 0));
    }

    [Fact]
    public void FullNote_MirrorsTheTributesOfTheOriginal()
    {
        var tribute = new WsfeTax(2, "Impuestos provinciales", 10_000, 3m, 300);
        var original = NoteOriginals.From(new IssueRequest
        {
            Issuer = IssuerCondition.RegisteredTaxpayer,
            SalesPoint = 1,
            Date = NoteOriginals.OriginalDate,
            To = Receiver.Registered(RegisteredCondition.RegisteredTaxpayer, 20_123_456_789),
            Items = [LineItem.NetWithVat(10_000, VatRate.TwentyOne)],
            Taxes = [new Tribute(2, 10_000, 3m, 300) { Description = "Impuestos provinciales" }],
        });

        var voucher = DeriveFull(original, FullNote()).Voucher;

        (voucher.TotalAmount, voucher.TaxAmount).Should().Be((12_400, 300));
        voucher.Taxes.Should().Equal(tribute);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void FullNote_KeepsTheServiceDatesAndRaisesTheDueDateToTheNoteDate(int concept)
    {
        var service = NoteOriginals.Invoice() with
        {
            Concept = concept,
            ServiceStartDate = new DateOnly(2026, 9, 1),
            ServiceEndDate = new DateOnly(2026, 9, 4),
            PaymentDueDate = new DateOnly(2026, 9, 4),
        };

        var voucher = DeriveFull(service, FullNote()).Voucher;

        (voucher.Concept, voucher.ServiceStartDate, voucher.ServiceEndDate, voucher.PaymentDueDate)
            .Should().Be((concept, new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 4), _today));
        DeriveFull(service with { PaymentDueDate = new DateOnly(2026, 9, 30) }, FullNote()).Voucher.PaymentDueDate.Should().Be(new DateOnly(2026, 9, 30));
    }

    public static TheoryData<string> ExtensionFields => new() { "taxes", "optionalFields", "buyers", "activities", "associatedPeriod" };

    [Theory]
    [MemberData(nameof(ExtensionFields))]
    public void Original_WithAnUndecodableExtension_IsRejected(string field)
    {
        var original = NoteOriginals.Invoice() with { Undecoded = [field] };

        Fails(() => DeriveFull(original, FullNote())).Message.Should().Contain(field).And.Contain("could not be decoded");
        Fails(() => DerivePartial(Partial(LineItem.GrossWithVat(100, VatRate.TwentyOne)), original)).Message.Should().Contain($"original {field} could not be decoded");
    }

    public static TheoryData<string, Func<WsfeVoucherInfo, WsfeVoucherInfo>> MalformedExtensions => new()
    {
        { "taxes", o => o with { Taxes = [new WsfeTax(0, null, 100, 1m, 1)] } },
        { "optionalFields", o => o with { OptionalFields = [new WsfeOptionalField("x", "1")] } },
        { "buyers", o => o with { Buyers = [new WsfeBuyer(80, 20_123_456_789, 0)] } },
        { "activities", o => o with { Activities = [new WsfeActivity(0)] } },
    };

    [Theory]
    [MemberData(nameof(MalformedExtensions))]
    public void Original_WithAMalformedExtension_IsRejected(string field, Func<WsfeVoucherInfo, WsfeVoucherInfo> malform)
    {
        var original = malform(NoteOriginals.Invoice());

        Fails(() => DeriveFull(original, FullNote())).Message.Should().Contain("incomplete or malformed", field);
        Fails(() => DerivePartial(Partial(LineItem.GrossWithVat(100, VatRate.TwentyOne)), original)).Message.Should().Contain("incomplete or malformed");
    }

    public static TheoryData<string, Func<WsfeVoucherInfo, WsfeVoucherInfo>> UnusableOriginals => new()
    {
        { "rejected result", o => o with { Result = WsfeResult.Rejected } },
        { "unknown result", o => o with { Result = WsfeResult.Unknown } },
        { "credit note original", o => o with { VoucherType = 8 } },
        { "no CAE", o => o with { Cae = null } },
        { "blank CAE", o => o with { Cae = "  " } },
        { "no CAE expiry", o => o with { CaeExpiry = null } },
        { "no receiver condition", o => o with { ReceiverVatConditionId = null } },
        { "tributes without detail", o => o with { TaxAmount = 1 } },
        { "no currency", o => o with { CurrencyId = null } },
        { "no exchange rate", o => o with { ExchangeRate = null } },
        { "no sales point", o => o with { SalesPoint = null } },
        { "no concept", o => o with { Concept = null } },
        { "no total", o => o with { TotalAmount = null } },
        { "no date", o => o with { VoucherDate = null } },
    };

    [Theory]
    [MemberData(nameof(UnusableOriginals))]
    public void FullNote_RejectsMissingEvidenceAndUnsupportedOriginals(string scenario, Func<WsfeVoucherInfo, WsfeVoucherInfo> change)
    {
        var original = change(NoteOriginals.Invoice());

        var error = Fails(() => DeriveFull(original, FullNote()));

        error.Code.Should().StartWith("ARCA_INPUT_", scenario);
    }

    [Theory]
    [InlineData(0, "original must be an invoice or debit note")]
    [InlineData(1, "original is not authorized")]
    public void Original_ThatIsNotAnInvoiceOrIsNotAuthorized_UsesTheOriginalMessage(int scenario, string reason)
    {
        var original = scenario == 0 ? NoteOriginals.Invoice() with { VoucherType = 8 } : NoteOriginals.Invoice() with { Result = WsfeResult.Rejected };

        var error = Fails(() => DeriveFull(original, FullNote()));

        error.Code.Should().Be(ArcaValidationCodes.InvalidValue);
        error.Message.Should().Be($"issueCreditNote cannot proceed: {reason}.");
        error.Message.Should().NotContain("cancel");
    }

    [Fact]
    public void FullNote_OfAServiceOriginalWithoutDates_NamesTheMissingField()
    {
        var original = NoteOriginals.Invoice() with { Concept = 2 };

        Fails(() => DeriveFull(original, FullNote())).Message.Should().Contain("serviceStartDate");
    }

    [Fact]
    public void ReceiverCondition_ComesFromTheCallerOnlyWhenTheOriginalReportsNone()
    {
        var unreported = NoteOriginals.Invoice() with { ReceiverVatConditionId = null };

        Fails(() => DeriveFull(unreported, FullNote())).Message.Should().Contain("to.condition");
        DeriveFull(unreported, FullNote(to: ReceiverVatCondition.FinalConsumer)).Voucher.ReceiverVatConditionId.Should().Be(5);
        DerivePartial(Credit(NoteMode.FromItems([LineItem.GrossWithVat(100, VatRate.TwentyOne)]), to: ReceiverVatCondition.FinalConsumer), unreported)
            .Voucher.ReceiverVatConditionId.Should().Be(5);
        DeriveFull(NoteOriginals.Invoice(), FullNote(to: ReceiverVatCondition.FinalConsumer)).Voucher.ReceiverVatConditionId.Should().Be(5);
        Fails(() => DeriveFull(NoteOriginals.Invoice(), FullNote(to: ReceiverVatCondition.RegisteredTaxpayer)))
            .Message.Should().Be("issueCreditNote cannot proceed: to.condition (1) does not match the original's receiver condition (5).");
    }

    [Fact]
    public void NoteDate_DefaultsToTodayAndRespectsTheAssociationDateRule()
    {
        var invoice = NoteOriginals.Invoice();
        var undated = NoteValidation.Validate(new CreditNoteRequest { For = [_target], Mode = NoteMode.All });

        NoteDerivation.DeriveFull(invoice, undated, new DateOnly(2026, 9, 6)).Voucher.VoucherDate.Should().Be(new DateOnly(2026, 9, 6));
        Fails(() => DeriveFull(invoice, FullNote(new DateOnly(2026, 8, 31)))).Message.Should().Contain("10210");
        DeriveFull(invoice, FullNote(new DateOnly(2026, 9, 3))).Voucher.VoucherDate.Should().Be(new DateOnly(2026, 9, 3));
        DeriveFull(invoice, FullNote(new DateOnly(2026, 9, 4))).Voucher.VoucherDate.Should().Be(new DateOnly(2026, 9, 4));
    }

    // --- Nota parcial ---------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void PartialNote_AgainstAClassCOriginal_CreditsPlainItems()
    {
        var result = DerivePartial(Partial(LineItem.Plain(40)), NoteOriginals.ClassC());

        result.VoucherClass.Should().Be(VoucherClass.C);
        var voucher = result.Voucher;
        (voucher.VoucherType, voucher.SalesPoint, voucher.Concept, voucher.DocumentType, voucher.DocumentNumber, voucher.ReceiverVatConditionId)
            .Should().Be((13, 1, 1, 99, 0L, 5));
        (voucher.CurrencyId, voucher.ExchangeRate, voucher.VoucherDate, voucher.TotalAmount, voucher.NetAmount, voucher.VatAmount)
            .Should().Be(("PES", 1m, _today, 40L, 40L, 0L));
        voucher.AssociatedVouchers.Should().Equal(_associatedOriginal);
        voucher.VatRates.Should().BeNullOrEmpty();
        result.Amounts.Should().Be(new IssueAmounts(40, 40, 0));
        FluentActions.Invoking(() => WsfeVoucherValidator.Validate(voucher)).Should().NotThrow();
    }

    [Theory]
    [InlineData("A", 3)]
    [InlineData("B", 8)]
    public void PartialNote_AgainstAVatOriginal_UsesTheInvoicePipeline(string voucherClass, int creditType)
    {
        var source = voucherClass == "A" ? NoteOriginals.ClassA() : NoteOriginals.Invoice();
        LineItem[] items = [LineItem.GrossWithVat(6_050, VatRate.TwentyOne), LineItem.NetWithVat(1_000, VatRate.TenAndHalf), LineItem.GrossWithVat(500, VatRate.Exempt)];

        var result = DerivePartial(Partial(items), source);

        result.VoucherClass.Should().Be(Enum.Parse<VoucherClass>(voucherClass));
        result.Voucher.VoucherType.Should().Be(creditType);
        result.Amounts.Should().Be(new IssueAmounts(7_655, 7_655, 0));
        result.Voucher.VatRates.Should().Equal(AsInvoice(items).Voucher.VatRates!);
        (result.Voucher.TotalAmount, result.Voucher.ExemptAmount, result.Voucher.DocumentType, result.Voucher.DocumentNumber, result.Voucher.ReceiverVatConditionId)
            .Should().Be((7_655L, 500L, source.DocumentType!.Value, long.Parse(source.DocumentNumber!, System.Globalization.CultureInfo.InvariantCulture), source.ReceiverVatConditionId!.Value));
        FluentActions.Invoking(() => WsfeVoucherValidator.Validate(result.Voucher)).Should().NotThrow();
    }

    [Fact]
    public void PartialNote_DerivesAmountsExactlyAsIssueDoesIncludingTheTotalTolerance()
    {
        LineItem[] items = [LineItem.NetWithVat(3_333, VatRate.TwentyOne), LineItem.NetWithVat(3_333, VatRate.TenAndHalf)];
        var asInvoice = AsInvoice(items, 7_717);

        var asNote = DerivePartial(Credit(NoteMode.FromItems(items, 7_717)), NoteOriginals.Invoice());

        asNote.Amounts.Should().Be(asInvoice.Amounts);
        (asNote.Voucher.TotalAmount, asNote.Voucher.NetAmount, asNote.Voucher.VatAmount, asNote.Voucher.ExemptAmount, asNote.Voucher.NonTaxableAmount, asNote.Voucher.TaxAmount)
            .Should().Be((asInvoice.Voucher.TotalAmount, asInvoice.Voucher.NetAmount, asInvoice.Voucher.VatAmount, asInvoice.Voucher.ExemptAmount, asInvoice.Voucher.NonTaxableAmount, asInvoice.Voucher.TaxAmount));
        asNote.Voucher.VatRates.Should().Equal(asInvoice.Voucher.VatRates!);
        Fails(() => DerivePartial(Credit(NoteMode.FromItems(items, 7_720)), NoteOriginals.Invoice())).Code.Should().Be(ArcaValidationCodes.AmountMismatch);
    }

    [Fact]
    public void PartialNote_WithAReviewedBreakdown_TakesTheSamePathAsInvoices()
    {
        var amounts = new VoucherAmounts { Net = 10_000, Vat = 2_100, VatRates = [new VoucherVatRate(5, 10_000, 2_100)] };

        var result = Reviewed(NoteOriginals.Invoice(), amounts, taxes: [new Tribute(99, 10_000, 1m, 100)]);

        (result.Voucher.VoucherType, result.Voucher.TotalAmount, result.Voucher.NetAmount, result.Voucher.VatAmount, result.Voucher.TaxAmount)
            .Should().Be((8, 12_200L, 10_000L, 2_100L, 100L));
        result.Voucher.VatRates.Should().Equal(new WsfeVatRate(5, 10_000, 2_100));
        result.Amounts.Should().Be(new IssueAmounts(12_200, 12_200, 0));
        FluentActions.Invoking(() => WsfeVoucherValidator.Validate(result.Voucher)).Should().NotThrow();
    }

    [Fact]
    public void PartialNote_WithATributeAndItems_AddsItToTheTotalAndKeepsItOutOfTheItemArithmetic()
    {
        var tribute = new Tribute(2, 5_000, 3m, 150) { Description = "IIBB" };

        var result = DerivePartial(Credit(NoteMode.FromItems([LineItem.NetWithVat(5_000, VatRate.TwentyOne)]), taxes: [tribute], targets: [new VoucherCoordinates(1, VoucherType.InvoiceA, 1)]), NoteOriginals.ClassA());

        (result.Voucher.TotalAmount, result.Voucher.TaxAmount).Should().Be((6_200L, 150L));
        result.Voucher.Taxes.Should().Equal(new WsfeTax(2, "IIBB", 5_000, 3m, 150));
    }

    [Fact]
    public void ReviewedTotal_IsSentUnchangedAndMustBeAValidAmount()
    {
        var amounts = new VoucherAmounts { Net = 40, Vat = 0 };

        Reviewed(NoteOriginals.Invoice(), amounts, total: 41).Voucher.TotalAmount.Should().Be(41);
        var error = Fails(() => Reviewed(NoteOriginals.Invoice(), amounts, total: -1));
        (error.Code, error.Field).Should().Be((ArcaValidationCodes.InvalidAmount, "total"));
    }

    [Fact]
    public void PartialNote_RejectsAnItemShapeThatDoesNotMatchTheOriginalClass()
    {
        var classC = Fails(() => DerivePartial(Partial(LineItem.GrossWithVat(100, VatRate.TwentyOne)), NoteOriginals.ClassC()));
        (classC.Code, classC.Field).Should().Be((ArcaValidationCodes.InvalidValue, "items"));
        classC.Message.Should().Contain("class C");
        foreach (var source in new[] { NoteOriginals.ClassA(), NoteOriginals.Invoice() })
        {
            var vat = Fails(() => DerivePartial(Partial(LineItem.Plain(100)), source));
            (vat.Code, vat.Field).Should().Be((ArcaValidationCodes.InvalidValue, "items"));
            vat.Message.Should().Contain("class A or B");
        }
    }

    [Fact]
    public void CreditNote_CannotExceedTheOriginalButMayEqualIt()
    {
        var over = Fails(() => DerivePartial(Partial(LineItem.Plain(101)), NoteOriginals.ClassC()));
        over.Code.Should().Be(ArcaValidationCodes.InvalidValue);
        over.Message.Should().Be("issueCreditNote cannot proceed: the note total is greater than the original; the SDK does not track earlier notes against an original.");
        DerivePartial(Partial(LineItem.Plain(100)), NoteOriginals.ClassC()).Amounts.SentTotal.Should().Be(100);
        Fails(() => DerivePartial(Partial(LineItem.GrossWithVat(30_000, VatRate.TwentyOne)), NoteOriginals.Invoice())).Message.Should().Contain("greater than the original");
    }

    [Fact]
    public void CreditNote_CeilingIncludesTheTributes()
    {
        // 100 de ítems más un tributo de 1: 101 contra un original de 100 (se detecta recién con los tributos sumados).
        var error = Fails(() => DerivePartial(Credit(NoteMode.FromItems([LineItem.Plain(100)]), taxes: [new Tribute(99, 100, 1m, 1)]), NoteOriginals.ClassC()));

        error.Message.Should().Be("issueCreditNote cannot proceed: the note total is greater than the original.");
    }

    [Fact]
    public void DebitNote_HasNoCeiling()
    {
        var result = DerivePartial(Debit(NoteLines.FromItems([LineItem.Plain(101)]), [_target]), NoteOriginals.ClassC());

        (result.Voucher.VoucherType, result.Voucher.TotalAmount).Should().Be((12, 101L));
    }

    [Fact]
    public void PartialNote_KeepsTheServiceDatesTheCurrencyAndTheRate()
    {
        var services = NoteOriginals.Invoice() with
        {
            Concept = 2,
            ServiceStartDate = new DateOnly(2026, 9, 1),
            ServiceEndDate = new DateOnly(2026, 9, 4),
            PaymentDueDate = new DateOnly(2026, 9, 1),
            CurrencyId = "DOL",
            ExchangeRate = 1200.5m,
        };

        var voucher = DerivePartial(Partial(LineItem.GrossWithVat(12_100, VatRate.TwentyOne)), services).Voucher;

        (voucher.Concept, voucher.ServiceStartDate, voucher.ServiceEndDate, voucher.PaymentDueDate, voucher.CurrencyId, voucher.ExchangeRate)
            .Should().Be((2, new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 4), _today, "DOL", 1200.5m));
        FluentActions.Invoking(() => WsfeVoucherValidator.Validate(voucher)).Should().NotThrow();
    }

    [Fact]
    public void PartialNote_CanUseItsOwnSalesPointAndStillAssociatesTheOriginal()
    {
        var voucher = DerivePartial(Credit(NoteMode.FromItems([LineItem.Plain(40)]), salesPoint: 7), NoteOriginals.ClassC()).Voucher;

        voucher.SalesPoint.Should().Be(7);
        voucher.AssociatedVouchers.Should().Equal(_associatedOriginal);
    }

    [Fact]
    public void PartialNote_CopiesBuyersAndActivitiesFromTheOriginalAndOptionalFieldsOnlyFromTheInput()
    {
        var original = NoteOriginals.ClassC() with
        {
            Buyers = [new WsfeBuyer(80, 20_123_456_789, 100)],
            Activities = [new WsfeActivity(620_100)],
            OptionalFields = [new WsfeOptionalField("5", "from the original")],
        };
        var note = NoteValidation.Validate(new CreditNoteRequest
        {
            For = [_target],
            Mode = NoteMode.FromItems([LineItem.Plain(40)]),
            Date = _today,
            OptionalFields = [new WsfeOptionalField("7", "from the input")],
        });

        var voucher = DerivePartial(note, original).Voucher;

        voucher.Buyers.Should().Equal(new WsfeBuyer(80, 20_123_456_789, 100));
        voucher.Activities.Should().Equal(new WsfeActivity(620_100));
        voucher.OptionalFields.Should().Equal(new WsfeOptionalField("7", "from the input"));
    }

    // --- Varios originales ----------------------------------------------------------------------------------------------------------------

    private static readonly VoucherCoordinates[] _two = [_target, _target with { Number = 2 }];

    private static (WsfeVoucherInfo First, WsfeVoucherInfo Second) Pair() => (NoteOriginals.ClassC(), NoteOriginals.ClassC() with { VoucherNumber = 2 });

    private static DerivedInvoice DeriveMany(long amount, WsfeVoucherInfo first, WsfeVoucherInfo second, int? salesPoint = null) =>
        DerivePartial(Credit(NoteMode.FromItems([LineItem.Plain(amount)]), targets: _two, salesPoint: salesPoint), first, second);

    [Fact]
    public void SeveralOriginals_AreAllAssociatedAndShareTheirHeader()
    {
        var (first, second) = Pair();

        var result = DeriveMany(150, first, second);

        result.VoucherClass.Should().Be(VoucherClass.C);
        (result.Voucher.VoucherType, result.Voucher.SalesPoint, result.Voucher.DocumentType, result.Voucher.ReceiverVatConditionId, result.Voucher.CurrencyId, result.Voucher.TotalAmount)
            .Should().Be((13, 1, 99, 5, "PES", 150L));
        result.Voucher.AssociatedVouchers.Should().Equal(_associatedOriginal, _associatedOriginal with { Number = 2 });
        result.Amounts.SentTotal.Should().Be(150);
    }

    [Fact]
    public void SeveralOriginals_CeilingIsTheSumOfTheirTotals()
    {
        var (first, second) = Pair();

        DeriveMany(200, first, second).Amounts.SentTotal.Should().Be(200);
        Fails(() => DeriveMany(201, first, second)).Message.Should().Contain("greater than the sum of the originals");
    }

    public static TheoryData<string, Func<WsfeVoucherInfo, WsfeVoucherInfo>> Disagreements => new()
    {
        { "documentNumber", o => o with { DocumentNumber = "20123456789" } },
        { "receiverVatConditionId", o => o with { ReceiverVatConditionId = 1 } },
        { "currencyId", o => o with { CurrencyId = "DOL", ExchangeRate = 1200m } },
        { "voucherType", o => o with { VoucherType = 1 } },
        { "concept", o => o with { Concept = 3, ServiceStartDate = new DateOnly(2026, 9, 1), ServiceEndDate = new DateOnly(2026, 9, 4), PaymentDueDate = new DateOnly(2026, 9, 5) } },
    };

    [Theory]
    [MemberData(nameof(Disagreements))]
    public void SeveralOriginals_ThatDisagreeOnAnInheritedField_AreRejected(string field, Func<WsfeVoucherInfo, WsfeVoucherInfo> change)
    {
        var (first, second) = Pair();

        var error = Fails(() => DeriveMany(50, first, change(second)));

        error.Code.Should().Be(ArcaValidationCodes.InvalidValue);
        error.Message.Should().Be($"issueCreditNote cannot proceed: the originals disagree on {field}, which the note inherits from them.");
    }

    [Fact]
    public void SeveralOriginals_FromDifferentSalesPoints_NeedTheNoteSalesPointFromTheCaller()
    {
        var (first, second) = Pair();
        var elsewhere = second with { SalesPoint = 4 };

        Fails(() => DeriveMany(50, first, elsewhere)).Message.Should().Contain("disagree on salesPoint");
        DeriveMany(50, first, elsewhere, salesPoint: 9).Voucher.SalesPoint.Should().Be(9);
    }

    // --- Notas de débito contra notas de crédito ------------------------------------------------------------------------------------------

    private static readonly VoucherCoordinates[] _debitTargets =
    [
        new(1, VoucherType.CreditNoteA, 1),
        new(1, VoucherType.DebitNoteA, 2),
        new(1, VoucherType.InvoiceA, 3),
    ];

    [Fact]
    public void DebitNote_MixesInvoiceDebitAndCreditOriginalsOfOneFamily()
    {
        var note = Debit(NoteLines.FromItems([LineItem.NetWithVat(20_000, VatRate.TwentyOne)]), _debitTargets);
        var originals = _debitTargets.Select(t => NoteOriginals.ClassA() with { VoucherType = (int)t.VoucherType, VoucherNumber = t.Number }).ToList();

        var result = NoteDerivation.DerivePartial(originals, note, _today);

        result.Voucher.VoucherType.Should().Be(2);
        result.Voucher.AssociatedVouchers.Should().Equal(_debitTargets.Select(t => new WsfeAssociatedVoucher((int)t.VoucherType, 1, t.Number, null, NoteOriginals.OriginalDate)));
    }

    [Fact]
    public void DebitNote_RejectsOriginalsOfDifferentOrdinaryClasses()
    {
        VoucherCoordinates[] targets = [new(1, VoucherType.CreditNoteA, 1), new(1, VoucherType.CreditNoteC, 2)];
        var note = Debit(NoteLines.FromItems([LineItem.Plain(50)]), targets);

        Fails(() => NoteDerivation.DerivePartial([NoteOriginals.ClassA() with { VoucherType = 3 }, NoteOriginals.ClassC() with { VoucherType = 13, VoucherNumber = 2 }], note, _today))
            .Message.Should().Contain("disagree on voucherType");
    }

    private static NoteInput Raw(StoreOperation kind) =>
        new(kind, [_target], null, _today, null, null, null, NoteLines.FromItems([LineItem.Plain(40)]));

    [Theory]
    [InlineData(3)]
    [InlineData(8)]
    [InlineData(13)]
    [InlineData(53)]
    [InlineData(203)]
    [InlineData(208)]
    [InlineData(213)]
    public void CreditNote_AgainstACreditNoteOriginal_IsUnsupported(int voucherType) =>
        Fails(() => NoteDerivation.DerivePartial([NoteOriginals.ClassA() with { VoucherType = voucherType }], Raw(StoreOperation.CreditNote), _today))
            .Message.Should().Contain("original must be an invoice or debit note");

    [Theory]
    [InlineData(53)]
    [InlineData(203)]
    [InlineData(208)]
    [InlineData(213)]
    public void DebitNote_AgainstANonOrdinaryCreditNoteOriginal_IsUnsupported(int voucherType) =>
        Fails(() => NoteDerivation.DerivePartial([NoteOriginals.ClassA() with { VoucherType = voucherType }], Raw(StoreOperation.DebitNote), _today))
            .Message.Should().Contain("original must be an invoice or debit note");

    [Theory]
    [InlineData(201)]
    [InlineData(206)]
    [InlineData(211)]
    public void FceOriginals_AreRejectedUntilPhaseNine(int voucherType) =>
        Fails(() => NoteDerivation.DerivePartial([NoteOriginals.ClassA() with { VoucherType = voucherType }], Raw(StoreOperation.CreditNote), _today))
            .Message.Should().Contain("FCE");

    [Fact]
    public void Original_OfAnUnknownType_IsUnsupported() =>
        Fails(() => NoteDerivation.DerivePartial([NoteOriginals.ClassA() with { VoucherType = 19 }], Raw(StoreOperation.CreditNote), _today))
            .Field.Should().Be("voucherType");

    [Fact]
    public void Original_WithPartOfTheUnidentifiedReceiverDocument_IsTheUnidentifiedReceiver()
    {
        // WSMTXCA omite el documento de un receptor sin identificar o repite una parte del 99/0 de ARCA.
        foreach (var original in new[] { NoteOriginals.ClassC() with { DocumentType = null, DocumentNumber = null }, NoteOriginals.ClassC() with { DocumentType = 99, DocumentNumber = null }, NoteOriginals.ClassC() with { DocumentType = null, DocumentNumber = "0" } })
        {
            var voucher = DeriveFull(original, FullNote()).Voucher;

            (voucher.DocumentType, voucher.DocumentNumber).Should().Be((99, 0L));
        }

        Fails(() => DeriveFull(NoteOriginals.ClassC() with { DocumentType = 80, DocumentNumber = null }, FullNote())).Message.Should().Contain("documentNumber");
    }

    // --- Por período ----------------------------------------------------------------------------------------------------------------------

    private static PeriodNoteRequest Period(IssueRequest? invoice = null, DateOnly? from = null, DateOnly? to = null) => new()
    {
        Invoice = invoice ?? new IssueRequest { Issuer = IssuerCondition.Monotributo, SalesPoint = 1, To = Receiver.FinalConsumer(), Items = [LineItem.Plain(1_000)], Date = _today },
        Period = new AssociatedPeriod(from ?? new DateOnly(2026, 8, 1), to ?? new DateOnly(2026, 8, 31)),
    };

    private static StoreOperation Kind(bool credit) => credit ? StoreOperation.CreditNote : StoreOperation.DebitNote;

    [Theory]
    [InlineData(true, 13)]
    [InlineData(false, 12)]
    public void PeriodNote_IsAnInvoiceWithTheNoteTypeAndThePeriod(bool credit, int type)
    {
        var result = NoteDerivation.DerivePeriod(Kind(credit), Period(), _today);

        result.VoucherClass.Should().Be(VoucherClass.C);
        result.Voucher.VoucherType.Should().Be(type);
        result.Voucher.AssociatedPeriod.Should().Be(new WsfePeriod(new DateOnly(2026, 8, 1), new DateOnly(2026, 8, 31)));
        result.Voucher.AssociatedVouchers.Should().BeNull();
        result.Voucher.TotalAmount.Should().Be(1_000);
        FluentActions.Invoking(() => WsfeVoucherValidator.Validate(result.Voucher)).Should().NotThrow();
    }

    [Theory]
    [InlineData(true, 8)]
    [InlineData(false, 7)]
    public void PeriodNote_UsesTheClassOfTheDerivedInvoice(bool credit, int type)
    {
        var invoice = new IssueRequest { Issuer = IssuerCondition.RegisteredTaxpayer, SalesPoint = 1, To = Receiver.FinalConsumer(), Items = [LineItem.NetWithVat(1_000, VatRate.TwentyOne)], Date = _today };

        NoteDerivation.DerivePeriod(Kind(credit), Period(invoice), _today).Voucher.VoucherType.Should().Be(type);
    }

    [Fact]
    public void PeriodNote_OfALegendInvoice_UsesTheLegendNoteTypes()
    {
        var invoice = new IssueRequest
        {
            Issuer = IssuerCondition.RegisteredTaxpayer,
            SalesPoint = 1,
            To = Receiver.Registered(RegisteredCondition.RegisteredTaxpayer, 20_123_456_789),
            Items = [LineItem.NetWithVat(1_000, VatRate.TwentyOne)],
            Date = _today,
            Family = InvoiceFamily.RetentionLegend,
        };

        NoteDerivation.DerivePeriod(StoreOperation.CreditNote, Period(invoice), _today).Voucher.VoucherType.Should().Be(53);
        NoteDerivation.DerivePeriod(StoreOperation.DebitNote, Period(invoice), _today).Voucher.VoucherType.Should().Be(52);
    }

    [Fact]
    public void PeriodNote_RejectsAReversedPeriodAndFceInvoices()
    {
        var reversed = Fails(() => NoteDerivation.DerivePeriod(StoreOperation.CreditNote, Period(from: new DateOnly(2026, 9, 30), to: new DateOnly(2026, 9, 1)), _today));
        (reversed.Code, reversed.Field, reversed.Message).Should().Be((ArcaValidationCodes.InvalidValue, "associatedPeriod", "Associated period starts after its end"));

        var fce = Period() with { Invoice = Period().Invoice with { Family = InvoiceFamily.Fce } };
        var error = Fails(() => NoteDerivation.DerivePeriod(StoreOperation.DebitNote, fce, _today));
        (error.Field, error.Message).Should().Be(("associatedPeriod", "FCE notes require an associated invoice"));
    }

    [Fact]
    public void PeriodNote_StillValidatesTheInvoiceInput() =>
        Fails(() => NoteDerivation.DerivePeriod(StoreOperation.CreditNote, Period(Period().Invoice with { SalesPoint = 0 }), _today)).Field.Should().Be("salesPoint");

    // --- Mapeo de la consulta ------------------------------------------------------------------------------------------------------------

    [Fact]
    public void Mapper_MarksTheExtensionsItCouldNotDecode()
    {
        XNamespace ns = WsfeHarness.Namespace;
        var resultGet = new XElement(
            ns + "ResultGet",
            new XElement(ns + "CbteDesde", 1),
            new XElement(ns + "Tributos", new XElement(ns + "Tributo", new XElement(ns + "Id", 2))),
            new XElement(ns + "Opcionales", new XElement(ns + "Opcional", new XElement(ns + "Id", "5"), new XElement(ns + "Valor", "x"))),
            new XElement(ns + "PeriodoAsoc", new XElement(ns + "FchDesde", "garbage")));

        var info = WsfeResponseMapper.Voucher(resultGet)!;

        info.Undecoded.Should().BeEquivalentTo(["taxes", "associatedPeriod"]);
        info.OptionalFields.Should().Equal(new WsfeOptionalField("5", "x"));
    }
}
