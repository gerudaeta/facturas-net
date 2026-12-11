using System.Text.Json;
using AwesomeAssertions;
using Facturas.Net.Tests.Support;

namespace Facturas.Net.Tests.Export;

/// <summary>Bloques "keyed export issuance", "request id ownership" y "keyed replays use what was stored", más los casos de caos del motor doméstico.</summary>
public class ExportKeyedTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static IssueRequest Domestic() => new()
    {
        Issuer = IssuerCondition.Monotributo,
        SalesPoint = 1,
        To = Receiver.FinalConsumer(),
        Items = [LineItem.Plain(100)],
    };

    /// <summary>El registro de una reserva doméstica real (la clave del store no forma parte de su contenido).</summary>
    internal static async Task<string> DomesticRecordAsync()
    {
        using var domestic = new IssueFixture();
        await domestic.Client.IssueAsync(IssueFixture.Request(), new IssueOptions { IdempotencyKey = "sale-1" }, Ct);
        return (await domestic.Store!.GetAsync(IssueFixture.AttemptKey("sale-1"), Ct))!;
    }

    [Fact]
    public async Task ReplaysTheSameRequestIdAndNumber_AndArcaAnswersItsRecord()
    {
        using var fixture = new WsfexFixture();

        var first = await fixture.Client.IssueAsync(WsfexFixture.Services(), WsfexFixture.Keyed("sale-1"), Ct);
        var again = await fixture.Client.IssueAsync(WsfexFixture.Services(), WsfexFixture.Keyed("sale-1"), Ct);

        first.Should().BeOfType<ExportIssueResult.Authorized>();
        var replayed = again.Should().BeOfType<ExportIssueResult.Authorized>().Which;
        (replayed.Voucher.RequestId, replayed.Voucher.Coordinates.Number).Should().Be((41L, 1L));
        fixture.Arca.CallCount(FakeWsfex.LastId).Should().Be(1);
        fixture.Arca.Sent().Should().Equal((41L, 1L), (41L, 1L));
    }

    [Fact]
    public async Task RefusesAKeyReusedWithDifferentInput()
    {
        using var fixture = new WsfexFixture();
        await fixture.Client.IssueAsync(WsfexFixture.Services(), WsfexFixture.Keyed("sale-1"), Ct);

        var error = (await ((Func<Task>)(() => fixture.Client.IssueAsync(WsfexFixture.Goods(), WsfexFixture.Keyed("sale-1"), Ct))).Should().ThrowAsync<ArcaValidationException>()).Which;

        (error.Code, error.Field).Should().Be((ArcaValidationCodes.IdempotencyMismatch, "options.idempotencyKey"));
        fixture.Arca.Sent().Should().ContainSingle();
    }

    [Fact]
    public async Task RefusesAKeyReusedForAnotherRepresentedTaxpayer()
    {
        using var fixture = new WsfexFixture();
        await fixture.Client.IssueAsync(WsfexFixture.Services(), WsfexFixture.Keyed("sale-1"), Ct);

        var error = (await ((Func<Task>)(() => fixture.Client.IssueAsync(WsfexFixture.Services(), new IssueOptions { IdempotencyKey = "sale-1", RepresentedTaxId = "20304050607" }, Ct))).Should().ThrowAsync<ArcaValidationException>()).Which;

        error.Code.Should().Be(ArcaValidationCodes.IdempotencyMismatch);
    }

    [Fact]
    public async Task KeepsWsfeFromReplayingAnExportReservation()
    {
        using var fixture = new WsfexFixture();
        await fixture.Client.IssueAsync(WsfexFixture.Services(), WsfexFixture.Keyed("sale-1"), Ct);

        var error = (await ((Func<Task>)(() => fixture.Client.IssueAsync(Domestic(), WsfexFixture.Keyed("sale-1"), Ct))).Should().ThrowAsync<ArcaValidationException>()).Which;

        error.Code.Should().Be(ArcaValidationCodes.IdempotencyMismatch);
        fixture.Arca.VerifyOnlyWsfex();
    }

    [Fact]
    public async Task KeepsWsfexFromReplayingADomesticReservation()
    {
        var store = new InMemoryIdempotencyStore();
        using var fixture = new WsfexFixture(store: store);
        await store.SetAsync(WsfexFixture.AttemptKey("sale-1"), await DomesticRecordAsync(), Ct);

        var error = (await ((Func<Task>)(() => fixture.Client.IssueAsync(WsfexFixture.Services(), WsfexFixture.Keyed("sale-1"), Ct))).Should().ThrowAsync<ArcaValidationException>()).Which;

        error.Code.Should().Be(ArcaValidationCodes.IdempotencyMismatch);
        fixture.Arca.Operations.Should().BeEmpty();
    }

    [Fact]
    public async Task RequiresAStoreForAKey()
    {
        using var fixture = new WsfexFixture(withStore: false);

        await ((Func<Task>)(() => fixture.Client.IssueAsync(WsfexFixture.Services(), WsfexFixture.Keyed("sale-1"), Ct))).Should().ThrowAsync<ArcaConfigurationException>();

        fixture.Arca.Operations.Should().BeEmpty();
    }

    [Fact]
    public async Task ReplaysAServicesInvoice_AfterItsPaymentDate()
    {
        using var fixture = new WsfexFixture();
        var request = WsfexFixture.Services() with { Export = new ExportOfServices { PaymentDate = new DateOnly(2026, 10, 3) } };
        var first = await fixture.Client.IssueAsync(request, WsfexFixture.Keyed("sale-1"), Ct);
        first.Should().BeOfType<ExportIssueResult.Authorized>().Which.Voucher.Coordinates.Number.Should().Be(1);

        // Días después, hoy ya pasó la fecha de pago: derivar de nuevo fallaría. El replay nunca deriva.
        fixture.Time.SetUtcNow(new DateTimeOffset(2026, 10, 6, 15, 0, 0, TimeSpan.Zero));
        var again = await fixture.Client.IssueAsync(request, WsfexFixture.Keyed("sale-1"), Ct);

        var voucher = again.Should().BeOfType<ExportIssueResult.Authorized>().Which.Voucher;
        (voucher.Coordinates.Number, voucher.RequestId, voucher.Date).Should().Be((1L, 41L, new DateOnly(2026, 10, 2)));
        fixture.Arca.CallCount(FakeWsfex.Authorize).Should().Be(2);
    }

    [Fact]
    public async Task TheDateWindow_IsCheckedOnAFreshSendOnly()
    {
        using var fixture = new WsfexFixture();
        var request = WsfexFixture.Services() with { Date = new DateOnly(2026, 10, 1) };
        await fixture.Client.IssueAsync(request, WsfexFixture.Keyed("sale-1"), Ct);

        // La fecha ya salió de la ventana de 5 días, pero el replay reenvía lo guardado.
        fixture.Time.SetUtcNow(new DateTimeOffset(2026, 10, 20, 15, 0, 0, TimeSpan.Zero));
        (await fixture.Client.IssueAsync(request, WsfexFixture.Keyed("sale-1"), Ct)).Should().BeOfType<ExportIssueResult.Authorized>();

        var fresh = (await ((Func<Task>)(() => fixture.Client.IssueAsync(request, WsfexFixture.Keyed("sale-2"), Ct))).Should().ThrowAsync<ArcaValidationException>()).Which;
        fresh.Code.Should().Be(ArcaValidationCodes.DateOutsideWindow);
    }

    [Fact]
    public async Task NeverHandsAnUnansweredKeysRequestIdToTheNextKey()
    {
        using var fixture = new WsfexFixture();
        fixture.Arca.OnceUnanswered();
        var first = await fixture.Client.IssueAsync(WsfexFixture.Services(), WsfexFixture.Keyed("sale-a"), Ct);
        first.Should().BeOfType<ExportIssueResult.Indeterminate>();

        var second = await fixture.Client.IssueAsync(WsfexFixture.Other(), WsfexFixture.Keyed("sale-b"), Ct);

        var authorized = second.Should().BeOfType<ExportIssueResult.Authorized>().Which;
        (authorized.Voucher.RequestId, authorized.Voucher.Coordinates.Number).Should().Be((42L, 1L));
        fixture.Arca.Sent().Select(s => s.Id).Should().Equal(41, 42);
        // El número de la primera clave fue a la segunda: ya nunca puede escribir.
        var replayed = await fixture.Client.IssueAsync(WsfexFixture.Services(), WsfexFixture.Keyed("sale-a"), Ct);
        replayed.Should().BeOfType<ExportIssueResult.Conflict>().Which.Found.RequestId.Should().Be(42);
        var recovered = await fixture.Client.RecoverExportAsync("sale-a", cancellationToken: Ct);
        var conflict = recovered.Should().BeOfType<ExportIssueResult.Conflict>().Which;
        (conflict.Found.RequestId, conflict.Found.ReceiverName).Should().Be((42L, "Otro Cliente S.A."));
    }

    [Fact]
    public async Task RefusesAVoucherAnotherSystemStoredUnderThisKeysRequestId()
    {
        using var fixture = new WsfexFixture();
        // Otro sistema del mismo CUIT mandó el id 41 para el mismo número primero.
        fixture.Arca.OnceStoreEditedAndLoseResponse(body => FakeWsfex.With(body, "Cliente", "Otro Cliente S.A."));

        var result = await fixture.Client.IssueAsync(WsfexFixture.Services(), WsfexFixture.Keyed("sale-a"), Ct);

        var conflict = result.Should().BeOfType<ExportIssueResult.Conflict>().Which;
        (conflict.Found.RequestId, conflict.Found.ReceiverName).Should().Be((41L, "Otro Cliente S.A."));
        conflict.Reason.Should().Be("ARCA stored different fiscal fields under this request id");
    }

    [Fact]
    public async Task PersistsTheRequestIdMarker_BeforeTheReservation()
    {
        var store = new ScriptedStore(new InMemoryIdempotencyStore());
        using var fixture = new WsfexFixture(store: store);
        store.FailOnce(StoreOp.Add, key => key == WsfexFixture.AttemptKey("sale-1"));

        await ((Func<Task>)(() => fixture.Client.IssueAsync(WsfexFixture.Services(), WsfexFixture.Keyed("sale-1"), Ct))).Should().ThrowAsync<ArcaConfigurationException>();

        (await store.GetAsync(WsfexFixture.AttemptKey("sale-1"), Ct)).Should().BeNull();
        (await store.GetAsync(WsfexFixture.RequestIdKey(), Ct)).Should().Be("{\"v\":1,\"id\":41}");
        fixture.Arca.CallCount(FakeWsfex.Authorize).Should().Be(0);
    }

    [Fact]
    public async Task CrashBetweenTheReservationAndTheSend_ResendsTheReservedIdAndNumber()
    {
        var store = new ScriptedStore(new InMemoryIdempotencyStore());
        using var fixture = new WsfexFixture(store: store);
        store.FailAfterOnce(StoreOp.Add, key => key == WsfexFixture.AttemptKey("sale-1"));

        await ((Func<Task>)(() => fixture.Client.IssueAsync(WsfexFixture.Services(), WsfexFixture.Keyed("sale-1"), Ct))).Should().ThrowAsync<ArcaConfigurationException>();
        fixture.Arca.CallCount(FakeWsfex.Authorize).Should().Be(0);
        var result = await fixture.Client.IssueAsync(WsfexFixture.Services(), WsfexFixture.Keyed("sale-1"), Ct);

        var authorized = result.Should().BeOfType<ExportIssueResult.Authorized>().Which;
        (authorized.Voucher.RequestId, authorized.Voucher.Coordinates.Number).Should().Be((41L, 1L));
        fixture.Arca.Sent().Should().Equal((41L, 1L));
        fixture.Arca.CallCount(FakeWsfex.LastId).Should().Be(1);
    }

    [Fact]
    public async Task ACancelledLoginInsideTheReplayedSend_IsAnAbortedIndeterminate_AndTheKeyStillResends()
    {
        var store = new InMemoryIdempotencyStore();
        using (var first = new WsfexFixture(store: store))
        {
            first.Arca.OnceUnanswered();
            await first.Client.IssueAsync(WsfexFixture.Services(), WsfexFixture.Keyed("sale-1"), Ct);
        }

        // Otro proceso repite la clave sin ticket en caché: el login de WSAA corre dentro del envío y el llamador cancela mientras espera el ticket.
        // El login es compartido y sigue su curso; quien cancela es solo este llamador.
        using var restarted = new WsfexFixture(store: store);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        restarted.Arca.OnceLogin(cts.Cancel);

        var cancelled = await restarted.Client.IssueAsync(WsfexFixture.Services(), WsfexFixture.Keyed("sale-1"), cts.Token);
        var operationsAfterCancelling = restarted.Arca.Operations;
        var resent = await restarted.Client.IssueAsync(WsfexFixture.Services(), WsfexFixture.Keyed("sale-1"), Ct);

        // El envío ya empezó: no se lanza, se devuelve un resultado. Nada llegó a WSFEX y la reserva sigue ahí.
        cancelled.Should().BeOfType<ExportIssueResult.Indeterminate>().Which.Lookup.Should().BeOfType<IndeterminateLookup.Aborted>();
        operationsAfterCancelling.Should().BeEmpty();
        var authorized = resent.Should().BeOfType<ExportIssueResult.Authorized>().Which;
        (authorized.Voucher.RequestId, authorized.Voucher.Coordinates.Number).Should().Be((41L, 1L));
        restarted.Arca.Sent().Should().Equal((41L, 1L));
        restarted.Arca.Logins.Should().Be(1);
    }

    [Fact]
    public async Task ATimeoutAfterTheSend_IsRecoveredByMatch_AndAReplayAnswersTheSame()
    {
        using var fixture = new WsfexFixture();
        fixture.Arca.OnceLoseResponse();

        var first = await fixture.Client.IssueAsync(WsfexFixture.Services(), WsfexFixture.Keyed("sale-1"), Ct);
        var again = await fixture.Client.IssueAsync(WsfexFixture.Services(), WsfexFixture.Keyed("sale-1"), Ct);

        first.Should().BeOfType<ExportIssueResult.Authorized>().Which.RecoveredByMatch.Should().BeTrue();
        var replayed = again.Should().BeOfType<ExportIssueResult.Authorized>().Which;
        (replayed.Voucher.RequestId, replayed.Voucher.Coordinates.Number).Should().Be((41L, 1L));
        fixture.Arca.Sent().Select(s => s.Id).Distinct().Should().Equal(41);
    }

    [Fact]
    public async Task TwoConcurrentCallsWithTheSameKey_AuthorizeOneVoucher()
    {
        using var fixture = new WsfexFixture();

        var results = await Task.WhenAll(
            fixture.Client.IssueAsync(WsfexFixture.Services(), WsfexFixture.Keyed("sale-1"), Ct),
            fixture.Client.IssueAsync(WsfexFixture.Services(), WsfexFixture.Keyed("sale-1"), Ct));

        results.Should().AllBeOfType<ExportIssueResult.Authorized>();
        results.Cast<ExportIssueResult.Authorized>().Select(r => (r.Voucher.RequestId, r.Voucher.Coordinates.Number)).Should().AllBeEquivalentTo((41L, 1L));
        fixture.Arca.Sent().Distinct().Should().Equal((41L, 1L));
        fixture.Arca.CallCount(FakeWsfex.LastId).Should().Be(1);
    }

    [Fact]
    public async Task TwoConcurrentCallsWithDifferentKeys_GetDifferentIdsAndNumbers()
    {
        using var fixture = new WsfexFixture();

        var results = await Task.WhenAll(
            fixture.Client.IssueAsync(WsfexFixture.Services(), WsfexFixture.Keyed("sale-a"), Ct),
            fixture.Client.IssueAsync(WsfexFixture.Other(), WsfexFixture.Keyed("sale-b"), Ct));

        var vouchers = results.Select(r => r.Should().BeOfType<ExportIssueResult.Authorized>().Which.Voucher).ToList();
        vouchers.Select(v => v.RequestId).Order().Should().Equal(41L, 42L);
        vouchers.Select(v => v.Coordinates.Number).Order().Should().Equal(1L, 2L);
    }

    [Fact]
    public async Task TwoConcurrentUnkeyedCalls_GetDifferentIdsAndNumbers()
    {
        using var fixture = new WsfexFixture(withStore: false);

        var results = await Task.WhenAll(
            fixture.Client.IssueAsync(WsfexFixture.Services(), cancellationToken: Ct),
            fixture.Client.IssueAsync(WsfexFixture.Other(), cancellationToken: Ct));

        var vouchers = results.Select(r => r.Should().BeOfType<ExportIssueResult.Authorized>().Which.Voucher).ToList();
        vouchers.Select(v => v.RequestId).Order().Should().Equal(41L, 42L);
        vouchers.Select(v => v.Coordinates.Number).Order().Should().Equal(1L, 2L);
    }

    [Fact]
    public async Task AnUnreadableRequestIdMarker_IsPreserved_AndNothingIsSent()
    {
        var store = new InMemoryIdempotencyStore();
        using var fixture = new WsfexFixture(store: store);
        await store.SetAsync(WsfexFixture.RequestIdKey(), "garbage", Ct);

        var error = (await ((Func<Task>)(() => fixture.Client.IssueAsync(WsfexFixture.Services(), WsfexFixture.Keyed("sale-1"), Ct))).Should().ThrowAsync<ArcaConfigurationException>()).Which;

        error.Message.Should().Be("Invalid WSFEX request id marker; preserve it for reconciliation.");
        (await store.GetAsync(WsfexFixture.RequestIdKey(), Ct)).Should().Be("garbage");
        (await store.GetAsync(WsfexFixture.AttemptKey("sale-1"), Ct)).Should().BeNull();
        fixture.Arca.CallCount(FakeWsfex.Authorize).Should().Be(0);
    }

    [Theory]
    [InlineData("{\"v\":2,\"id\":3}")]
    [InlineData("{\"v\":1,\"id\":-1}")]
    [InlineData("{\"v\":1}")]
    [InlineData("[]")]
    public async Task AMarkerOfTheWrongShape_IsUnreadable(string marker)
    {
        var store = new InMemoryIdempotencyStore();
        using var fixture = new WsfexFixture(store: store);
        await store.SetAsync(WsfexFixture.RequestIdKey(), marker, Ct);

        await ((Func<Task>)(() => fixture.Client.IssueAsync(WsfexFixture.Services(), cancellationToken: Ct))).Should().ThrowAsync<ArcaConfigurationException>();

        (await store.GetAsync(WsfexFixture.RequestIdKey(), Ct)).Should().Be(marker);
    }

    [Fact]
    public async Task TheMarkerIsAboveArcasLastId_WhenTheKeysSendNeverArrived()
    {
        var store = new InMemoryIdempotencyStore();
        using var fixture = new WsfexFixture(store: store);
        await store.SetAsync(WsfexFixture.RequestIdKey(), "{\"v\":1,\"id\":60}", Ct);

        var result = await fixture.Client.IssueAsync(WsfexFixture.Services(), cancellationToken: Ct);

        result.Should().BeOfType<ExportIssueResult.Authorized>().Which.Voucher.RequestId.Should().Be(61);
        (await store.GetAsync(WsfexFixture.RequestIdKey(), Ct)).Should().Be("{\"v\":1,\"id\":61}");
    }

    [Fact]
    public async Task TheStoredReservation_HasTheReferencesShape()
    {
        var store = new InMemoryIdempotencyStore();
        using var fixture = new WsfexFixture(store: store);
        await fixture.Client.IssueAsync(WsfexFixture.Services(), WsfexFixture.Keyed("sale-1"), Ct);

        using var record = JsonDocument.Parse((await store.GetAsync(WsfexFixture.AttemptKey("sale-1"), Ct))!);

        var root = record.RootElement;
        root.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo("v", "operation", "service", "salesPoint", "voucherType", "number", "requestId", "inputHash", "sent", "createdAt");
        root.GetProperty("v").GetInt32().Should().Be(2);
        root.GetProperty("service").GetString().Should().Be("wsfex");
        root.GetProperty("operation").GetString().Should().Be("Issue");
        (root.GetProperty("salesPoint").GetInt32(), root.GetProperty("voucherType").GetInt32()).Should().Be((5, 19));
        root.GetProperty("inputHash").GetString().Should().MatchRegex("^[0-9a-f]{64}$");
        root.GetProperty("sent").GetProperty("exportType").GetInt32().Should().Be(2);
    }

    [Fact]
    public async Task AReservationRecord_IsNeverReadByTheDomesticRecover()
    {
        using var fixture = new WsfexFixture();
        await fixture.Client.IssueAsync(WsfexFixture.Services(), WsfexFixture.Keyed("sale-1"), Ct);

        var error = (await ((Func<Task>)(() => fixture.Client.RecoverAsync("sale-1", cancellationToken: Ct))).Should().ThrowAsync<ArcaValidationException>()).Which;

        error.Code.Should().Be(ArcaValidationCodes.IdempotencyMismatch);
        error.Message.Should().Contain("RecoverExportAsync");
    }
}
