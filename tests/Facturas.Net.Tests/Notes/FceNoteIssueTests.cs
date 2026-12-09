using AwesomeAssertions;
using Facturas.Net.Tests.Support;

namespace Facturas.Net.Tests.Notes;

/// <summary>Notas FCE de punta a punta sobre ARCA simulado: <c>taxId</c> del emisor en los comprobantes asociados y reglas de asociación antes de cualquier consulta.</summary>
public sealed class FceNoteIssueTests : IDisposable
{
    private readonly IssueFixture _f = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _f.Dispose();

    private static IssueRequest FceInvoice() => new()
    {
        Issuer = IssuerCondition.RegisteredTaxpayer,
        SalesPoint = IssueFixture.SalesPoint,
        To = Receiver.Registered(RegisteredCondition.RegisteredTaxpayer, 20_123_456_789),
        Items = [LineItem.NetWithVat(10_000, VatRate.TwentyOne)],
        Family = InvoiceFamily.Fce,
        DueDate = new DateOnly(2026, 3, 30),
        Fce = new FceOptions { Cbu = "1234567890123456789012" },
    };

    private async Task<VoucherCoordinates> IssueFceAsync(IssueOptions? options = null)
    {
        _f.Arca.SetLast(IssueFixture.SalesPoint, (int)VoucherType.FceInvoiceA, 40);
        var result = await _f.Client.IssueAsync(FceInvoice(), options, Ct);
        return result.Should().BeOfType<IssueResult.Authorized>().Subject.Voucher.Coordinates;
    }

    [Fact]
    public async Task NonAnnulmentNote_AssociatesTheInvoiceWithTheIssuerTaxId()
    {
        var original = await IssueFceAsync();

        var result = await _f.Client.IssueCreditNoteAsync(
            new CreditNoteRequest { For = [original], Mode = NoteMode.All, Fce = new FceOptions { Annulment = false } },
            new IssueOptions { IncludeRequest = true },
            Ct);

        var authorized = result.Should().BeOfType<IssueResult.Authorized>().Subject;
        authorized.Voucher.Coordinates.VoucherType.Should().Be(VoucherType.FceCreditNoteA);
        result.Request!.AssociatedVouchers.Should().ContainSingle().Which.TaxId.Should().Be(IssueFixture.TaxId);
        result.Request.OptionalFields.Should().Equal(new WsfeOptionalField("22", "N"));
        result.Request.PaymentDueDate.Should().BeNull();
    }

    [Fact]
    public async Task Preview_UsesTheRepresentedTaxIdWhenGiven()
    {
        var original = await IssueFceAsync(new IssueOptions { RepresentedTaxId = IssueFixture.Represented });

        var preview = await _f.Client.PreviewCreditNoteAsync(
            new CreditNoteRequest { For = [original], Mode = NoteMode.All, Fce = new FceOptions { Annulment = true } },
            new LookupOptions { RepresentedTaxId = IssueFixture.Represented },
            Ct);

        preview.Request.AssociatedVouchers.Should().ContainSingle().Which.TaxId.Should().Be(IssueFixture.Represented);
    }

    [Fact]
    public async Task DebitNote_OfAnFceInvoice_AlsoCarriesTheTaxId()
    {
        var original = await IssueFceAsync();

        var preview = await _f.Client.PreviewDebitNoteAsync(
            new DebitNoteRequest { For = [original], Mode = NoteMode.FromItems([LineItem.NetWithVat(5_000, VatRate.TwentyOne)]), Fce = new FceOptions { Annulment = false } },
            cancellationToken: Ct);

        (preview.VoucherType, preview.Request.AssociatedVouchers!.Single().TaxId).Should().Be((VoucherType.FceDebitNoteA, IssueFixture.TaxId));
    }

    [Fact]
    public async Task OrdinaryNotes_DoNotCarryATaxId()
    {
        var original = (await _f.Client.IssueAsync(IssueFixture.Request(10_000), cancellationToken: Ct)).Should().BeOfType<IssueResult.Authorized>().Subject.Voucher.Coordinates;

        var preview = await _f.Client.PreviewCreditNoteAsync(new CreditNoteRequest { For = [original], Mode = NoteMode.All }, cancellationToken: Ct);

        preview.Request.AssociatedVouchers!.Single().TaxId.Should().BeNull();
    }

    [Fact]
    public async Task FceNoteWithoutAnnulment_FailsWithFceAnnulmentAfterTheLookup()
    {
        var original = await IssueFceAsync();

        var error = await FluentActions.Awaiting(() => _f.Client.PreviewCreditNoteAsync(new CreditNoteRequest { For = [original], Mode = NoteMode.All }, cancellationToken: Ct))
            .Should().ThrowAsync<ArcaValidationException>();

        error.Which.Field.Should().Be("fce.annulment");
    }

    [Fact]
    public async Task SeveralOriginals_ForAnAnnulmentAreAssociatedAndForANonAnnulmentRejectedBeforeLookup()
    {
        var first = await IssueFceAsync();
        var second = (await _f.Client.IssueAsync(FceInvoice(), cancellationToken: Ct)).Should().BeOfType<IssueResult.Authorized>().Subject.Voucher.Coordinates;
        var items = NoteMode.FromItems([LineItem.NetWithVat(10_000, VatRate.TwentyOne)]);

        var preview = await _f.Client.PreviewCreditNoteAsync(new CreditNoteRequest { For = [first, second], Mode = items, Fce = new FceOptions { Annulment = true } }, cancellationToken: Ct);
        var queries = _f.Arca.CallCount(FakeArca.Query);
        await FluentActions.Awaiting(() => _f.Client.PreviewCreditNoteAsync(new CreditNoteRequest { For = [first, second], Mode = items, Fce = new FceOptions { Annulment = false } }, cancellationToken: Ct))
            .Should().ThrowAsync<ArcaValidationException>();

        preview.Request.AssociatedVouchers!.Select(a => (a.Number, a.TaxId)).Should().Equal((first.Number, IssueFixture.TaxId), (second.Number, IssueFixture.TaxId));
        _f.Arca.CallCount(FakeArca.Query).Should().Be(queries);
    }
}
