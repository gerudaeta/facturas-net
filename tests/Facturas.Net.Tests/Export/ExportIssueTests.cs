using System.Text.Json;
using System.Text.Json.Nodes;
using AwesomeAssertions;
using Facturas.Net.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace Facturas.Net.Tests.Export;

/// <summary>Bloque "issue() with an export input" del original: la emisión sin clave de una factura E por WSFEX.</summary>
public class ExportIssueTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly VoucherCoordinates _first = new(5, VoucherType.ExportInvoiceE, 1);

    [Fact]
    public async Task ReadsTheNumberAndTheRequestId_AndAuthorizesThroughWsfex()
    {
        using var fixture = new WsfexFixture();

        var result = await fixture.Client.IssueAsync(WsfexFixture.Services(), cancellationToken: Ct);

        fixture.Arca.Sent().Should().Equal((41L, 1L));
        var authorized = result.Should().BeOfType<ExportIssueResult.Authorized>().Which;
        authorized.RecoveredByMatch.Should().BeFalse();
        authorized.Recovery.Should().BeNull();
        authorized.Authorization.Should().BeOfType<WsfexAuthorizationOutcome.Authorized>();
        var voucher = authorized.Voucher;
        voucher.Coordinates.Should().Be(_first);
        voucher.VoucherClass.Should().Be("E");
        voucher.RequestId.Should().Be(41);
        voucher.Date.Should().Be(new DateOnly(2026, 10, 2));
        (voucher.Cae, voucher.CaeExpiry).Should().Be(("75123456789012", new DateOnly(2026, 10, 12)));
        voucher.Amounts.Should().Be(new IssueAmounts(150_000, 150_000, 0));
        voucher.Header.Should().BeEquivalentTo(
            new ExportHeader(ExportType.Services, 203, "Joao Da Silva", "Rua 76 km 34.5 Alagoas", "DOL", ExportLanguage.Spanish)
            {
                ReceiverTaxId = "PJ54482221-l",
                ExchangeRate = 1450.5m,
                PaymentTerms = "Transferencia bancaria",
                PaymentDate = new DateOnly(2026, 10, 15),
            });
        using var qr = JsonDocument.Parse(voucher.QrPayload!);
        qr.RootElement.GetProperty("cuit").GetInt64().Should().Be(20_123_456_786);
        qr.RootElement.GetProperty("tipoCmp").GetInt32().Should().Be(19);
        qr.RootElement.GetProperty("nroCmp").GetInt64().Should().Be(1);
        qr.RootElement.GetProperty("importe").GetDecimal().Should().Be(1500m);
        qr.RootElement.GetProperty("moneda").GetString().Should().Be("DOL");
        qr.RootElement.GetProperty("ctz").GetDecimal().Should().Be(1450.5m);
        qr.RootElement.TryGetProperty("tipoDocRec", out _).Should().BeFalse();
        voucher.Qr.Should().StartWith("https://www.arca.gob.ar/fe/qr/?p=");
        fixture.Arca.VerifyOnlyWsfex();
    }

    [Fact]
    public async Task IncludeRequest_ReturnsTheVoucherWithTheIdAndNumberItTook()
    {
        using var fixture = new WsfexFixture();

        var result = await fixture.Client.IssueAsync(WsfexFixture.Services(), new IssueOptions { IncludeRequest = true }, Ct);

        var request = result.Request.Should().NotBeNull().And.Subject.As<ExportSentRequest>();
        (request.RequestId, request.Number).Should().Be((41L, 1L));
        (request.Voucher.VoucherType, request.Voucher.ExportType, request.Voucher.TotalAmount).Should().Be((19, 2, 150_000L));
        (await fixture.Client.IssueAsync(WsfexFixture.Services(), cancellationToken: Ct)).Request.Should().BeNull();
    }

    [Fact]
    public async Task RefusesAWsfeServiceOrAReservedNumber_BeforeAnyCall()
    {
        using var fixture = new WsfexFixture();

        var service = (await ((Func<Task>)(() => fixture.Client.IssueAsync(WsfexFixture.Services(), new IssueOptions { Service = IssuanceService.Wsmtxca }, Ct))).Should().ThrowAsync<ArcaValidationException>()).Which;
        var number = (await ((Func<Task>)(() => fixture.Client.IssueAsync(WsfexFixture.Services(), new IssueOptions { Number = 3 }, Ct))).Should().ThrowAsync<ArcaValidationException>()).Which;

        service.Field.Should().Be("options.service");
        service.Code.Should().Be(ArcaValidationCodes.InvalidValue);
        number.Field.Should().Be("options.number");
        fixture.Arca.Operations.Should().BeEmpty();
    }

    [Fact]
    public async Task InvalidOptionsAndRequests_AreRefusedBeforeAnyCall()
    {
        using var fixture = new WsfexFixture();

        var represented = (await ((Func<Task>)(() => fixture.Client.IssueAsync(WsfexFixture.Services(), new IssueOptions { RepresentedTaxId = "123" }, Ct))).Should().ThrowAsync<ArcaValidationException>()).Which;
        var key = (await ((Func<Task>)(() => fixture.Client.IssueAsync(WsfexFixture.Services(), new IssueOptions { IdempotencyKey = string.Empty }, Ct))).Should().ThrowAsync<ArcaValidationException>()).Which;
        var date = (await ((Func<Task>)(() => fixture.Client.IssueAsync(WsfexFixture.Services() with { Date = new DateOnly(2026, 9, 1) }, cancellationToken: Ct))).Should().ThrowAsync<ArcaValidationException>()).Which;

        represented.Field.Should().Be("options.representedTaxId");
        key.Field.Should().Be("options.idempotencyKey");
        date.Code.Should().Be(ArcaValidationCodes.DateOutsideWindow);
        fixture.Arca.Operations.Should().BeEmpty();
    }

    [Fact]
    public async Task ArcasValidationError_IsReturnedAsARejection()
    {
        using var fixture = new WsfexFixture();
        fixture.Arca.Once(FakeWsfex.Authorize, FakeWsfex.Failed(1510, "Punto de venta no habilitado"));

        var result = await fixture.Client.IssueAsync(WsfexFixture.Services(), cancellationToken: Ct);

        var rejected = result.Should().BeOfType<ExportIssueResult.Rejected>().Which;
        rejected.Attempted.Should().Be(_first);
        rejected.Issues.Should().ContainSingle().Which.Code.Should().Be(1510);
        rejected.Authorization.Should().BeOfType<WsfexAuthorizationOutcome.Rejected>();
    }

    [Fact]
    public async Task ARejectionWithoutSequenceErrorNeverLooksTheNumberUp()
    {
        using var fixture = new WsfexFixture();
        fixture.Arca.Once(FakeWsfex.Authorize, FakeWsfex.Failed(1510, "Punto de venta no habilitado"));

        await fixture.Client.IssueAsync(WsfexFixture.Services(), cancellationToken: Ct);

        fixture.Arca.CallCount(FakeWsfex.Query).Should().Be(0);
    }

    [Fact]
    public async Task ARejectionForAnOutOfSequenceNumber_IsLookedUp_AndANumberNobodyHoldsStaysRejected()
    {
        using var fixture = new WsfexFixture();
        fixture.Arca.Once(FakeWsfex.Authorize, FakeWsfex.Failed(1535, "Comprobante fuera de secuencia"));

        var result = await fixture.Client.IssueAsync(WsfexFixture.Services(), cancellationToken: Ct);

        result.Should().BeOfType<ExportIssueResult.Rejected>().Which.Issues.Should().ContainSingle().Which.Code.Should().Be(1535);
        fixture.Arca.CallCount(FakeWsfex.Query).Should().Be(1);
    }

    [Fact]
    public async Task ARejectionForAnOutOfSequenceNumber_IsAConflict_WhenAnotherRequestHoldsIt()
    {
        using var fixture = new WsfexFixture();
        fixture.Arca.Respond(FakeWsfex.Authorize, body =>
        {
            fixture.Arca.Approve(FakeWsfex.With(body, "Id", "99"));
            return FakeWsfex.Failed(1535, "Comprobante fuera de secuencia");
        });

        var result = await fixture.Client.IssueAsync(WsfexFixture.Services(), cancellationToken: Ct);

        var conflict = result.Should().BeOfType<ExportIssueResult.Conflict>().Which;
        conflict.Found.RequestId.Should().Be(99);
        conflict.Reason.Should().Be("Another request holds this voucher number");
        conflict.Attempt.Should().BeOfType<WsfexAuthorizationOutcome.Rejected>();
    }

    [Fact]
    public async Task RetriesOnceWithAFreshTicket_AfterAnAuthenticationRejection()
    {
        using var fixture = new WsfexFixture();
        fixture.Arca.Once(FakeWsfex.Authorize, FakeWsfex.Failed(1000, "Usuario no autorizado a realizar esta operación"));

        var result = await fixture.Client.IssueAsync(WsfexFixture.Services(), cancellationToken: Ct);

        result.Should().BeOfType<ExportIssueResult.Authorized>();
        fixture.Arca.Sent().Should().Equal((41L, 1L), (41L, 1L));
        fixture.Arca.Logins.Should().Be(2);
    }

    [Fact]
    public async Task DoesNotRefreshTheTicketTwice_WhenTheCallerAlreadyForcedIt()
    {
        using var fixture = new WsfexFixture();
        fixture.Arca.Once(FakeWsfex.Authorize, FakeWsfex.Failed(1000, "Usuario no autorizado a realizar esta operación"));

        var result = await fixture.Client.IssueAsync(WsfexFixture.Services(), new IssueOptions { ForceRefresh = true }, Ct);

        var indeterminate = result.Should().BeOfType<ExportIssueResult.Indeterminate>().Which;
        indeterminate.Lookup.Should().BeOfType<IndeterminateLookup.NotFound>();
        indeterminate.Attempt.Should().BeOfType<WsfexAuthorizationOutcome.Indeterminate>().Which.Reason.Should().Be(IndeterminateReason.AuthenticationRejected);
        fixture.Arca.Sent().Should().ContainSingle();
    }

    [Fact]
    public async Task RecoversAnUnansweredSend_ByTheRequestIdArcaStored()
    {
        using var fixture = new WsfexFixture();
        fixture.Arca.OnceLoseResponse();

        var result = await fixture.Client.IssueAsync(WsfexFixture.Services(), cancellationToken: Ct);

        var authorized = result.Should().BeOfType<ExportIssueResult.Authorized>().Which;
        authorized.RecoveredByMatch.Should().BeTrue();
        authorized.Authorization.Should().BeNull();
        (authorized.Voucher.RequestId, authorized.Voucher.Coordinates.Number).Should().Be((41L, 1L));
        (authorized.Recovery!.Lookup.RequestId, authorized.Recovery.Lookup.Number).Should().Be((41L, 1L));
        authorized.Recovery.Attempt.Should().BeOfType<WsfexAuthorizationOutcome.Indeterminate>().Which.Reason.Should().Be(IndeterminateReason.TransportError);
        authorized.Voucher.Qr.Should().NotBeNull();
    }

    [Fact]
    public async Task AnswersIndeterminate_WhenArcaHasNoVoucherAtTheNumber()
    {
        using var fixture = new WsfexFixture();
        fixture.Arca.OnceUnanswered();

        var result = await fixture.Client.IssueAsync(WsfexFixture.Services(), cancellationToken: Ct);

        var indeterminate = result.Should().BeOfType<ExportIssueResult.Indeterminate>().Which;
        indeterminate.Lookup.Should().BeOfType<IndeterminateLookup.NotFound>();
        indeterminate.Attempted.Should().Be(_first);
    }

    [Fact]
    public async Task AnswersIndeterminate_WithAFailedLookup_WhenTheLookupFails()
    {
        using var fixture = new WsfexFixture();
        fixture.Arca.OnceUnanswered();
        fixture.Arca.Respond(FakeWsfex.Query, _ => throw new HttpRequestException("connection reset", null, System.Net.HttpStatusCode.ServiceUnavailable));

        var result = await fixture.Client.IssueAsync(WsfexFixture.Services(), cancellationToken: Ct);

        var indeterminate = result.Should().BeOfType<ExportIssueResult.Indeterminate>().Which;
        indeterminate.Lookup.Should().BeOfType<IndeterminateLookup.Failed>().Which.Error.Name.Should().Be(nameof(ArcaTransportException));
    }

    [Fact]
    public async Task ACancelledCallerAfterTheSend_IsAnAbortedIndeterminate()
    {
        using var fixture = new WsfexFixture();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        fixture.Arca.Respond(FakeWsfex.Authorize, _ =>
        {
            cts.Cancel();
            throw new OperationCanceledException(cts.Token);
        });

        var result = await fixture.Client.IssueAsync(WsfexFixture.Services(), cancellationToken: cts.Token);

        result.Should().BeOfType<ExportIssueResult.Indeterminate>().Which.Lookup.Should().BeOfType<IndeterminateLookup.Aborted>();
        fixture.Arca.CallCount(FakeWsfex.Query).Should().Be(0);
    }

    [Fact]
    public async Task ReportsAConflict_WhenAnotherRequestHoldsTheNumber()
    {
        using var fixture = new WsfexFixture();
        fixture.Arca.OnceStoreEditedAndLoseResponse(body => FakeWsfex.With(FakeWsfex.With(body, "Id", "99"), "Cliente", "Otro"));

        var result = await fixture.Client.IssueAsync(WsfexFixture.Services(), cancellationToken: Ct);

        var conflict = result.Should().BeOfType<ExportIssueResult.Conflict>().Which;
        (conflict.Found.RequestId, conflict.Found.ReceiverName).Should().Be((99L, "Otro"));
        conflict.Reason.Should().Be("Another request holds this voucher number");
        conflict.Attempted.Should().Be(_first);
    }

    [Fact]
    public async Task TakesANewRequestId_WhenArcaAnswersAnotherRequestsVoucher()
    {
        var store = new InMemoryIdempotencyStore();
        using var fixture = new WsfexFixture(store: store);
        fixture.Arca.Respond(FakeWsfex.Authorize, _ =>
        {
            // Alguien fuera de este store mandó el id 41 primero, para otro número.
            fixture.Arca.SetLastId(41);
            return FakeWsfex.Collision(41);
        });

        var result = await fixture.Client.IssueAsync(WsfexFixture.Services(), WsfexFixture.Keyed("sale-1"), Ct);

        var authorized = result.Should().BeOfType<ExportIssueResult.Authorized>().Which;
        (authorized.Voucher.RequestId, authorized.Voucher.Coordinates.Number).Should().Be((42L, 1L));
        fixture.Arca.Sent().Select(s => s.Id).Should().Equal(41, 42);
        using var record = JsonDocument.Parse((await store.GetAsync(WsfexFixture.AttemptKey("sale-1"), Ct))!);
        record.RootElement.GetProperty("service").GetString().Should().Be("wsfex");
        record.RootElement.GetProperty("requestId").GetInt64().Should().Be(42);
        record.RootElement.GetProperty("number").GetInt64().Should().Be(1);
    }

    [Fact]
    public async Task TakesANewRequestId_AlsoWithoutAKey()
    {
        using var fixture = new WsfexFixture(withStore: false);
        fixture.Arca.Respond(FakeWsfex.Authorize, _ =>
        {
            fixture.Arca.SetLastId(41);
            return FakeWsfex.Collision(41);
        });

        var result = await fixture.Client.IssueAsync(WsfexFixture.Services(), cancellationToken: Ct);

        result.Should().BeOfType<ExportIssueResult.Authorized>().Which.Voucher.RequestId.Should().Be(42);
    }

    [Fact]
    public async Task FailsClearly_WhenAFreshRequestIdCollidesTwice()
    {
        using var fixture = new WsfexFixture();
        fixture.Arca.Respond(FakeWsfex.Authorize, _ => FakeWsfex.Collision(41));
        fixture.Arca.Respond(FakeWsfex.Authorize, _ => FakeWsfex.Collision(42));

        var error = (await ((Func<Task>)(() => fixture.Client.IssueAsync(WsfexFixture.Services(), cancellationToken: Ct))).Should().ThrowAsync<ArcaConfigurationException>()).Which;

        error.Message.Should().Be("WSFEX answered a reused id twice.");
    }

    [Fact]
    public async Task ADirectAuthorizationThatEchoesAnotherRequest_IsNeverTrusted()
    {
        using var fixture = new WsfexFixture();
        // Aprobado sin reproceso pero con el eco de otro número: decide el comprobante que ARCA tiene en el número enviado.
        fixture.Arca.Once(FakeWsfex.Authorize, FakeWsfex.Authorized(41, 5, 19, 9));

        var result = await fixture.Client.IssueAsync(WsfexFixture.Services(), cancellationToken: Ct);

        result.Should().BeOfType<ExportIssueResult.Indeterminate>().Which.Lookup.Should().BeOfType<IndeterminateLookup.NotFound>();
        fixture.Arca.CallCount(FakeWsfex.Query).Should().Be(1);
    }

    [Fact]
    public async Task StopsWaitingForTheInProcessLock_WhenTheCallerAborts()
    {
        using var fixture = new WsfexFixture(withStore: false);
        var gate = new TaskCompletionSource<HttpResponseMessage?>();
        fixture.Arca.Once(FakeWsfex.LastId, _ => gate.Task);
        var holder = fixture.Client.IssueAsync(WsfexFixture.Services(), cancellationToken: Ct);
        await WsfexFixture.WaitUntilAsync(() => fixture.Arca.CallCount(FakeWsfex.LastId) == 1);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        var waiter = fixture.Client.IssueAsync(WsfexFixture.Services(), cancellationToken: cts.Token);
        await cts.CancelAsync();

        await ((Func<Task>)(() => waiter)).Should().ThrowAsync<OperationCanceledException>();
        gate.SetResult(null);
        (await holder).Should().BeOfType<ExportIssueResult.Authorized>();
        fixture.Arca.Sent().Should().ContainSingle();
    }

    [Fact]
    public async Task KeepsLaterCallersBehindTheHolder_WhenTheLastWaiterAborts()
    {
        using var fixture = new WsfexFixture(withStore: false);
        var gate = new TaskCompletionSource<HttpResponseMessage?>();
        fixture.Arca.Once(FakeWsfex.LastId, _ => gate.Task);
        var holder = fixture.Client.IssueAsync(WsfexFixture.Services(), cancellationToken: Ct);
        await WsfexFixture.WaitUntilAsync(() => fixture.Arca.CallCount(FakeWsfex.LastId) == 1);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var waiter = fixture.Client.IssueAsync(WsfexFixture.Services(), cancellationToken: cts.Token);
        await cts.CancelAsync();
        await ((Func<Task>)(() => waiter)).Should().ThrowAsync<OperationCanceledException>();

        var later = fixture.Client.IssueAsync(WsfexFixture.Services(), cancellationToken: Ct);
        await Task.Delay(100, Ct);

        // El titular ya leyó su número: el siguiente llamador todavía no puede haber leído el suyo.
        fixture.Arca.CallCount(FakeWsfex.LastVoucher).Should().Be(1);
        gate.SetResult(null);
        (await holder).Should().BeOfType<ExportIssueResult.Authorized>().Which.Voucher.Coordinates.Number.Should().Be(1);
        (await later).Should().BeOfType<ExportIssueResult.Authorized>().Which.Voucher.Coordinates.Number.Should().Be(2);
    }

    [Fact]
    public async Task TwoClientsWithoutAStore_ShareTheLockAndTheRequestIdMarker()
    {
        // Sin store, el lock y el marcador son de todo el proceso: este es el único test que usa el estado compartido (el resto aísla el suyo).
        using var arca = new FakeWsfex();
        using var http = new FakeHttpClientFactory(arca);
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 10, 2, 15, 0, 0, TimeSpan.Zero));
        ArcaClient NewClient() => new(
            http,
            new ArcaOptions
            {
                TaxId = WsfexFixture.TaxId,
                Environment = ArcaEnvironment.Test,
                CertificatePem = FakeArca.Certificate.CertificatePem,
                PrivateKeyPem = FakeArca.Certificate.PrivateKeyPem,
            },
            time);
        var gate = new TaskCompletionSource<HttpResponseMessage?>();
        arca.Once(FakeWsfex.Authorize, _ => gate.Task);
        var first = NewClient().IssueAsync(WsfexFixture.Services(), cancellationToken: Ct);
        await WsfexFixture.WaitUntilAsync(() => arca.CallCount(FakeWsfex.Authorize) == 1);

        var second = NewClient().IssueAsync(WsfexFixture.Services(), cancellationToken: Ct);
        await Task.Delay(100, Ct);
        gate.SetResult(null);
        var results = await Task.WhenAll(first, second);

        var vouchers = results.Select(r => r.Should().BeOfType<ExportIssueResult.Authorized>().Which.Voucher).ToList();
        vouchers.Select(v => v.RequestId).Order().Should().Equal(41L, 42L);
        vouchers.Select(v => v.Coordinates.Number).Order().Should().Equal(1L, 2L);
        arca.Sent().Should().HaveCount(2);
    }

    [Fact]
    public async Task ReturnsTheAuthorization_WhenTheStoredVoucherHasNoDate()
    {
        var store = new InMemoryIdempotencyStore();
        using var fixture = new WsfexFixture(store: store);
        fixture.Arca.OnceUnanswered();
        await fixture.Client.IssueAsync(WsfexFixture.Services(), WsfexFixture.Keyed("sale-1"), Ct);
        var key = WsfexFixture.AttemptKey("sale-1");
        var record = JsonNode.Parse((await store.GetAsync(key, Ct))!)!;
        record["sent"]!.AsObject().Remove("voucherDate");
        await store.SetAsync(key, record.ToJsonString(), Ct);

        var result = await fixture.Client.IssueAsync(WsfexFixture.Services(), WsfexFixture.Keyed("sale-1"), Ct);

        // Ya autorizado por ARCA: la fecha que falta en lo guardado se toma de la que ARCA devolvió.
        result.Should().BeOfType<ExportIssueResult.Authorized>().Which.Voucher.Date.Should().Be(new DateOnly(2026, 10, 2));
    }

    [Fact]
    public async Task ARequestIdOverTheMaximum_IsAConfigurationError_BeforeSending()
    {
        using var fixture = new WsfexFixture(withStore: false);
        fixture.Arca.SetLastId(999_999_999_999_999);

        var error = (await ((Func<Task>)(() => fixture.Client.IssueAsync(WsfexFixture.Services(), cancellationToken: Ct))).Should().ThrowAsync<ArcaConfigurationException>()).Which;

        error.Message.Should().Be("WSFEX request ids are exhausted.");
        fixture.Arca.CallCount(FakeWsfex.Authorize).Should().Be(0);
    }

    [Fact]
    public async Task ANumberPastTheMaximum_IsAServiceError_BeforeSending()
    {
        using var fixture = new WsfexFixture();
        fixture.Arca.Respond(FakeWsfex.LastVoucher, _ => FakeWsfex.LastNumber(99_999_999));

        await ((Func<Task>)(() => fixture.Client.IssueAsync(WsfexFixture.Services(), WsfexFixture.Keyed("sale-1"), Ct))).Should().ThrowAsync<ArcaServiceException>();

        fixture.Arca.CallCount(FakeWsfex.Authorize).Should().Be(0);
        (await fixture.Store!.GetAsync(WsfexFixture.AttemptKey("sale-1"), Ct)).Should().BeNull();
    }
}
