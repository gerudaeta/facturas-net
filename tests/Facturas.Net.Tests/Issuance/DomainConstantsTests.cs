using AwesomeAssertions;

namespace Facturas.Net.Tests.Issuance;

public class DomainConstantsTests
{
    [Fact]
    public void ValidationException_CarriesCodeFieldExpectedAndWindow()
    {
        var window = (new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 11));
        var error = new ArcaValidationException(
            ArcaValidationCodes.DateOutsideWindow, "date must be inside the window.", "date", "a date in the window", window);

        error.Should().BeAssignableTo<ArcaException>();
        error.Code.Should().Be("ARCA_INPUT_DATE_OUTSIDE_WINDOW");
        error.Field.Should().Be("date");
        error.Expected.Should().Be("a date in the window");
        error.Window.Should().Be(window);
        error.Message.Should().Be("date must be inside the window.");
    }

    [Fact]
    public void ValidationException_OptionalPartsDefaultToNull()
    {
        var error = new ArcaValidationException(ArcaValidationCodes.InvalidValue, "Invalid items");

        error.Field.Should().BeNull();
        error.Expected.Should().BeNull();
        error.Window.Should().BeNull();
    }

    [Fact]
    public void ValidationCodes_MatchTheOriginalSdk()
    {
        ArcaValidationCodes.InvalidValue.Should().Be("ARCA_INPUT_INVALID_VALUE");
        ArcaValidationCodes.MissingField.Should().Be("ARCA_INPUT_MISSING_FIELD");
        ArcaValidationCodes.InvalidAmount.Should().Be("ARCA_INPUT_INVALID_AMOUNT");
        ArcaValidationCodes.AmountPrecision.Should().Be("ARCA_INPUT_AMOUNT_PRECISION");
        ArcaValidationCodes.AmountMismatch.Should().Be("ARCA_INPUT_AMOUNT_MISMATCH");
        ArcaValidationCodes.InvalidExchangeRate.Should().Be("ARCA_INPUT_INVALID_EXCHANGE_RATE");
        ArcaValidationCodes.InvalidDate.Should().Be("ARCA_INPUT_INVALID_DATE");
        ArcaValidationCodes.DateOutsideWindow.Should().Be("ARCA_INPUT_DATE_OUTSIDE_WINDOW");
        ArcaValidationCodes.IdempotencyMismatch.Should().Be("ARCA_INPUT_IDEMPOTENCY_MISMATCH");
        ArcaValidationCodes.ReservationNotFound.Should().Be("ARCA_INPUT_RESERVATION_NOT_FOUND");
    }

    public static TheoryData<VoucherType, int> VoucherTypeIds => new()
    {
        { VoucherType.InvoiceA, 1 }, { VoucherType.DebitNoteA, 2 }, { VoucherType.CreditNoteA, 3 },
        { VoucherType.InvoiceB, 6 }, { VoucherType.DebitNoteB, 7 }, { VoucherType.CreditNoteB, 8 },
        { VoucherType.InvoiceC, 11 }, { VoucherType.DebitNoteC, 12 }, { VoucherType.CreditNoteC, 13 },
        { VoucherType.ExportInvoiceE, 19 }, { VoucherType.ExportDebitNoteE, 20 }, { VoucherType.ExportCreditNoteE, 21 },
        { VoucherType.InvoiceARetentionLegend, 51 }, { VoucherType.DebitNoteARetentionLegend, 52 }, { VoucherType.CreditNoteARetentionLegend, 53 },
        { VoucherType.FceInvoiceA, 201 }, { VoucherType.FceDebitNoteA, 202 }, { VoucherType.FceCreditNoteA, 203 },
        { VoucherType.FceInvoiceB, 206 }, { VoucherType.FceDebitNoteB, 207 }, { VoucherType.FceCreditNoteB, 208 },
        { VoucherType.FceInvoiceC, 211 }, { VoucherType.FceDebitNoteC, 212 }, { VoucherType.FceCreditNoteC, 213 },
    };

    [Theory]
    [MemberData(nameof(VoucherTypeIds))]
    public void VoucherType_UsesTheArcaId(VoucherType type, int id) => ((int)type).Should().Be(id);

    [Fact]
    public void DocumentTypes_UseTheArcaIds()
    {
        ((int)DocumentType.Cuit).Should().Be(80);
        ((int)DocumentType.Dni).Should().Be(96);
        ((int)DocumentType.FinalConsumer).Should().Be(99);
    }

    public static TheoryData<ReceiverVatCondition, int> ReceiverConditionIds => new()
    {
        { ReceiverVatCondition.RegisteredTaxpayer, 1 }, { ReceiverVatCondition.Exempt, 4 },
        { ReceiverVatCondition.FinalConsumer, 5 }, { ReceiverVatCondition.Monotributo, 6 },
        { ReceiverVatCondition.UncategorizedSubject, 7 }, { ReceiverVatCondition.ForeignSupplier, 8 },
        { ReceiverVatCondition.ForeignCustomer, 9 }, { ReceiverVatCondition.LiberatedLaw19640, 10 },
        { ReceiverVatCondition.SocialMonotributo, 13 }, { ReceiverVatCondition.NotSubjectToVat, 15 },
        { ReceiverVatCondition.PromotedIndependentMonotributo, 16 },
    };

    [Theory]
    [MemberData(nameof(ReceiverConditionIds))]
    public void ReceiverVatCondition_UsesTheArcaId(ReceiverVatCondition condition, int id) => ((int)condition).Should().Be(id);

    [Fact]
    public void IssuerConditions_UseTheArcaIds()
    {
        ((int)IssuerCondition.RegisteredTaxpayer).Should().Be(1);
        ((int)IssuerCondition.Monotributo).Should().Be(6);
        ((int)IssuerCondition.Exempt).Should().Be(4);
        ((int)IssuerCondition.NotSubjectToVat).Should().Be(15);
    }

    [Fact]
    public void Concepts_UseTheArcaIds()
    {
        ((int)Concept.Products).Should().Be(1);
        ((int)Concept.Services).Should().Be(2);
        ((int)Concept.ProductsAndServices).Should().Be(3);
    }

    [Fact]
    public void VatRates_UseTheArcaIdsAndKeepExemptAndUntaxedApart()
    {
        ((int)VatRate.Zero).Should().Be(3);
        ((int)VatRate.TenAndHalf).Should().Be(4);
        ((int)VatRate.TwentyOne).Should().Be(5);
        ((int)VatRate.TwentySeven).Should().Be(6);
        ((int)VatRate.Five).Should().Be(8);
        ((int)VatRate.TwoAndHalf).Should().Be(9);
        Enum.IsDefined(default(VatRate)).Should().BeFalse("the default value must never read as a valid rate");
        new[] { VatRate.Exempt, VatRate.Untaxed }.Select(r => (int)r).Should().OnlyContain(id => id > 9);
    }

    [Fact]
    public void Currencies_MapIsoToArcaIds()
    {
        Currency.Ars.Id.Should().Be("PES");
        Currency.Usd.Id.Should().Be("DOL");
        Currency.FromId("060").Id.Should().Be("060");
    }

    [Theory]
    [InlineData("")]
    [InlineData("PE")]
    [InlineData("PESO")]
    [InlineData("pes")]
    [InlineData("P$S")]
    public void Currency_RejectsInvalidIds(string id)
    {
        var act = () => Currency.FromId(id);

        act.Should().Throw<ArcaValidationException>()
            .Where(e => e.Code == ArcaValidationCodes.InvalidValue && e.Field == "currency.id");
    }

    [Fact]
    public void FinalConsumerThreshold_IsTenMillionPesosInCents() =>
        FinalConsumerIdentification.ThresholdCents.Should().Be(1_000_000_000L);
}
