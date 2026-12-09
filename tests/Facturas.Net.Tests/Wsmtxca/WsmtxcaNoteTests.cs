using AwesomeAssertions;
using Facturas.Net.Tests.Support;

namespace Facturas.Net.Tests.Wsmtxca;

/// <summary>Notas de crédito y de débito por WSMTXCA: <c>vouchers.ts</c> (<c>validateNoteService</c>, <c>prepareNote</c>) y los casos de notas de <c>issuance-complete.test.ts</c>.</summary>
public sealed class WsmtxcaNoteTests : IDisposable
{
    private static readonly IssueOptions _mtxca = new() { Service = IssuanceService.Wsmtxca, IncludeRequest = true };
    private readonly MtxcaFixture _f = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _f.Dispose();

    private async Task<VoucherCoordinates> IssueOriginalAsync()
    {
        var result = await _f.Client.IssueAsync(MtxcaFixture.Invoice("Original line"), MtxcaFixture.Mtxca, Ct);
        return result.Should().BeOfType<IssueResult.Authorized>().Subject.Voucher.Coordinates;
    }

    private static NoteLines Items(long net = 5_000) => NoteMode.FromItems([MtxcaFixture.Detail(LineItem.NetWithVat(net, VatRate.TwentyOne), "Credited line")]);

    private static IssueResult.Authorized Authorized(IssueResult result) => result.Should().BeOfType<IssueResult.Authorized>().Subject;

    [Fact]
    public async Task CreditNote_ByItems_SendsItsOwnLinesAndAssociatesTheOriginal()
    {
        var original = await IssueOriginalAsync();

        var result = await _f.Client.IssueCreditNoteAsync(new CreditNoteRequest { For = [original], Mode = Items() }, _mtxca, Ct);

        var authorized = Authorized(result);
        authorized.Voucher.Coordinates.Should().Be(new VoucherCoordinates(1, VoucherType.CreditNoteA, 1));
        var request = result.WsmtxcaRequest!;
        request.TotalAmount.Should().Be(6_050);
        request.Items.Should().ContainSingle().Which.Description.Should().Be("Credited line");
        request.AssociatedVouchers.Should().ContainSingle().Which.Should().Match<WsfeAssociatedVoucher>(a => a.Type == 1 && a.SalesPoint == 1 && a.Number == 9);
        result.Request.Should().BeNull();
    }

    [Fact]
    public async Task CreditNote_Full_MirrorsTheLinesOfTheOriginalAsArcaReturnedThem()
    {
        var original = await IssueOriginalAsync();

        var result = await _f.Client.IssueCreditNoteAsync(new CreditNoteRequest { For = [original], Mode = NoteMode.All }, _mtxca, Ct);

        Authorized(result);
        var request = result.WsmtxcaRequest!;
        request.TotalAmount.Should().Be(12_100);
        request.Items.Should().ContainSingle().Which.Should().Match<WsmtxcaItem>(i => i.Description == "Original line" && i.Amount == 12_100 && i.VatAmount == 2100 && i.VatConditionId == 5);
        request.VatSubtotals.Should().ContainSingle().Which.Should().Be(new WsfeVatRate(5, 10_000, 2100));
    }

    [Fact]
    public async Task CreditNote_Keyed_WritesAVersion2RecordAndReplaysByMatch()
    {
        var original = await IssueOriginalAsync();
        var options = new IssueOptions { Service = IssuanceService.Wsmtxca, IdempotencyKey = "note" };
        var request = new CreditNoteRequest { For = [original], Mode = Items() };
        Authorized(await _f.Client.IssueCreditNoteAsync(request, options, Ct));
        var authorizations = _f.Arca.CallCount(FakeMtxca.Authorize);

        var replay = await _f.Client.IssueCreditNoteAsync(request, options, Ct);

        Authorized(replay).RecoveredByMatch.Should().BeTrue();
        _f.Arca.CallCount(FakeMtxca.Authorize).Should().Be(authorizations);
    }

    [Fact]
    public async Task DebitNote_ByItems_UsesTheDebitTypeOfTheFamily()
    {
        var original = await IssueOriginalAsync();

        var result = await _f.Client.IssueDebitNoteAsync(new DebitNoteRequest { For = [original], Mode = Items() }, _mtxca, Ct);

        Authorized(result).Voucher.Coordinates.VoucherType.Should().Be(VoucherType.DebitNoteA);
    }

    [Theory]
    [InlineData(VoucherType.CreditNoteA)]
    [InlineData(VoucherType.CreditNoteB)]
    public async Task Note_OnACreditNoteOriginal_IsRefusedBeforeAnyLookup(VoucherType type)
    {
        var act = () => _f.Client.IssueDebitNoteAsync(new DebitNoteRequest { For = [new VoucherCoordinates(1, type, 3)], Mode = Items() }, _mtxca, Ct);

        var error = (await act.Should().ThrowAsync<ArcaValidationException>()).Which;
        error.Message.Should().Be("WSMTXCA notes require an invoice or debit note original.");
        error.Field.Should().Be("input.for.voucherType");
        _f.Arca.TotalCalls.Should().Be(0);
    }

    [Theory]
    [InlineData(VoucherType.InvoiceC)]
    [InlineData(VoucherType.DebitNoteC)]
    public async Task Note_OnAClassCOriginal_IsRefusedBeforeAnyLookup(VoucherType type)
    {
        var act = () => _f.Client.IssueCreditNoteAsync(new CreditNoteRequest { For = [new VoucherCoordinates(1, type, 3)], Mode = NoteMode.All }, _mtxca, Ct);

        (await act.Should().ThrowAsync<ArcaValidationException>()).Which.Message.Should().Contain("class A and B");
        _f.Arca.TotalCalls.Should().Be(0);
    }

    [Fact]
    public async Task Note_ByReviewedAmounts_HasNoLinesToSend()
    {
        var original = await IssueOriginalAsync();
        var amounts = NoteMode.FromAmounts(new VoucherAmounts { Net = 5_000, Vat = 1_050, VatRates = [new VoucherVatRate(5, 5_000, 1_050)] });
        var authorizations = _f.Arca.CallCount(FakeMtxca.Authorize);

        var act = () => _f.Client.IssueCreditNoteAsync(new CreditNoteRequest { For = [original], Mode = amounts }, _mtxca, Ct);

        (await act.Should().ThrowAsync<ArcaValidationException>()).Which.Field.Should().Be("amounts");
        _f.Arca.CallCount(FakeMtxca.Authorize).Should().Be(authorizations);
    }

    [Fact]
    public async Task PeriodNote_IsDerivedFromTheInvoiceWithItsLinesAndConsultsNothing()
    {
        var queries = _f.Arca.CallCount(FakeMtxca.Query);
        var period = new PeriodNoteRequest { Invoice = MtxcaFixture.Invoice(), Period = new AssociatedPeriod(new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 28)) };

        var result = await _f.Client.IssueCreditNoteAsync(period, _mtxca, Ct);

        Authorized(result).Voucher.Coordinates.VoucherType.Should().Be(VoucherType.CreditNoteA);
        result.WsmtxcaRequest!.AssociatedPeriod.Should().Be(new WsfePeriod(new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 28)));
        result.WsmtxcaRequest.Items.Should().ContainSingle();
        _f.Arca.CallCount(FakeMtxca.Query).Should().Be(queries);
    }

    [Fact]
    public async Task PreviewCreditNote_ExposesTheServiceTheRequestAndTheOriginals()
    {
        var original = await IssueOriginalAsync();

        var preview = await _f.Client.PreviewCreditNoteAsync(new CreditNoteRequest { For = [original], Mode = Items() }, new LookupOptions { Service = IssuanceService.Wsmtxca }, Ct);

        preview.Service.Should().Be(IssuanceService.Wsmtxca);
        preview.WsmtxcaRequest!.Items.Should().ContainSingle();
        preview.Originals.Should().ContainSingle().Which.Number.Should().Be(9);
        _f.Arca.CallCount(FakeMtxca.Authorize).Should().Be(1);
    }

    [Fact]
    public async Task PreviewPeriodNote_Wsmtxca_ExposesTheRequest()
    {
        var period = new PeriodNoteRequest { Invoice = MtxcaFixture.Invoice(), Period = new AssociatedPeriod(new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 28)) };

        var preview = await _f.Client.PreviewDebitNoteAsync(period, new LookupOptions { Service = IssuanceService.Wsmtxca }, Ct);

        preview.WsmtxcaRequest!.VoucherType.Should().Be((int)VoucherType.DebitNoteA);
    }

    private static IssueRequest FceInvoice(bool services = false) => MtxcaFixture.Invoice("Original line") with
    {
        Family = InvoiceFamily.Fce,
        DueDate = services ? null : new DateOnly(2026, 3, 30),
        Fce = new FceOptions { Cbu = "1234567890123456789012", Alias = "EMISOR.ALIAS", Transfer = FceTransfer.Sca },
        Service = services ? new ServicePeriod(new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 4), new DateOnly(2026, 3, 30)) : null,
    };

    private async Task<VoucherCoordinates> IssueFceAsync(bool services = false)
    {
        _f.Arca.SetLast(MtxcaFixture.SalesPoint, (int)VoucherType.FceInvoiceA, 8);
        var result = await _f.Client.IssueAsync(FceInvoice(services), MtxcaFixture.Mtxca, Ct);
        return result.Should().BeOfType<IssueResult.Authorized>().Subject.Voucher.Coordinates;
    }

    [Fact]
    public async Task FceInvoice_SendsTheCbuAndAliasAsOneAdditionalDatum()
    {
        _f.Arca.SetLast(MtxcaFixture.SalesPoint, (int)VoucherType.FceInvoiceA, 8);

        var result = await _f.Client.IssueAsync(FceInvoice(), _mtxca, Ct);

        Authorized(result);
        result.WsmtxcaRequest!.AdditionalData.Should().Equal(new WsmtxcaAdditionalData(21, "1234567890123456789012", "EMISOR.ALIAS"), new WsmtxcaAdditionalData(27, "SCA"));
    }

    [Fact]
    public async Task FceNote_WithoutAnnulment_SendsOnlyDatum22AndAssociatesWithTheTaxId()
    {
        var original = await IssueFceAsync();

        var result = await _f.Client.IssueCreditNoteAsync(new CreditNoteRequest { For = [original], Mode = NoteMode.All, Fce = new FceOptions { Annulment = false } }, _mtxca, Ct);

        Authorized(result).Voucher.Coordinates.VoucherType.Should().Be(VoucherType.FceCreditNoteA);
        result.WsmtxcaRequest!.AdditionalData.Should().Equal(new WsmtxcaAdditionalData(22, "N"));
        result.WsmtxcaRequest.PaymentDueDate.Should().BeNull();
        result.WsmtxcaRequest.AssociatedVouchers.Should().ContainSingle().Which.TaxId.Should().Be(MtxcaFixture.TaxId);
    }

    [Fact]
    public async Task FceServiceNote_WithoutAnnulment_InheritsTheServiceDatesButNotTheDueDate()
    {
        var original = await IssueFceAsync(services: true);

        var result = await _f.Client.IssueDebitNoteAsync(new DebitNoteRequest { For = [original], Mode = Items(), Fce = new FceOptions { Annulment = false } }, _mtxca, Ct);

        Authorized(result);
        (result.WsmtxcaRequest!.ServiceStartDate, result.WsmtxcaRequest.ServiceEndDate, result.WsmtxcaRequest.PaymentDueDate).Should().Be(((DateOnly?)new DateOnly(2026, 3, 1), (DateOnly?)new DateOnly(2026, 3, 4), (DateOnly?)null));
    }

    [Fact]
    public async Task FceNote_WithSeveralOriginals_IsRejectedBeforeAnyLookupEvenForAnAnnulment()
    {
        var first = await IssueFceAsync();
        var queries = _f.Arca.CallCount(FakeMtxca.Query);

        var error = await FluentActions.Awaiting(() => _f.Client.PreviewCreditNoteAsync(
            new CreditNoteRequest { For = [first, first with { Number = 10 }], Mode = Items(), Fce = new FceOptions { Annulment = true } },
            new LookupOptions { Service = IssuanceService.Wsmtxca },
            Ct)).Should().ThrowAsync<ArcaValidationException>();

        error.Which.Message.Should().Be("WSMTXCA FCE notes require exactly one associated original.");
        _f.Arca.CallCount(FakeMtxca.Query).Should().Be(queries);
    }
}
