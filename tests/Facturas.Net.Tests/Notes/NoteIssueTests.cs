using System.Text.Json;
using System.Xml.Linq;
using AwesomeAssertions;
using Facturas.Net.Internal;
using Facturas.Net.Tests.Issuance;
using Facturas.Net.Tests.Support;

namespace Facturas.Net.Tests.Notes;

/// <summary>Notas de crédito y débito de punta a punta sobre ARCA simulado: <c>vouchers-credit-note.test.ts</c> e <c>issuance-complete.test.ts</c> del SDK original.</summary>
public sealed class NoteIssueTests : IDisposable
{
    private static readonly XNamespace _ns = WsfeHarness.Namespace;
    private const string Key = "note-key";
    private readonly IssueFixture _f = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _f.Dispose();

    private async Task<VoucherCoordinates> IssueOriginalAsync(IssueRequest? request = null)
    {
        var result = await _f.Client.IssueAsync(request ?? IssueFixture.Request(10_000), cancellationToken: Ct);
        return result.Should().BeOfType<IssueResult.Authorized>().Subject.Voucher.Coordinates;
    }

    private static CreditNoteRequest Full(VoucherCoordinates original) => new() { For = [original], Mode = NoteMode.All };

    private static CreditNoteRequest Partial(VoucherCoordinates original, long amount) => new() { For = [original], Mode = NoteMode.FromItems([LineItem.Plain(amount)]) };

    private static IssueResult.Authorized Authorized(IssueResult result) => result.Should().BeOfType<IssueResult.Authorized>().Subject;

    private int Calls(string operation) => _f.Arca.CallCount(operation);

    // --- Emisión --------------------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FullCreditNote_ReadsTheOriginalBeforeNumberingAndAuthorizesOnce(bool keyed)
    {
        var original = await IssueOriginalAsync();
        var (queries, authorizations) = (Calls(FakeArca.Query), Calls(FakeArca.Authorize));
        var queriesWhenNumbering = -1;
        _f.Arca.Once(FakeArca.LastAuthorized, _ =>
        {
            queriesWhenNumbering = Calls(FakeArca.Query);
            return Task.FromResult<HttpResponseMessage?>(null);
        });

        var result = await _f.Client.IssueCreditNoteAsync(Full(original), new IssueOptions { IdempotencyKey = keyed ? Key : null, IncludeRequest = true }, Ct);

        var authorized = Authorized(result);
        authorized.Voucher.Coordinates.Should().Be(new VoucherCoordinates(1, VoucherType.CreditNoteC, 1));
        authorized.Voucher.VoucherClass.Should().Be(VoucherClass.C);
        result.Request!.AssociatedVouchers.Should().ContainSingle().Which.Should().Be(new WsfeAssociatedVoucher(11, 1, 77, null, new DateOnly(2026, 3, 4)));
        result.Request.TotalAmount.Should().Be(10_000);
        queriesWhenNumbering.Should().Be(queries + 1);
        (Calls(FakeArca.Query), Calls(FakeArca.Authorize)).Should().Be((queries + 1, authorizations + 1));
    }

    [Fact]
    public async Task PartialCreditNote_CreditsTheChosenItemsWithTheSingleWriteSequence()
    {
        var original = await IssueOriginalAsync();

        var result = await _f.Client.IssueCreditNoteAsync(Partial(original, 4_000), new IssueOptions { IdempotencyKey = Key, IncludeRequest = true }, Ct);

        var authorized = Authorized(result);
        authorized.Voucher.Amounts.Should().Be(new IssueAmounts(4_000, 4_000, 0));
        (result.Request!.TotalAmount, result.Request.NetAmount, result.Request.VoucherType).Should().Be((4_000L, 4_000L, 13));
        Calls(FakeArca.Authorize).Should().Be(2);
    }

    [Fact]
    public async Task CreditNote_CannotExceedTheOriginal_AndNothingIsReservedOrWritten()
    {
        var original = await IssueOriginalAsync();
        var (queries, authorizations, lasts) = (Calls(FakeArca.Query), Calls(FakeArca.Authorize), Calls(FakeArca.LastAuthorized));

        var error = await FluentActions.Awaiting(() => _f.Client.IssueCreditNoteAsync(Partial(original, 10_001), new IssueOptions { IdempotencyKey = Key }, Ct))
            .Should().ThrowAsync<ArcaValidationException>();

        error.Which.Message.Should().Contain("greater than the original");
        (Calls(FakeArca.Query), Calls(FakeArca.Authorize), Calls(FakeArca.LastAuthorized)).Should().Be((queries + 1, authorizations, lasts));
        (await _f.Store!.GetAsync(IssueFixture.AttemptKey(Key), Ct)).Should().BeNull();
        (await _f.Store.GetAsync(IssueFixture.SequenceKey(), Ct)).Should().BeNull();
        await IssueCreditNoteAtTheCeilingAsync(original);
    }

    private async Task IssueCreditNoteAtTheCeilingAsync(VoucherCoordinates original) =>
        Authorized(await _f.Client.IssueCreditNoteAsync(Partial(original, 10_000), cancellationToken: Ct)).Voucher.Amounts.SentTotal.Should().Be(10_000);

    [Fact]
    public async Task OriginalNotFound_FailsBeforeNumberingAndWriting()
    {
        var (lasts, authorizations) = (Calls(FakeArca.LastAuthorized), Calls(FakeArca.Authorize));

        var error = await FluentActions.Awaiting(() => _f.Client.IssueCreditNoteAsync(Full(new VoucherCoordinates(1, VoucherType.InvoiceC, 999)), new IssueOptions { IdempotencyKey = Key }, Ct))
            .Should().ThrowAsync<ArcaValidationException>();

        (error.Which.Code, error.Which.Field, error.Which.Message).Should().Be((ArcaValidationCodes.InvalidValue, "input.for", "issueCreditNote failed: original voucher not found"));
        (Calls(FakeArca.LastAuthorized), Calls(FakeArca.Authorize)).Should().Be((lasts, authorizations));
        (await _f.Store!.GetAsync(IssueFixture.AttemptKey(Key), Ct)).Should().BeNull();
    }

    [Fact]
    public async Task OriginalWithOtherCoordinatesThanRequested_IsRejected()
    {
        var original = await IssueOriginalAsync();
        var echo = new XElement(_f.Arca.Voucher(original.SalesPoint, (int)original.VoucherType, original.Number)!);
        echo.Element(_ns + "CbteTipo")!.Value = "6";
        _f.Arca.Once(FakeArca.Query, FakeArca.Found(echo));

        var error = await FluentActions.Awaiting(() => _f.Client.IssueCreditNoteAsync(Full(original), cancellationToken: Ct)).Should().ThrowAsync<ArcaValidationException>();

        (error.Which.Field, error.Which.Message).Should().Be(("input.for", "Original lookup coordinates do not match input.for"));
        Calls(FakeArca.Authorize).Should().Be(1);
    }

    [Fact]
    public async Task OriginalWithAnUndecodableExtension_IsRejectedBeforeNumbering()
    {
        var original = await IssueOriginalAsync();
        var echo = new XElement(_f.Arca.Voucher(original.SalesPoint, (int)original.VoucherType, original.Number)!);
        echo.Add(new XElement(_ns + "Tributos", new XElement(_ns + "Tributo", new XElement(_ns + "Id", 2))));
        _f.Arca.Once(FakeArca.Query, FakeArca.Found(echo));
        var lasts = Calls(FakeArca.LastAuthorized);

        var error = await FluentActions.Awaiting(() => _f.Client.IssueCreditNoteAsync(Full(original), cancellationToken: Ct)).Should().ThrowAsync<ArcaValidationException>();

        error.Which.Message.Should().Be("issueCreditNote cannot proceed: original taxes could not be decoded.");
        Calls(FakeArca.LastAuthorized).Should().Be(lasts);
    }

    public static TheoryData<string> InvalidInputs => new()
    {
        "number 0", "sales point 0", "credit note original", "no originals", "duplicate originals", "fce non-annulment of several", "full with tributes", "full of several", "unknown condition",
    };

    [Theory]
    [MemberData(nameof(InvalidInputs))]
    public async Task InvalidInput_FailsBeforeAnyIo(string scenario)
    {
        var target = new VoucherCoordinates(1, VoucherType.InvoiceC, 1);
        var request = scenario switch
        {
            "number 0" => Full(target with { Number = 0 }),
            "sales point 0" => Full(target) with { SalesPoint = 0 },
            "credit note original" => Full(target with { VoucherType = VoucherType.CreditNoteC }),
            "no originals" => Full(target) with { For = [] },
            "duplicate originals" => Full(target) with { For = [target, target] },
            "fce non-annulment of several" => new CreditNoteRequest
            {
                For = [target with { VoucherType = VoucherType.FceInvoiceA }, target with { VoucherType = VoucherType.FceInvoiceA, Number = 2 }],
                Mode = NoteMode.FromItems([LineItem.Plain(1)]),
                Fce = new FceOptions { Annulment = false },
            },
            "full with tributes" => Full(target) with { Taxes = [new Tribute(2, 100, 3m, 3)] },
            "full of several" => Full(target) with { For = [target, target with { Number = 2 }] },
            _ => Full(target) with { To = (ReceiverVatCondition)999 },
        };

        await FluentActions.Awaiting(() => _f.Client.IssueCreditNoteAsync(request, new IssueOptions { IdempotencyKey = Key }, Ct)).Should().ThrowAsync<ArcaValidationException>();
        await FluentActions.Awaiting(() => _f.Client.PreviewCreditNoteAsync(request, cancellationToken: Ct)).Should().ThrowAsync<ArcaValidationException>();

        _f.Arca.TotalCalls.Should().Be(0);
        (await _f.Store!.GetAsync(IssueFixture.AttemptKey(Key), Ct)).Should().BeNull();
    }

    [Fact]
    public async Task KeyWithoutAStore_IsAConfigurationErrorBeforeAnyLookup()
    {
        using var bare = new IssueFixture(withStore: false);

        await FluentActions.Awaiting(() => bare.Client.IssueCreditNoteAsync(Full(new VoucherCoordinates(1, VoucherType.InvoiceC, 1)), new IssueOptions { IdempotencyKey = Key }, Ct))
            .Should().ThrowAsync<ArcaConfigurationException>();

        bare.Arca.TotalCalls.Should().Be(0);
    }

    [Fact]
    public async Task InvalidOptions_AreRejectedBeforeAnyLookup()
    {
        var target = new VoucherCoordinates(1, VoucherType.InvoiceC, 1);

        await FluentActions.Awaiting(() => _f.Client.IssueCreditNoteAsync(Full(target), new IssueOptions { IdempotencyKey = "" }, Ct)).Should().ThrowAsync<ArcaValidationException>();
        await FluentActions.Awaiting(() => _f.Client.PreviewCreditNoteAsync(Full(target), new LookupOptions { RepresentedTaxId = "123" }, Ct)).Should().ThrowAsync<ArcaValidationException>();

        _f.Arca.TotalCalls.Should().Be(0);
    }

    [Fact]
    public async Task Request_IsCopiedBeforeTheFirstAwait()
    {
        var original = await IssueOriginalAsync();
        List<LineItem> items = [LineItem.Plain(4_000)];

        var running = _f.Client.IssueCreditNoteAsync(new CreditNoteRequest { For = [original], Mode = NoteMode.FromItems(items) }, new IssueOptions { IncludeRequest = true }, Ct);
        items[0] = LineItem.Plain(9_000);

        (await running).Request!.TotalAmount.Should().Be(4_000);
    }

    // --- Idempotencia ---------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task KeyedReplay_ReturnsTheSameNoteReadingOnlyTheReservedNumber()
    {
        var original = await IssueOriginalAsync();
        var first = Authorized(await _f.Client.IssueCreditNoteAsync(Full(original), new IssueOptions { IdempotencyKey = Key }, Ct));
        var (queries, authorizations, lasts) = (Calls(FakeArca.Query), Calls(FakeArca.Authorize), Calls(FakeArca.LastAuthorized));

        var replay = Authorized(await _f.Client.IssueCreditNoteAsync(Full(original), new IssueOptions { IdempotencyKey = Key }, Ct));

        replay.RecoveredByMatch.Should().BeTrue();
        replay.Voucher.Coordinates.Should().Be(first.Voucher.Coordinates);
        (Calls(FakeArca.Query), Calls(FakeArca.Authorize), Calls(FakeArca.LastAuthorized)).Should().Be((queries + 1, authorizations, lasts));
        var lookup = _f.Arca.Calls(FakeArca.Query).Last().Descendants(_ns + "FeCompConsReq").Single();
        (lookup.Element(_ns + "CbteTipo")!.Value, lookup.Element(_ns + "CbteNro")!.Value).Should().Be(("13", "1"));
    }

    [Fact]
    public async Task RecordedReservation_NamesTheOperation()
    {
        var original = await IssueOriginalAsync();
        await _f.Client.IssueCreditNoteAsync(Partial(original, 100), new IssueOptions { IdempotencyKey = "credit" }, Ct);
        await _f.Client.IssueDebitNoteAsync(new DebitNoteRequest { For = [original], Mode = NoteMode.FromItems([LineItem.Plain(100)]) }, new IssueOptions { IdempotencyKey = "debit" }, Ct);

        var credit = StoreRecords.ReadAttempt((await _f.Store!.GetAsync(IssueFixture.AttemptKey("credit"), Ct))!);
        var debit = StoreRecords.ReadAttempt((await _f.Store.GetAsync(IssueFixture.AttemptKey("debit"), Ct))!);

        (credit.Operation, credit.VoucherType, credit.Number).Should().Be((StoreOperation.CreditNote, 13, 1L));
        (debit.Operation, debit.VoucherType, debit.Number).Should().Be((StoreOperation.DebitNote, 12, 1L));
    }

    [Fact]
    public async Task ReusingTheKeyWithAnotherTargetDateModeOrOperation_IsAMismatchWithoutProviderCalls()
    {
        var original = await IssueOriginalAsync();
        var second = await IssueOriginalAsync();
        await _f.Client.IssueCreditNoteAsync(Full(original), new IssueOptions { IdempotencyKey = Key }, Ct);
        var calls = _f.Arca.TotalCalls;
        var options = new IssueOptions { IdempotencyKey = Key };

        foreach (var different in new[] { Full(second), Full(original) with { Date = new DateOnly(2026, 3, 5) }, Partial(original, 10_000), Partial(original, 10_000) with { For = [original, second] } })
        {
            var error = await FluentActions.Awaiting(() => _f.Client.IssueCreditNoteAsync(different, options, Ct)).Should().ThrowAsync<ArcaValidationException>();
            error.Which.Code.Should().Be(ArcaValidationCodes.IdempotencyMismatch);
        }

        await FluentActions.Awaiting(() => _f.Client.IssueDebitNoteAsync(new DebitNoteRequest { For = [original], Mode = NoteMode.FromItems([LineItem.Plain(10_000)]) }, options, Ct))
            .Should().ThrowAsync<ArcaValidationException>();
        await FluentActions.Awaiting(() => _f.Client.IssueAsync(IssueFixture.Request(), options, Ct)).Should().ThrowAsync<ArcaValidationException>();
        _f.Arca.TotalCalls.Should().Be(calls);
    }

    [Fact]
    public async Task ChangingTheItemsOfAKeyedNote_IsAMismatch()
    {
        var original = await IssueOriginalAsync();
        await _f.Client.IssueCreditNoteAsync(Partial(original, 4_000), new IssueOptions { IdempotencyKey = Key }, Ct);
        var authorizations = Calls(FakeArca.Authorize);

        var error = await FluentActions.Awaiting(() => _f.Client.IssueCreditNoteAsync(Partial(original, 4_001), new IssueOptions { IdempotencyKey = Key }, Ct)).Should().ThrowAsync<ArcaValidationException>();

        error.Which.Code.Should().Be(ArcaValidationCodes.IdempotencyMismatch);
        Calls(FakeArca.Authorize).Should().Be(authorizations);
    }

    [Fact]
    public async Task RecoverAsync_ResolvesANoteReservationAfterALostResponse()
    {
        var original = await IssueOriginalAsync();
        _f.Arca.OnceLoseResponse();

        var issued = await _f.Client.IssueCreditNoteAsync(Full(original), new IssueOptions { IdempotencyKey = Key }, Ct);

        Authorized(issued).RecoveredByMatch.Should().BeTrue();
        var authorizations = Calls(FakeArca.Authorize);
        var recovered = Authorized(await _f.Client.RecoverAsync(Key, cancellationToken: Ct));
        recovered.Voucher.Coordinates.VoucherType.Should().Be(VoucherType.CreditNoteC);
        Calls(FakeArca.Authorize).Should().Be(authorizations);
    }

    // --- Varios originales ----------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task SeveralOriginals_AreReadOnceEachBeforeNumberingAndAssociatedInOrder()
    {
        var first = await IssueOriginalAsync(IssueFixture.Request(10_000));
        var second = await IssueOriginalAsync(IssueFixture.Request(5_000));
        var queries = Calls(FakeArca.Query);
        var request = new CreditNoteRequest { For = [first, second], Mode = NoteMode.FromItems([LineItem.Plain(15_000)]) };

        var result = await _f.Client.IssueCreditNoteAsync(request, new IssueOptions { IdempotencyKey = Key, IncludeRequest = true }, Ct);

        Authorized(result);
        Calls(FakeArca.Query).Should().Be(queries + 2);
        result.Request!.AssociatedVouchers!.Select(a => a.Number).Should().Equal(77L, 78L);
        var over = await FluentActions.Awaiting(() => _f.Client.IssueCreditNoteAsync(request with { Mode = NoteMode.FromItems([LineItem.Plain(15_001)]) }, cancellationToken: Ct)).Should().ThrowAsync<ArcaValidationException>();
        over.Which.Message.Should().Contain("greater than the sum of the originals");
    }

    // --- Notas de débito ------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task DebitNote_OverACreditNote_AssociatesItAndHasNoCeiling()
    {
        var original = await IssueOriginalAsync();
        var credit = Authorized(await _f.Client.IssueCreditNoteAsync(Full(original), cancellationToken: Ct)).Voucher.Coordinates;

        var debit = await _f.Client.IssueDebitNoteAsync(new DebitNoteRequest { For = [credit], Mode = NoteMode.FromItems([LineItem.Plain(25_000)]) }, new IssueOptions { IncludeRequest = true }, Ct);

        Authorized(debit).Voucher.Coordinates.Should().Be(new VoucherCoordinates(1, VoucherType.DebitNoteC, 1));
        debit.Request!.AssociatedVouchers.Should().ContainSingle().Which.Should().Be(new WsfeAssociatedVoucher(13, 1, 1, null, new DateOnly(2026, 3, 4)));
        debit.Request.TotalAmount.Should().Be(25_000);
        await FluentActions.Awaiting(() => _f.Client.IssueCreditNoteAsync(Full(credit), cancellationToken: Ct)).Should().ThrowAsync<ArcaValidationException>();
    }

    // --- Vista previa ---------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Preview_ReadsEachOriginalOnceAndNeverNumbersNorWrites()
    {
        var first = await IssueOriginalAsync(IssueFixture.Request(10_000));
        var second = await IssueOriginalAsync(IssueFixture.Request(5_000));
        var (queries, authorizations, lasts) = (Calls(FakeArca.Query), Calls(FakeArca.Authorize), Calls(FakeArca.LastAuthorized));

        var credit = await _f.Client.PreviewCreditNoteAsync(new CreditNoteRequest { For = [first, second], Mode = NoteMode.FromItems([LineItem.Plain(150)]) }, cancellationToken: Ct);
        var debit = await _f.Client.PreviewDebitNoteAsync(new DebitNoteRequest { For = [first], Mode = NoteMode.FromItems([LineItem.Plain(150)]) }, new LookupOptions { RepresentedTaxId = IssueFixture.Represented }, Ct);

        (Calls(FakeArca.Query), Calls(FakeArca.Authorize), Calls(FakeArca.LastAuthorized)).Should().Be((queries + 3, authorizations, lasts));
        (credit.VoucherType, credit.VoucherClass, credit.Request.VoucherNumber, credit.Request.TotalAmount).Should().Be((VoucherType.CreditNoteC, VoucherClass.C, 0L, 150L));
        credit.Originals!.Select(o => o.Number).Should().Equal(77L, 78L);
        credit.Originals![0].Should().Match<VoucherSummary>(o => o.TotalAmount == 10_000 && o.Cae == FakeArca.Cae && o.VoucherType == 11 && o.Date == new DateOnly(2026, 3, 4));
        debit.VoucherType.Should().Be(VoucherType.DebitNoteC);
        _f.Arca.Calls(FakeArca.Query).Last().Descendants(_ns + "Cuit").First().Value.Should().Be(IssueFixture.Represented);
        (await _f.Store!.GetAsync(IssueFixture.SequenceKey(), Ct)).Should().BeNull();
    }

    [Fact]
    public async Task Preview_MatchesWhatIssueSends()
    {
        var original = await IssueOriginalAsync();
        var request = Partial(original, 4_000);
        var preview = await _f.Client.PreviewCreditNoteAsync(request, cancellationToken: Ct);

        var issued = Authorized(await _f.Client.IssueCreditNoteAsync(request, new IssueOptions { IncludeRequest = true }, Ct));

        issued.Voucher.Header.Should().Be(preview.Header);
        (issued.Voucher.Amounts, issued.Voucher.Date, issued.Voucher.Coordinates.VoucherType).Should().Be((preview.Amounts, preview.Date, preview.VoucherType));
        (issued.Request! with { VoucherNumber = 0 }).AssociatedVouchers.Should().Equal(preview.Request.AssociatedVouchers!);
    }

    [Fact]
    public async Task Preview_OfAPartialNoteWithTributes_UsesOnlyTheTributesOfTheInput()
    {
        var invoice = new IssueRequest
        {
            Issuer = IssuerCondition.RegisteredTaxpayer,
            SalesPoint = 1,
            To = Receiver.Registered(RegisteredCondition.RegisteredTaxpayer, 20_123_456_786),
            Items = [LineItem.NetWithVat(10_000, VatRate.TwentyOne)],
            Taxes = [new Tribute(2, 10_000, 3m, 300)],
        };
        _f.Arca.SetLast(1, (int)VoucherType.InvoiceA, 0);
        var original = await IssueOriginalAsync(invoice);

        var full = await _f.Client.PreviewCreditNoteAsync(Full(original), cancellationToken: Ct);
        var partial = await _f.Client.PreviewCreditNoteAsync(
            new CreditNoteRequest { For = [original], Mode = NoteMode.FromItems([LineItem.NetWithVat(5_000, VatRate.TwentyOne)]), Taxes = [new Tribute(2, 5_000, 3m, 150)] },
            cancellationToken: Ct);

        (full.Request.TotalAmount, full.Request.Taxes!.Single().Amount).Should().Be((12_400L, 300L));
        (partial.Request.TotalAmount, partial.Request.Taxes!.Single().Amount).Should().Be((6_200L, 150L));
        (full.VoucherType, partial.VoucherType).Should().Be((VoucherType.CreditNoteA, VoucherType.CreditNoteA));
    }

    // --- Por período ----------------------------------------------------------------------------------------------------------------------

    private static PeriodNoteRequest Period(DateOnly? from = null, DateOnly? to = null) => new()
    {
        Invoice = IssueFixture.Request(1_000),
        Period = new AssociatedPeriod(from ?? new DateOnly(2026, 2, 1), to ?? new DateOnly(2026, 2, 28)),
    };

    [Fact]
    public async Task PeriodNote_NeverConsultsAnOriginal()
    {
        var credit = await _f.Client.PreviewCreditNoteAsync(Period(), cancellationToken: Ct);
        var debit = await _f.Client.PreviewDebitNoteAsync(Period(), cancellationToken: Ct);

        credit.Originals.Should().BeNull();
        debit.Originals.Should().BeNull();
        debit.Header.Should().Be(credit.Header);
        (credit.VoucherType, debit.VoucherType).Should().Be((VoucherType.CreditNoteC, VoucherType.DebitNoteC));

        var issued = await _f.Client.IssueCreditNoteAsync(Period(), new IssueOptions { IdempotencyKey = Key, IncludeRequest = true }, Ct);

        Authorized(issued).Voucher.Header.Should().Be(credit.Header);
        issued.Request!.AssociatedPeriod.Should().Be(new WsfePeriod(new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 28)));
        issued.Request.AssociatedVouchers.Should().BeNull();
        _f.Arca.CallCount(FakeArca.Query).Should().Be(0);
        var replay = await _f.Client.IssueCreditNoteAsync(Period(), new IssueOptions { IdempotencyKey = Key }, Ct);
        Authorized(replay).RecoveredByMatch.Should().BeTrue();
        await FluentActions.Awaiting(() => _f.Client.IssueCreditNoteAsync(Period(to: new DateOnly(2026, 2, 27)), new IssueOptions { IdempotencyKey = Key }, Ct)).Should().ThrowAsync<ArcaValidationException>();
        (await _f.Client.IssueDebitNoteAsync(Period(), cancellationToken: Ct)).Should().BeOfType<IssueResult.Authorized>().Which.Voucher.Coordinates.VoucherType.Should().Be(VoucherType.DebitNoteC);
    }

    [Fact]
    public async Task PeriodNote_WithAReversedPeriod_FailsBeforeAnyCall()
    {
        var error = await FluentActions.Awaiting(() => _f.Client.IssueDebitNoteAsync(Period(new DateOnly(2026, 2, 28), new DateOnly(2026, 2, 1)), cancellationToken: Ct)).Should().ThrowAsync<ArcaValidationException>();

        (error.Which.Code, error.Which.Field).Should().Be((ArcaValidationCodes.InvalidValue, "associatedPeriod"));
        _f.Arca.TotalCalls.Should().Be(0);
    }

    // --- Fixtures nota-* ------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Fixture_NotaCreditoTotalC()
    {
        using var input = JsonDocument.Parse(Fixtures.Read("Issue/nota-credito-total-c.input.json"));
        using var expected = JsonDocument.Parse(Fixtures.Read("Issue/nota-credito-total-c.expected.json"));
        _f.Time.SetUtcNow(new DateTimeOffset(2026, 9, 5, 15, 0, 0, TimeSpan.Zero));
        _f.Arca.SetLast(1, IssueFixture.InvoiceC, input.RootElement.GetProperty("original").GetProperty("voucherNumber").GetInt64() - 1);
        await _f.Client.IssueAsync(FixtureMapper.ToRequest(input.RootElement.GetProperty("original")), cancellationToken: Ct);
        var note = input.RootElement.GetProperty("creditNote");
        var target = note.GetProperty("for");
        var request = new CreditNoteRequest
        {
            For = [new VoucherCoordinates(target.GetProperty("salesPoint").GetInt32(), (VoucherType)target.GetProperty("voucherType").GetInt32(), target.GetProperty("number").GetInt64())],
            Mode = note.GetProperty("all").GetBoolean() ? NoteMode.All : throw new InvalidOperationException("fixture"),
            Date = DateOnly.ParseExact(note.GetProperty("date").GetString()!, "yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture),
        };

        var preview = await _f.Client.PreviewCreditNoteAsync(request, cancellationToken: Ct);
        var issued = await _f.Client.IssueCreditNoteAsync(request, new IssueOptions { IncludeRequest = true }, Ct);

        preview.VoucherClass.Should().Be(Enum.Parse<VoucherClass>(expected.RootElement.GetProperty("voucherClass").GetString()!));
        var data = expected.RootElement.GetProperty("data");
        ((int)preview.VoucherType).Should().Be(data.GetProperty("voucherType").GetInt32());
        var associated = data.GetProperty("associatedVouchers").EnumerateArray().Select(a => new WsfeAssociatedVoucher(
            a.GetProperty("type").GetInt32(),
            a.GetProperty("salesPoint").GetInt32(),
            a.GetProperty("number").GetInt64(),
            null,
            DateOnly.ParseExact(a.GetProperty("voucherDate").GetString()!, "yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture)));
        preview.Request.AssociatedVouchers.Should().Equal(associated);
        issued.Request!.AssociatedVouchers.Should().Equal(associated);
        Authorized(issued).Voucher.Coordinates.VoucherType.Should().Be((VoucherType)data.GetProperty("voucherType").GetInt32());
    }

    [Fact]
    public async Task Fixture_NotaCreditoVariosOriginalesC()
    {
        // No existe .input.json: los originales se arman de la descripción del SDK original (dos facturas C de 100 a consumidor final, puntos de venta 1, números 1 y 2).
        using var expected = JsonDocument.Parse(Fixtures.Read("Issue/nota-credito-varios-originales-c.expected.json"));
        var noteInput = expected.RootElement.GetProperty("input");
        _f.Time.SetUtcNow(new DateTimeOffset(2026, 9, 5, 15, 0, 0, TimeSpan.Zero));
        _f.Arca.SetLast(1, IssueFixture.InvoiceC, 0);
        var originalRequest = IssueFixture.Request(100, new DateOnly(2026, 9, 4));
        await _f.Client.IssueAsync(originalRequest, cancellationToken: Ct);
        await _f.Client.IssueAsync(originalRequest, cancellationToken: Ct);
        var request = new CreditNoteRequest
        {
            For = [.. noteInput.GetProperty("for").EnumerateArray().Select(t => new VoucherCoordinates(t.GetProperty("salesPoint").GetInt32(), (VoucherType)t.GetProperty("voucherType").GetInt32(), t.GetProperty("number").GetInt64()))],
            Mode = NoteMode.FromItems([LineItem.Plain(noteInput.GetProperty("items")[0].GetProperty("amount").GetInt64())]),
            Date = DateOnly.ParseExact(noteInput.GetProperty("date").GetString()!, "yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture),
        };

        var preview = await _f.Client.PreviewCreditNoteAsync(request, cancellationToken: Ct);
        var issued = await _f.Client.IssueCreditNoteAsync(request, new IssueOptions { IncludeRequest = true }, Ct);

        var data = expected.RootElement.GetProperty("data");
        var voucher = issued.Request!;
        (voucher.VoucherType, voucher.SalesPoint, voucher.DocumentType, voucher.ReceiverVatConditionId, voucher.CurrencyId, voucher.TotalAmount)
            .Should().Be((data.GetProperty("voucherType").GetInt32(), data.GetProperty("salesPoint").GetInt32(), data.GetProperty("documentType").GetInt32(), data.GetProperty("receiverVatConditionId").GetInt32(), data.GetProperty("currencyId").GetString()!, (long)(data.GetProperty("totalAmount").GetDecimal() * 100m)));
        voucher.AssociatedVouchers!.Select(a => (a.Type, a.SalesPoint, a.Number)).Should().Equal(expected.RootElement.GetProperty("associatedVouchers").EnumerateArray().Select(a => (a.GetProperty("type").GetInt32(), a.GetProperty("salesPoint").GetInt32(), a.GetProperty("number").GetInt64())));
        Authorized(issued).Voucher.Amounts.SentTotal.Should().Be(expected.RootElement.GetProperty("sentTotal").GetInt64());
        preview.Amounts.SentTotal.Should().Be(150);
    }
}
