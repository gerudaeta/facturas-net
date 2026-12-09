using AwesomeAssertions;
using Facturas.Net.Internal;
using Facturas.Net.Tests.Support;

namespace Facturas.Net.Tests.Notes;

/// <summary>Notas sobre facturas FCE MiPyME: <c>vouchers-credit-note.test.ts</c> (~1104-1312) y los casos de nota de <c>issuance-complete.test.ts</c> del SDK original.</summary>
public class FceNoteTests
{
    private const string Cbu = "1234567890123456789012";
    private static readonly DateOnly _today = NoteOriginals.NoteDay;
    private static readonly WsfeOptionalField _annulmentNo = new("22", "N");

    private static ArcaValidationException Fails(Action act) => FluentActions.Invoking(act).Should().Throw<ArcaValidationException>().Which;

    private static VoucherCoordinates Target(VoucherType type, long number = 1) => new(1, type, number);

    // La encoding de la anulación: la opción tipada o el opcional 22.
    public static TheoryData<string> Encodings => new() { "fce", "optional" };

    private static (FceOptions? Fce, IReadOnlyList<WsfeOptionalField>? Optional) Encode(string encoding, bool annulment) =>
        encoding == "fce"
            ? (new FceOptions { Annulment = annulment }, null)
            : (null, [new WsfeOptionalField("22", annulment ? "S" : "N")]);

    private static WsfeVoucherInfo Original(VoucherType type, Concept concept = Concept.Products, long number = 1)
    {
        var monotributo = type == VoucherType.FceInvoiceC;
        var request = new IssueRequest
        {
            Issuer = monotributo ? IssuerCondition.Monotributo : IssuerCondition.RegisteredTaxpayer,
            SalesPoint = 1,
            Date = NoteOriginals.OriginalDate,
            Family = InvoiceFamily.Fce,
            To = type == VoucherType.FceInvoiceB
                ? Receiver.Registered(RegisteredCondition.Exempt, 20_123_456_789)
                : Receiver.Registered(monotributo ? RegisteredCondition.Monotributo : RegisteredCondition.RegisteredTaxpayer, 20_123_456_789),
            Items = monotributo ? [LineItem.Plain(12_100)] : [LineItem.NetWithVat(10_000, VatRate.TwentyOne)],
            Fce = new FceOptions { Cbu = Cbu },
            DueDate = concept == Concept.Products ? new DateOnly(2026, 9, 30) : null,
            Concept = concept == Concept.Products ? null : concept,
            Service = concept == Concept.Products ? null : new ServicePeriod(new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 4), new DateOnly(2026, 9, 4)),
        };
        return NoteOriginals.From(request, number);
    }

    private static NoteInput Credit(VoucherType original, NoteMode mode, FceOptions? fce, IReadOnlyList<WsfeOptionalField>? optional = null, params long[] numbers) =>
        NoteValidation.Validate(new CreditNoteRequest
        {
            For = numbers.Length == 0 ? [Target(original)] : [.. numbers.Select(n => Target(original, n))],
            Mode = mode,
            Date = _today,
            Fce = fce,
            OptionalFields = optional,
        });

    private static NoteLines ItemsFor(VoucherType type) =>
        NoteMode.FromItems(type == VoucherType.FceInvoiceC ? [LineItem.Plain(6_050)] : [LineItem.NetWithVat(5_000, VatRate.TwentyOne)]);

    // --- Originales aceptados y anulación --------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(VoucherType.FceInvoiceA)]
    [InlineData(VoucherType.FceDebitNoteA)]
    [InlineData(VoucherType.FceInvoiceB)]
    [InlineData(VoucherType.FceDebitNoteB)]
    [InlineData(VoucherType.FceInvoiceC)]
    [InlineData(VoucherType.FceDebitNoteC)]
    public void FceInvoicesAndDebitNotes_AreAcceptedAsOriginals(VoucherType type)
    {
        NoteValidation.Validate(new CreditNoteRequest { For = [Target(type)], Mode = NoteMode.All, Fce = new FceOptions { Annulment = true } }).For.Should().ContainSingle();
        NoteValidation.Validate(new DebitNoteRequest { For = [Target(type)], Mode = NoteMode.FromItems([LineItem.Plain(1)]), Fce = new FceOptions { Annulment = true } }).For.Should().ContainSingle();
    }

    [Theory]
    [InlineData(false, "S", "FCE annulment conflicts between fce and optionalFields.")]
    [InlineData(true, "N", "FCE annulment conflicts between fce and optionalFields.")]
    [InlineData(false, "N", "FCE annulment is duplicated in fce and optionalFields.")]
    public void DuplicatedOrConflictingAnnulment_IsRejectedBeforeAnyLookup(bool annulment, string value, string message)
    {
        var error = Fails(() => NoteValidation.Validate(new CreditNoteRequest
        {
            For = [Target(VoucherType.FceInvoiceA)],
            Mode = NoteMode.All,
            Fce = new FceOptions { Annulment = annulment },
            OptionalFields = [new WsfeOptionalField("22", value)],
        }));

        (error.Code, error.Field, error.Message).Should().Be((ArcaValidationCodes.InvalidValue, "fce.annulment", message));
    }

    [Fact]
    public void AnnulmentOptional_MoreThanOnceOrNotSOrN_IsRejected()
    {
        var many = Fails(() => NoteValidation.Validate(new CreditNoteRequest { For = [Target(VoucherType.FceInvoiceA)], Mode = NoteMode.All, OptionalFields = [new("22", "S"), new("22", "N")] }));
        var invalid = Fails(() => NoteValidation.Validate(new CreditNoteRequest { For = [Target(VoucherType.FceInvoiceA)], Mode = NoteMode.All, OptionalFields = [new("22", "X")] }));

        many.Field.Should().Be("optionalFields");
        invalid.Field.Should().Be("fce.annulment");
    }

    [Fact]
    public void FceOptions_AreValidatedLikeInAnInvoice() =>
        Fails(() => NoteValidation.Validate(new CreditNoteRequest { For = [Target(VoucherType.FceInvoiceA)], Mode = NoteMode.All, Fce = new FceOptions { Cbu = "1" } })).Field.Should().Be("fce.cbu");

    // --- Asociaciones (validateFceAssociations) --------------------------------------------------------------------------------------------

    private static NoteInput Association(string encoding, bool annulment, VoucherType type, params long[] numbers)
    {
        var (fce, optional) = Encode(encoding, annulment);
        return Credit(type, NoteMode.FromItems([LineItem.Plain(1)]), fce, optional, numbers);
    }

    [Theory]
    [InlineData("fce", IssuanceService.Wsfe)]
    [InlineData("optional", IssuanceService.Wsfe)]
    public void NonAnnulment_WithSeveralOriginals_IsRejected(string encoding, IssuanceService service)
    {
        var error = Fails(() => NoteValidation.ValidateFceAssociations(Association(encoding, false, VoucherType.FceInvoiceA, 1, 2), service));

        (error.Code, error.Field, error.Expected, error.Message).Should().Be(
            (ArcaValidationCodes.InvalidValue, "input.for", "one FCE original", "Non-annulment FCE notes require exactly one associated invoice."));
    }

    [Fact]
    public void Wsmtxca_WithSeveralOriginals_IsRejectedEvenForAnAnnulment()
    {
        var error = Fails(() => NoteValidation.ValidateFceAssociations(Association("fce", true, VoucherType.FceInvoiceA, 1, 2), IssuanceService.Wsmtxca));

        (error.Field, error.Expected, error.Message).Should().Be(("input.for", "one FCE original", "WSMTXCA FCE notes require exactly one associated original."));
    }

    [Theory]
    [MemberData(nameof(Encodings))]
    public void NonAnnulment_AgainstAnFceDebitNote_RequiresAnInvoice(string encoding)
    {
        var error = Fails(() => NoteValidation.ValidateFceAssociations(Association(encoding, false, VoucherType.FceDebitNoteA), IssuanceService.Wsfe));

        (error.Code, error.Field, error.Expected, error.Message).Should().Be(
            (ArcaValidationCodes.InvalidValue, "input.for.voucherType", "an FCE invoice type", "Non-annulment FCE notes must be associated to an FCE invoice."));
    }

    [Theory]
    [MemberData(nameof(Encodings))]
    public void Annulment_AllowsSeveralOriginalsOnWsfeAndAnyFceType(string encoding)
    {
        NoteValidation.ValidateFceAssociations(Association(encoding, true, VoucherType.FceInvoiceA, 1, 2), IssuanceService.Wsfe);
        NoteValidation.ValidateFceAssociations(Association(encoding, true, VoucherType.FceDebitNoteA), IssuanceService.Wsmtxca);
        NoteValidation.ValidateFceAssociations(Association(encoding, false, VoucherType.FceInvoiceA), IssuanceService.Wsmtxca);
    }

    [Fact]
    public void OrdinaryOriginals_AreNotSubjectToTheFceRules()
    {
        var note = NoteValidation.Validate(new CreditNoteRequest { For = [Target(VoucherType.InvoiceC, 1), Target(VoucherType.InvoiceC, 2)], Mode = NoteMode.FromItems([LineItem.Plain(1)]) });

        NoteValidation.ValidateFceAssociations(note, IssuanceService.Wsmtxca);
    }

    // --- Derivación -------------------------------------------------------------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(Encodings))]
    public void FullNote_WithoutAnnulment_CarriesOptional22AndNoDueDate(string encoding)
    {
        var (fce, optional) = Encode(encoding, false);

        var voucher = NoteDerivation.DeriveFull(Original(VoucherType.FceInvoiceA), Credit(VoucherType.FceInvoiceA, NoteMode.All, fce, optional), _today).Voucher;

        (voucher.VoucherType, voucher.PaymentDueDate).Should().Be(((int)VoucherType.FceCreditNoteA, (DateOnly?)null));
        voucher.OptionalFields.Should().Equal(_annulmentNo);
    }

    [Fact]
    public void Annulment_CarriesOptional22SAndInheritsTheDueDate()
    {
        var original = Original(VoucherType.FceInvoiceB, Concept.Services);

        var voucher = NoteDerivation.DerivePartial([original], Credit(VoucherType.FceInvoiceB, ItemsFor(VoucherType.FceInvoiceB), new FceOptions { Annulment = true }), _today).Voucher;

        voucher.OptionalFields.Should().Equal(new WsfeOptionalField("22", "S"));
        voucher.PaymentDueDate.Should().Be(NoteOriginals.OriginalDate.AddDays(1));
        voucher.ServiceStartDate.Should().Be(new DateOnly(2026, 9, 1));
    }

    [Fact]
    public void Fce_IsAppendedAfterTheInputOptionals()
    {
        var voucher = NoteDerivation.DeriveFull(
            Original(VoucherType.FceInvoiceA),
            Credit(VoucherType.FceInvoiceA, NoteMode.All, new FceOptions { Annulment = false, Reference = "nota 1" }, [new WsfeOptionalField("5", "x")]),
            _today).Voucher;

        voucher.OptionalFields.Should().Equal(new WsfeOptionalField("5", "x"), _annulmentNo, new WsfeOptionalField("23", "nota 1"));
    }

    [Fact]
    public void FceNote_WithoutExplicitAnnulment_FailsEvenForAFullNote()
    {
        var full = Fails(() => NoteDerivation.DeriveFull(Original(VoucherType.FceInvoiceA), Credit(VoucherType.FceInvoiceA, NoteMode.All, null), _today));
        var partial = Fails(() => NoteDerivation.DerivePartial([Original(VoucherType.FceInvoiceA)], Credit(VoucherType.FceInvoiceA, ItemsFor(VoucherType.FceInvoiceA), null), _today));

        (full.Code, full.Field).Should().Be((ArcaValidationCodes.InvalidValue, "fce.annulment"));
        partial.Field.Should().Be("fce.annulment");
    }

    [Fact]
    public void FceNote_CannotCarryTheInvoiceFields() =>
        Fails(() => NoteDerivation.DeriveFull(Original(VoucherType.FceInvoiceA), Credit(VoucherType.FceInvoiceA, NoteMode.All, new FceOptions { Annulment = false, Cbu = Cbu }), _today)).Field.Should().Be("fce.annulment");

    [Fact]
    public void Fce_OnAnOrdinaryOriginal_IsRejected() =>
        Fails(() => NoteDerivation.DerivePartial(
            [NoteOriginals.ClassC()],
            NoteValidation.Validate(new CreditNoteRequest { For = [Target(VoucherType.InvoiceC)], Mode = NoteMode.FromItems([LineItem.Plain(40)]), Date = _today, Fce = new FceOptions { Annulment = true } }),
            _today)).Field.Should().Be("fce");

    [Theory]
    [InlineData(VoucherType.FceInvoiceA, 2, "fce")]
    [InlineData(VoucherType.FceInvoiceA, 3, "fce")]
    [InlineData(VoucherType.FceInvoiceA, 2, "optional")]
    [InlineData(VoucherType.FceInvoiceA, 3, "optional")]
    [InlineData(VoucherType.FceInvoiceB, 2, "fce")]
    [InlineData(VoucherType.FceInvoiceB, 3, "optional")]
    [InlineData(VoucherType.FceInvoiceC, 2, "fce")]
    [InlineData(VoucherType.FceInvoiceC, 3, "optional")]
    public void ServiceNotes_WithoutAnnulment_OmitTheDueDateInEveryMode(VoucherType type, int conceptId, string encoding)
    {
        var concept = (Concept)conceptId;
        var original = Original(type, concept);
        var (fce, optional) = Encode(encoding, false);

        foreach (var mode in new[] { "partial", "full", "debit" })
        {
            var voucher = mode switch
            {
                "full" => NoteDerivation.DeriveFull(original, Credit(type, NoteMode.All, fce, optional), _today).Voucher,
                "partial" => NoteDerivation.DerivePartial([original], Credit(type, ItemsFor(type), fce, optional), _today).Voucher,
                _ => NoteDerivation.DerivePartial(
                    [original],
                    NoteValidation.Validate(new DebitNoteRequest { For = [Target(type)], Mode = ItemsFor(type), Date = _today, Fce = fce, OptionalFields = optional }),
                    _today).Voucher,
            };

            voucher.VoucherType.Should().Be((int)type + (mode == "debit" ? 1 : 2));
            (voucher.Concept, voucher.ServiceStartDate, voucher.ServiceEndDate).Should().Be((conceptId, (DateOnly?)new DateOnly(2026, 9, 1), (DateOnly?)new DateOnly(2026, 9, 4)));
            voucher.PaymentDueDate.Should().BeNull();
            voucher.OptionalFields.Should().Equal(_annulmentNo);
            original.PaymentDueDate.Should().Be(new DateOnly(2026, 9, 4));
        }
    }

    [Fact]
    public void SeveralFceOriginals_AssociateEachOneForAnAnnulment()
    {
        var voucher = NoteDerivation.DerivePartial(
            [Original(VoucherType.FceInvoiceA, number: 1), Original(VoucherType.FceInvoiceA, number: 2)],
            Credit(VoucherType.FceInvoiceA, NoteMode.FromItems([LineItem.NetWithVat(10_000, VatRate.TwentyOne)]), new FceOptions { Annulment = true }, null, 1, 2),
            _today).Voucher;

        voucher.VoucherType.Should().Be((int)VoucherType.FceCreditNoteA);
        voucher.AssociatedVouchers!.Select(a => (a.Type, a.Number)).Should().Equal((201, 1L), (201, 2L));
    }

    // --- Por período -----------------------------------------------------------------------------------------------------------------------

    private static PeriodNoteRequest Period(FceOptions? fce) => new()
    {
        Invoice = new IssueRequest
        {
            Issuer = IssuerCondition.RegisteredTaxpayer,
            SalesPoint = 1,
            To = Receiver.Registered(RegisteredCondition.RegisteredTaxpayer, 20_123_456_789),
            Items = [LineItem.NetWithVat(1_000, VatRate.TwentyOne)],
            Date = _today,
            Family = InvoiceFamily.Fce,
            DueDate = new DateOnly(2026, 9, 30),
            Fce = fce,
        },
        Period = new AssociatedPeriod(new DateOnly(2026, 8, 1), new DateOnly(2026, 8, 31)),
    };

    [Fact]
    public void PeriodNote_WithTheFceFamily_IsRejectedAfterDerivingTheInvoice()
    {
        var error = Fails(() => NoteDerivation.DerivePeriod(StoreOperation.CreditNote, Period(new FceOptions { Cbu = Cbu }), _today));
        (error.Code, error.Field, error.Message).Should().Be((ArcaValidationCodes.InvalidValue, "associatedPeriod", "FCE notes require an associated invoice"));

        // Las fallas de la factura derivada ganan, como en el original.
        Fails(() => NoteDerivation.DerivePeriod(StoreOperation.CreditNote, Period(null), _today)).Field.Should().Be("fce.cbu");
    }

    [Fact]
    public void NoteFingerprint_ChangesWithTheFceOptions()
    {
        string Hash(FceOptions? fce) => InputFingerprint.Compute(Credit(VoucherType.FceInvoiceA, NoteMode.All, fce), null, null);

        Hash(new FceOptions { Annulment = true }).Should().NotBe(Hash(new FceOptions { Annulment = false }));
        Hash(null).Should().NotBe(Hash(new FceOptions { Annulment = false }));
    }
}
