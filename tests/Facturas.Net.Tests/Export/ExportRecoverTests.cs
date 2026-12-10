using System.Text.Json.Nodes;
using System.Xml.Linq;
using AwesomeAssertions;
using Facturas.Net.Tests.Support;

namespace Facturas.Net.Tests.Export;

/// <summary>Bloques "recovery evidence", "complete fiscal identity on recovery" y "recovery through the WSFEX SOAP adapter" del original, más <c>RecoverExportAsync</c>.</summary>
public class ExportRecoverTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly XNamespace _ns = WsfexHarness.Namespace;

    [Fact]
    public async Task RecoversAnExportReservation_FromArcasRecord_WithoutSending()
    {
        using var fixture = new WsfexFixture();
        await fixture.Client.IssueAsync(WsfexFixture.Services(), WsfexFixture.Keyed("sale-1"), Ct);

        var result = await fixture.Client.RecoverExportAsync("sale-1", new RecoverOptions { IncludeRequest = true }, Ct);

        var authorized = result.Should().BeOfType<ExportIssueResult.Authorized>().Which;
        authorized.RecoveredByMatch.Should().BeTrue();
        authorized.Voucher.VoucherClass.Should().Be("E");
        (authorized.Voucher.RequestId, authorized.Voucher.Coordinates.Number, authorized.Voucher.Cae).Should().Be((41L, 1L, "75123456789012"));
        authorized.Recovery!.Lookup.RequestId.Should().Be(41);
        authorized.Recovery.Attempt.Should().BeOfType<WsfexAuthorizationOutcome.Indeterminate>().Which.Reason.Should().Be(IndeterminateReason.IncompleteResponse);
        (authorized.Request!.RequestId, authorized.Request.Number).Should().Be((41L, 1L));
        fixture.Arca.CallCount(FakeWsfex.Authorize).Should().Be(1);
        (await fixture.Client.RecoverExportAsync("sale-1", cancellationToken: Ct)).Request.Should().BeNull();
    }

    [Fact]
    public async Task AnswersIndeterminate_WhenAnExportReservationNeverReachedArca()
    {
        using var fixture = new WsfexFixture();
        fixture.Arca.OnceUnanswered();
        await fixture.Client.IssueAsync(WsfexFixture.Services(), WsfexFixture.Keyed("sale-1"), Ct);

        var result = await fixture.Client.RecoverExportAsync("sale-1", cancellationToken: Ct);

        var indeterminate = result.Should().BeOfType<ExportIssueResult.Indeterminate>().Which;
        indeterminate.Attempted.Should().Be(new VoucherCoordinates(5, VoucherType.ExportInvoiceE, 1));
        indeterminate.Lookup.Should().BeOfType<IndeterminateLookup.NotFound>();
        fixture.Arca.CallCount(FakeWsfex.Authorize).Should().Be(1);
    }

    [Fact]
    public async Task ALookupThatFails_IsAFailedIndeterminate_AndACancelledCallerIsAnAbortedOne()
    {
        using var fixture = new WsfexFixture();
        fixture.Arca.OnceUnanswered();
        await fixture.Client.IssueAsync(WsfexFixture.Services(), WsfexFixture.Keyed("sale-1"), Ct);
        fixture.Arca.Respond(FakeWsfex.Query, _ => throw new HttpRequestException("connection reset", null, System.Net.HttpStatusCode.ServiceUnavailable));
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        fixture.Arca.Respond(FakeWsfex.Query, _ =>
        {
            cts.Cancel();
            throw new OperationCanceledException(cts.Token);
        });

        var failed = await fixture.Client.RecoverExportAsync("sale-1", cancellationToken: Ct);
        var aborted = await fixture.Client.RecoverExportAsync("sale-1", cancellationToken: cts.Token);

        failed.Should().BeOfType<ExportIssueResult.Indeterminate>().Which.Lookup.Should().BeOfType<IndeterminateLookup.Failed>();
        aborted.Should().BeOfType<ExportIssueResult.Indeterminate>().Which.Lookup.Should().BeOfType<IndeterminateLookup.Aborted>();
    }

    [Fact]
    public async Task ARecoverNeverIssues_EvenWhenTheNumberIsEmpty()
    {
        using var fixture = new WsfexFixture();
        fixture.Arca.OnceUnanswered();
        await fixture.Client.IssueAsync(WsfexFixture.Services(), WsfexFixture.Keyed("sale-1"), Ct);

        for (var i = 0; i < 3; i++)
        {
            await fixture.Client.RecoverExportAsync("sale-1", cancellationToken: Ct);
        }

        fixture.Arca.CallCount(FakeWsfex.Authorize).Should().Be(1);
        fixture.Arca.CallCount(FakeWsfex.LastId).Should().Be(1);
    }

    [Fact]
    public async Task AReservationAlreadySent_StaysReadable_EvenIfItsVoucherNoLongerValidates()
    {
        var store = new InMemoryIdempotencyStore();
        using var fixture = new WsfexFixture(store: store);
        fixture.Arca.OnceLoseResponse();
        await fixture.Client.IssueAsync(WsfexFixture.Services(), WsfexFixture.Keyed("sale-1"), Ct);
        // El idioma guardado no pasa la validación de hoy, igual que el comprobante que ARCA tiene en ese número: el lector solo mira la estructura.
        var longName = new string('x', 400);
        var key = WsfexFixture.AttemptKey("sale-1");
        var record = JsonNode.Parse((await store.GetAsync(key, Ct))!)!;
        record["sent"]!["language"] = 7;
        await store.SetAsync(key, record.ToJsonString(), Ct);
        var stored = fixture.Arca.Voucher(5, 19, 1)!;
        stored.Element(_ns + "Idioma_cbte")!.Value = "7";
        fixture.Arca.Put(5, 19, 1, stored);

        var recovered = await fixture.Client.RecoverExportAsync("sale-1", cancellationToken: Ct);
        var replayed = await fixture.Client.IssueAsync(WsfexFixture.Services(), WsfexFixture.Keyed("sale-1"), Ct);

        recovered.Should().BeOfType<ExportIssueResult.Authorized>().Which.Voucher.Coordinates.Number.Should().Be(1);
        replayed.Should().BeOfType<ExportIssueResult.Authorized>().Which.Voucher.Coordinates.Number.Should().Be(1);
    }

    [Fact]
    public async Task ARecoverReadsItsReservationOnce_AndRequiresIt()
    {
        var store = new ScriptedStore(new InMemoryIdempotencyStore());
        using var fixture = new WsfexFixture(store: store);

        var error = (await ((Func<Task>)(() => fixture.Client.RecoverExportAsync("missing", cancellationToken: Ct))).Should().ThrowAsync<ArcaValidationException>()).Which;

        error.Code.Should().Be(ArcaValidationCodes.ReservationNotFound);
        store.Reads(WsfexFixture.AttemptKey("missing")).Should().Be(1);
    }

    [Fact]
    public async Task ARecoverRequiresAStore_AndAValidKey()
    {
        using var noStore = new WsfexFixture(withStore: false);
        using var fixture = new WsfexFixture();

        await ((Func<Task>)(() => noStore.Client.RecoverExportAsync("sale-1", cancellationToken: Ct))).Should().ThrowAsync<ArcaConfigurationException>();
        var empty = (await ((Func<Task>)(() => fixture.Client.RecoverExportAsync(string.Empty, cancellationToken: Ct))).Should().ThrowAsync<ArcaValidationException>()).Which;
        var represented = (await ((Func<Task>)(() => fixture.Client.RecoverExportAsync("sale-1", new RecoverOptions { RepresentedTaxId = "abc" }, Ct))).Should().ThrowAsync<ArcaValidationException>()).Which;

        empty.Field.Should().Be("idempotencyKey");
        represented.Field.Should().Be("options.representedTaxId");
    }

    [Fact]
    public async Task ARecoverForAnotherRepresentedTaxpayer_IsAMismatch()
    {
        using var fixture = new WsfexFixture();
        await fixture.Client.IssueAsync(WsfexFixture.Services(), WsfexFixture.Keyed("sale-1"), Ct);

        var error = (await ((Func<Task>)(() => fixture.Client.RecoverExportAsync("sale-1", new RecoverOptions { RepresentedTaxId = "20304050607" }, Ct))).Should().ThrowAsync<ArcaValidationException>()).Which;

        error.Code.Should().Be(ArcaValidationCodes.IdempotencyMismatch);
    }

    [Fact]
    public async Task ARecoverOfADomesticReservation_NamesRecoverAsync()
    {
        var store = new InMemoryIdempotencyStore();
        using var fixture = new WsfexFixture(store: store);
        await store.SetAsync(WsfexFixture.AttemptKey("sale-1"), await ExportKeyedTests.DomesticRecordAsync(), Ct);

        var error = (await ((Func<Task>)(() => fixture.Client.RecoverExportAsync("sale-1", cancellationToken: Ct))).Should().ThrowAsync<ArcaValidationException>()).Which;

        error.Code.Should().Be(ArcaValidationCodes.IdempotencyMismatch);
        error.Message.Should().Contain("RecoverAsync");
        fixture.Arca.Operations.Should().BeEmpty();
    }

    [Fact]
    public async Task ACorruptReservation_IsPreservedForReconciliation()
    {
        var store = new InMemoryIdempotencyStore();
        using var fixture = new WsfexFixture(store: store);
        await store.SetAsync(WsfexFixture.AttemptKey("sale-1"), "{\"v\":2,\"service\":\"wsfex\"}", Ct);
        await store.SetAsync(WsfexFixture.AttemptKey("sale-2"), "not json", Ct);

        var corrupt = (await ((Func<Task>)(() => fixture.Client.RecoverExportAsync("sale-1", cancellationToken: Ct))).Should().ThrowAsync<ArcaConfigurationException>()).Which;
        await ((Func<Task>)(() => fixture.Client.RecoverExportAsync("sale-2", cancellationToken: Ct))).Should().ThrowAsync<ArcaConfigurationException>();
        await ((Func<Task>)(() => fixture.Client.IssueAsync(WsfexFixture.Services(), WsfexFixture.Keyed("sale-1"), Ct))).Should().ThrowAsync<ArcaConfigurationException>();

        corrupt.Message.Should().Be("Invalid ARCA reservation record; preserve it for reconciliation.");
        (await store.GetAsync(WsfexFixture.AttemptKey("sale-1"), Ct)).Should().Be("{\"v\":2,\"service\":\"wsfex\"}");
    }

    [Fact]
    public async Task ARecoverRecoversWithTheRequestIdARetryMovedUnderTheLock()
    {
        var store = new StaleOnceStore(new InMemoryIdempotencyStore());
        using var fixture = new WsfexFixture(store: store);
        fixture.Arca.Respond(FakeWsfex.Authorize, _ =>
        {
            fixture.Arca.SetLastId(41);
            return FakeWsfex.Collision(41);
        });
        await fixture.Client.IssueAsync(WsfexFixture.Services(), WsfexFixture.Keyed("sale-a"), Ct);
        var moved = (await store.GetAsync(WsfexFixture.AttemptKey("sale-a"), Ct))!;
        moved.Should().Contain("\"requestId\":42");
        store.ServeOnce(WsfexFixture.AttemptKey("sale-a"), moved.Replace("\"requestId\":42", "\"requestId\":41", StringComparison.Ordinal));

        var result = await fixture.Client.RecoverExportAsync("sale-a", cancellationToken: Ct);

        result.Should().BeOfType<ExportIssueResult.Authorized>().Which.Voucher.RequestId.Should().Be(42);
    }

    [Fact]
    public async Task RefusesAReusedRequestId_ForAnotherReceiverTaxId()
    {
        using var fixture = new WsfexFixture();
        fixture.Arca.OnceStoreEditedAndLoseResponse(body => FakeWsfex.With(body, "Id_impositivo", "OTRO-123"));

        var result = await fixture.Client.IssueAsync(WsfexFixture.Services(), WsfexFixture.Keyed("sale-a"), Ct);

        var conflict = result.Should().BeOfType<ExportIssueResult.Conflict>().Which;
        (conflict.Found.RequestId, conflict.Found.ReceiverTaxId).Should().Be((41L, "OTRO-123"));
    }

    [Fact]
    public async Task StaysIndeterminate_WhenArcasRecordCarriesNoCae()
    {
        using var fixture = new WsfexFixture();
        fixture.Arca.Respond(FakeWsfex.Authorize, body =>
        {
            fixture.Arca.Approve(body);
            var stored = new XElement(fixture.Arca.Voucher(5, 19, 1)!);
            stored.Element(_ns + "Cae")!.Remove();
            stored.Element(_ns + "Fch_venc_Cae")!.Remove();
            fixture.Arca.Put(5, 19, 1, stored);
            throw new HttpRequestException("response lost", null, System.Net.HttpStatusCode.BadGateway);
        });

        var result = await fixture.Client.IssueAsync(WsfexFixture.Services(), cancellationToken: Ct);

        result.Should().BeOfType<ExportIssueResult.Indeterminate>().Which.Lookup.Should().BeOfType<IndeterminateLookup.Incomplete>();
    }

    [Fact]
    public async Task StaysIndeterminate_WhenArcasRecordIsNotApproved()
    {
        using var fixture = new WsfexFixture();
        fixture.Arca.Respond(FakeWsfex.Authorize, body =>
        {
            fixture.Arca.Approve(body);
            var stored = new XElement(fixture.Arca.Voucher(5, 19, 1)!);
            stored.Element(_ns + "Resultado")!.Value = "R";
            fixture.Arca.Put(5, 19, 1, stored);
            throw new HttpRequestException("response lost", null, System.Net.HttpStatusCode.BadGateway);
        });

        var result = await fixture.Client.IssueAsync(WsfexFixture.Services(), cancellationToken: Ct);

        result.Should().BeOfType<ExportIssueResult.Indeterminate>().Which.Lookup.Should().BeOfType<IndeterminateLookup.Incomplete>();
    }

    public static TheoryData<string, Func<XElement, XElement>> Differences => new()
    {
        { "exchange rate", op => FakeWsfex.With(op, "Moneda_ctz", "1500") },
        { "line quantity", op => FakeWsfex.WithItemField(op, "Pro_qty", "1") },
        { "line price", op => FakeWsfex.WithItemField(op, "Pro_precio_uni", "1500") },
        { "line amount", op => FakeWsfex.WithItemField(op, "Pro_total_item", "1499.99") },
        { "observations", op => FakeWsfex.With(op, "Obs", "Otra operación") },
        { "language", op => FakeWsfex.With(op, "Idioma_cbte", "2") },
        { "receiver name", op => FakeWsfex.With(op, "Cliente", "Otro") },
        { "address", op => FakeWsfex.With(op, "Domicilio_cliente", "Otra calle") },
        { "destination", op => FakeWsfex.With(op, "Dst_cmp", "204") },
        { "currency", op => FakeWsfex.With(op, "Moneda_Id", "EUR") },
        { "payment terms", op => FakeWsfex.With(op, "Forma_pago", "Contado") },
        { "payment date", op => FakeWsfex.With(op, "Fecha_pago", "20261016") },
        { "voucher date", op => FakeWsfex.With(op, "Fecha_cbte", "20261001") },
        { "total", op => FakeWsfex.With(op, "Imp_total", "1499.99") },
        { "export type", op => FakeWsfex.With(op, "Tipo_expo", "4") },
        { "commercial observations", op => FakeWsfex.With(op, "Obs_comerciales", "Otra") },
    };

    [Theory]
    [MemberData(nameof(Differences))]
    public async Task RefusesAStoredVoucherWithAnotherField(string field, Func<XElement, XElement> change)
    {
        using var fixture = new WsfexFixture();
        fixture.Arca.OnceStoreEditedAndLoseResponse(change);

        var result = await fixture.Client.IssueAsync(WsfexFixture.Services(), cancellationToken: Ct);

        var conflict = result.Should().BeOfType<ExportIssueResult.Conflict>(because: field).Which;
        conflict.Found.RequestId.Should().Be(41);
        conflict.Reason.Should().Be("ARCA stored different fiscal fields under this request id");
    }

    [Fact]
    public async Task AcceptsTheSameDecimals_HoweverArcaSpellsThem()
    {
        using var fixture = new WsfexFixture();
        fixture.Arca.OnceStoreEditedAndLoseResponse(op => FakeWsfex.WithItemField(FakeWsfex.WithItemField(FakeWsfex.With(op, "Moneda_ctz", "1450.500000"), "Pro_precio_uni", "750.00"), "Pro_qty", "2.0"));

        var result = await fixture.Client.IssueAsync(WsfexFixture.Services(), cancellationToken: Ct);

        result.Should().BeOfType<ExportIssueResult.Authorized>().Which.RecoveredByMatch.Should().BeTrue();
    }

    [Fact]
    public async Task MatchesAMultiLineDescription_AfterXmlTurnsCrlfIntoLf()
    {
        using var fixture = new WsfexFixture();
        var request = WsfexFixture.Services() with
        {
            Items = [new ExportItem { Description = "Linea 1\r\nLinea 2 ", Unit = 7, Quantity = 2m, UnitPrice = 750m, Amount = 150_000 }],
        };
        fixture.Arca.OnceStoreEditedAndLoseResponse(op => FakeWsfex.WithItemField(op, "Pro_ds", "Linea 1\nLinea 2"));

        var result = await fixture.Client.IssueAsync(request, cancellationToken: Ct);

        result.Should().BeOfType<ExportIssueResult.Authorized>().Which.RecoveredByMatch.Should().BeTrue();
    }

    [Fact]
    public async Task MatchesGoodsSentWithoutAnIncotermsDetail_WhenArcaReportsItAsZero()
    {
        using var fixture = new WsfexFixture();
        fixture.Arca.OnceLoseResponse();

        var result = await fixture.Client.IssueAsync(WsfexFixture.Goods(), cancellationToken: Ct);

        var authorized = result.Should().BeOfType<ExportIssueResult.Authorized>().Which;
        authorized.RecoveredByMatch.Should().BeTrue();
        authorized.Voucher.Coordinates.Should().Be(new VoucherCoordinates(5, VoucherType.ExportInvoiceE, 1));
        fixture.Arca.Voucher(5, 19, 1)!.Element(_ns + "Incoterms_Ds")!.Value.Should().Be("0");
    }

    [Fact]
    public async Task MatchesGoodsSentWithAnIncotermsDetailOfZero()
    {
        using var fixture = new WsfexFixture();
        fixture.Arca.OnceLoseResponse();
        var request = WsfexFixture.Goods() with { Export = new ExportOfGoods { Incoterms = "FOB", IncotermsDetail = "0" } };

        var result = await fixture.Client.IssueAsync(request, cancellationToken: Ct);

        result.Should().BeOfType<ExportIssueResult.Authorized>().Which.RecoveredByMatch.Should().BeTrue();
    }
}
