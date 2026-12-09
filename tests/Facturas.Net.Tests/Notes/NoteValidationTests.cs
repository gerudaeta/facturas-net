using AwesomeAssertions;
using Facturas.Net.Internal;

namespace Facturas.Net.Tests.Notes;

/// <summary>Validación sin I/O del input de una nota (<c>assertCreditNoteInput</c> del SDK original), con sus códigos, campos y mensajes.</summary>
public class NoteValidationTests
{
    private static readonly VoucherCoordinates _target = new(1, VoucherType.InvoiceC, 1);

    private static CreditNoteRequest Credit(NoteMode? mode = null) => new() { For = [_target], Mode = mode ?? NoteMode.FromItems([LineItem.Plain(40)]) };

    private static ArcaValidationException Fails(Action act) => FluentActions.Invoking(act).Should().Throw<ArcaValidationException>().Which;

    [Fact]
    public void ValidInput_IsCopiedSoLaterMutationsDoNotReachTheNote()
    {
        List<LineItem> items = [LineItem.Plain(40)];
        List<VoucherCoordinates> targets = [_target];
        var request = new CreditNoteRequest { For = targets, Mode = NoteMode.FromItems(items, 40) };

        var note = NoteValidation.Validate(request);
        items[0] = LineItem.Plain(41);
        targets.Add(_target with { Number = 2 });

        note.For.Should().Equal(_target);
        note.Kind.Should().Be(StoreOperation.CreditNote);
        note.Lines.Should().BeOfType<NoteLines.ByItems>().Which.Items.Should().Equal(LineItem.Plain(40));
    }

    [Fact]
    public void Debit_IsTheSameInputWithTheDebitKind()
    {
        var note = NoteValidation.Validate(new DebitNoteRequest { For = [_target], Mode = NoteMode.FromAmounts(new VoucherAmounts { Net = 10, Vat = 0 }, 10) });

        note.Kind.Should().Be(StoreOperation.DebitNote);
        note.Lines.Should().BeOfType<NoteLines.ByAmounts>().Which.Total.Should().Be(10);
    }

    [Fact]
    public void For_WhenEmptyOrNull_IsAMissingField()
    {
        foreach (var targets in new IReadOnlyList<VoucherCoordinates>?[] { [], null })
        {
            var error = Fails(() => NoteValidation.Validate(Credit() with { For = targets! }));

            (error.Code, error.Field).Should().Be((ArcaValidationCodes.MissingField, "input.for"));
            error.Message.Should().StartWith("issueCreditNote requires for");
        }

        Fails(() => NoteValidation.Validate(Credit() with { For = [] })).Expected.Should().Be("a non-empty array of { salesPoint, voucherType, number }");
    }

    [Theory]
    [InlineData(0, 11, 1, "input.for.salesPoint", 99_999)]
    [InlineData(100_000, 11, 1, "input.for.salesPoint", 99_999)]
    [InlineData(1, 0, 1, "input.for.voucherType", 999)]
    [InlineData(1, 1_000, 1, "input.for.voucherType", 999)]
    [InlineData(1, 11, 0, "input.for.number", 99_999_999)]
    [InlineData(1, 11, 100_000_000, "input.for.number", 99_999_999)]
    public void For_OutOfBounds_NamesTheField(int salesPoint, int voucherType, long number, string field, long max)
    {
        var error = Fails(() => NoteValidation.Validate(Credit() with { For = [new VoucherCoordinates(salesPoint, (VoucherType)voucherType, number)] }));

        (error.Code, error.Field).Should().Be((ArcaValidationCodes.InvalidValue, field));
        error.Message.Should().Be($"issueCreditNote requires {field} to be an integer from 1 through {max}.");
    }

    [Fact]
    public void For_WithSeveralOriginals_NamesTheOffendingEntry()
    {
        var error = Fails(() => NoteValidation.Validate(Credit() with { For = [_target, _target with { VoucherType = VoucherType.CreditNoteC, Number = 2 }] }));

        (error.Code, error.Field).Should().Be((ArcaValidationCodes.InvalidValue, "input.for[1].voucherType"));
        error.Expected.Should().Be("a supported invoice or debit note");
    }

    [Theory]
    [InlineData(VoucherType.CreditNoteA)]
    [InlineData(VoucherType.CreditNoteB)]
    [InlineData(VoucherType.CreditNoteC)]
    [InlineData(VoucherType.CreditNoteARetentionLegend)]
    [InlineData(VoucherType.FceCreditNoteA)]
    [InlineData(VoucherType.ExportInvoiceE)]
    public void CreditNote_RejectsCreditNoteAndUnsupportedOriginals(VoucherType type)
    {
        var error = Fails(() => NoteValidation.Validate(Credit() with { For = [_target with { VoucherType = type }] }));

        (error.Code, error.Field).Should().Be((ArcaValidationCodes.InvalidValue, "input.for.voucherType"));
        error.Message.Should().Be("issueCreditNote requires an authorized original in a supported family in for.voucherType.");
    }

    [Theory]
    [InlineData(VoucherType.CreditNoteA)]
    [InlineData(VoucherType.CreditNoteB)]
    [InlineData(VoucherType.CreditNoteC)]
    public void DebitNote_AcceptsOrdinaryCreditNoteOriginals(VoucherType type) =>
        NoteValidation.Validate(new DebitNoteRequest { For = [_target with { VoucherType = type }], Mode = NoteMode.FromItems([LineItem.Plain(1)]) }).For.Should().ContainSingle();

    [Theory]
    [InlineData(VoucherType.CreditNoteARetentionLegend)]
    [InlineData(VoucherType.FceCreditNoteA)]
    [InlineData(VoucherType.FceCreditNoteB)]
    [InlineData(VoucherType.FceCreditNoteC)]
    public void DebitNote_RejectsTheOtherCreditNoteOriginals(VoucherType type)
    {
        var error = Fails(() => NoteValidation.Validate(new DebitNoteRequest { For = [_target with { VoucherType = type }], Mode = NoteMode.FromItems([LineItem.Plain(1)]) }));

        error.Message.Should().Be("issueDebitNote requires an authorized original in a supported family in for.voucherType.");
        error.Expected.Should().Be("a supported invoice or debit note, or an ordinary credit note (3, 8, 13)");
    }

    [Theory]
    [InlineData(VoucherType.FceInvoiceA)]
    [InlineData(VoucherType.FceDebitNoteB)]
    [InlineData(VoucherType.FceInvoiceC)]
    public void FceOriginals_AreRejectedBeforeAnyLookupUntilPhaseNine(VoucherType type)
    {
        var error = Fails(() => NoteValidation.Validate(Credit() with { For = [_target with { VoucherType = type }] }));

        (error.Code, error.Field).Should().Be((ArcaValidationCodes.InvalidValue, "input.for.voucherType"));
        error.Message.Should().Contain("FCE");
    }

    [Fact]
    public void For_WithRepeatedOriginals_IsRejectedAtTheSecondOne()
    {
        var error = Fails(() => NoteValidation.Validate(Credit() with { For = [_target, _target] }));

        (error.Code, error.Field, error.Expected).Should().Be((ArcaValidationCodes.InvalidValue, "input.for[1]", "unique voucher coordinates"));
        error.Message.Should().Be("issueCreditNote requires each original in for to be unique.");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100_000)]
    public void SalesPoint_OutOfBounds_IsRejected(int salesPoint) =>
        Fails(() => NoteValidation.Validate(Credit() with { SalesPoint = salesPoint })).Field.Should().Be("input.salesPoint");

    [Fact]
    public void ReceiverCondition_MustBeAKnownOne()
    {
        var error = Fails(() => NoteValidation.Validate(Credit() with { To = (ReceiverVatCondition)999 }));

        (error.Code, error.Message).Should().Be((ArcaValidationCodes.InvalidValue, "issueCreditNote cannot proceed: to.condition must be a supported receiver condition."));
        NoteValidation.Validate(Credit() with { To = ReceiverVatCondition.FinalConsumer }).To.Should().Be(ReceiverVatCondition.FinalConsumer);
    }

    [Fact]
    public void FullNote_TakesNoTributesAndOnlyOneOriginal()
    {
        var withTaxes = Fails(() => NoteValidation.Validate(Credit(NoteMode.All) with { Taxes = [new Tribute(2, 100, 3m, 3)] }));
        (withTaxes.Code, withTaxes.Field, withTaxes.Expected).Should().Be((ArcaValidationCodes.InvalidValue, "input.total", "no total when all is true"));
        withTaxes.Message.Should().Be("issueCreditNote takes total only with items; all: true credits the original's own total.");

        var several = Fails(() => NoteValidation.Validate(Credit(NoteMode.All) with { For = [_target, _target with { Number = 2 }] }));
        (several.Code, several.Field).Should().Be((ArcaValidationCodes.InvalidValue, "input.all"));
        several.Message.Should().Contain("no single total");

        var note = NoteValidation.Validate(Credit(NoteMode.All) with { OptionalFields = [new WsfeOptionalField("5", "x")] });
        note.Lines.Should().BeNull();
        note.OptionalFields.Should().Equal(new WsfeOptionalField("5", "x"));
    }

    [Fact]
    public void PartialNote_WithoutItems_IsRejectedAndEmptyItemsFailInTheAmountPipeline()
    {
        var error = Fails(() => NoteValidation.Validate(Credit(new NoteLines.ByItems(null!))));
        (error.Code, error.Field, error.Expected).Should().Be((ArcaValidationCodes.InvalidValue, "input.items", "a non-empty array of items"));
        error.Message.Should().Be("issueCreditNote requires items to be a non-empty array of items.");

        NoteValidation.Validate(Credit(NoteMode.FromItems([]))).Lines.Should().NotBeNull();
    }

    [Theory]
    [InlineData("taxes.id")]
    [InlineData("optionalFields")]
    public void TributesAndOptionalFields_AreValidatedFirst(string field)
    {
        var request = field == "taxes.id"
            ? Credit() with { Taxes = [new Tribute(0, 1, 1m, 1)] }
            : Credit() with { OptionalFields = [new WsfeOptionalField("x", "1")] };

        Fails(() => NoteValidation.Validate(request with { For = [] })).Field.Should().Be(field);
    }

    [Fact]
    public void Validate_RejectsNullRequests()
    {
        FluentActions.Invoking(() => NoteValidation.Validate((CreditNoteRequest)null!)).Should().Throw<ArgumentNullException>();
        FluentActions.Invoking(() => NoteValidation.Validate((DebitNoteRequest)null!)).Should().Throw<ArgumentNullException>();
    }
}
