using System.Xml.Linq;
using AwesomeAssertions;
using Facturas.Net.Internal;
using Facturas.Net.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace Facturas.Net.Tests.Issuance;

/// <summary>
/// <c>RecoverAsync</c> (nunca emite) y los tests de caos de SPEC "Tests de caos portables" A-D que no cubren los otros archivos de la fase.
/// Cada test que consulta prohíbe <c>FECAESolicitar</c> en el ARCA simulado: una llamada falla el test al terminar.
/// </summary>
public sealed class IssueRecoverTests : IDisposable
{
    private static readonly XNamespace _ns = WsfeHarness.Namespace;
    private static readonly IssueOptions _sale = new() { IdempotencyKey = "sale" };
    private readonly IssueFixture _f = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private IIdempotencyStore Store => _f.Store!;

    public void Dispose()
    {
        try
        {
            _f.Arca.VerifyForbidden();
        }
        finally
        {
            _f.Dispose();
        }
    }

    private Task<IssueResult> RecoverAsync(string key = "sale", RecoverOptions? options = null) => _f.Client.RecoverAsync(key, options, Ct);

    private Task<IssueResult> IssueAsync() => _f.Client.IssueAsync(IssueFixture.Request(), _sale, Ct);

    /// <summary>La escritura llega a ARCA, la respuesta se pierde y la consulta falla: la reserva queda sin resolver.</summary>
    private async Task LoseResponseAsync()
    {
        _f.Arca.OnceLoseResponse();
        _f.Arca.OnceFail(FakeArca.Query);
        (await IssueAsync()).Should().BeOfType<IssueResult.Indeterminate>().Which.Lookup.Should().BeOfType<IndeterminateLookup.Failed>();
    }

    // ---- errores de input y de configuración ----

    [Fact]
    public async Task Recover_WithoutAStore_ThrowsAConfigurationErrorBeforeAnyCall()
    {
        using var f = new IssueFixture(withStore: false);

        var act = () => f.Client.RecoverAsync("sale", cancellationToken: Ct);

        (await act.Should().ThrowAsync<ArcaConfigurationException>()).Which.Message.Should().Contain("idempotencyKey requires a store");
        f.Arca.TotalCalls.Should().Be(0);
    }

    [Theory]
    [InlineData("")]
    [InlineData("256")]
    public async Task Recover_WithAnInvalidKey_ThrowsBeforeTouchingTheStoreOrArca(string key)
    {
        var act = () => RecoverAsync(key == "256" ? new string('k', 256) : key);

        var error = (await act.Should().ThrowAsync<ArcaValidationException>()).Which;
        error.Code.Should().Be(ArcaValidationCodes.InvalidValue);
        error.Field.Should().Be("idempotencyKey");
        _f.Arca.TotalCalls.Should().Be(0);
    }

    [Fact]
    public async Task Recover_WithAMalformedRepresentedTaxId_Throws()
    {
        var act = () => RecoverAsync(options: new RecoverOptions { RepresentedTaxId = "123" });

        (await act.Should().ThrowAsync<ArcaValidationException>()).Which.Field.Should().Be("options.representedTaxId");
    }

    [Fact]
    public async Task Recover_WithoutAReservation_ThrowsReservationNotFound()
    {
        var act = () => RecoverAsync("missing");

        var error = (await act.Should().ThrowAsync<ArcaValidationException>()).Which;
        error.Code.Should().Be(ArcaValidationCodes.ReservationNotFound);
        error.Field.Should().Be("idempotencyKey");
        _f.Arca.TotalCalls.Should().Be(0);
    }

    [Fact]
    public async Task Recover_ForAnotherRepresentedTaxpayer_ThrowsMismatchWithoutCalls()
    {
        await IssueAsync();
        var calls = _f.Arca.TotalCalls;

        var act = () => RecoverAsync(options: new RecoverOptions { RepresentedTaxId = IssueFixture.Represented });

        (await act.Should().ThrowAsync<ArcaValidationException>()).Which.Code.Should().Be(ArcaValidationCodes.IdempotencyMismatch);
        _f.Arca.TotalCalls.Should().Be(calls);
    }

    [Fact]
    public async Task Recover_WithTheMatchingRepresentedTaxId_ConsultsTheRepresentedNumbering()
    {
        var options = _sale with { RepresentedTaxId = IssueFixture.Represented };
        await _f.Client.IssueAsync(IssueFixture.Request(), options, Ct);
        _f.Arca.Forbid(FakeArca.Authorize);

        var recovered = await RecoverAsync(options: new RecoverOptions { RepresentedTaxId = IssueFixture.Represented });

        recovered.Should().BeOfType<IssueResult.Authorized>().Which.RecoveredByMatch.Should().BeTrue();
        _f.Arca.Calls(FakeArca.Query).Last().Descendants(_ns + "Cuit").Single().Value.Should().Be(IssueFixture.Represented);
    }

    [Fact]
    public async Task Recover_OfACorruptedReservation_ThrowsAndNeverCalls()
    {
        await Store.SetAsync(IssueFixture.AttemptKey("sale"), "broken", Ct);

        var act = () => RecoverAsync();

        await act.Should().ThrowAsync<ArcaConfigurationException>();
        _f.Arca.TotalCalls.Should().Be(0);
    }

    // ---- nunca emite ----

    [Fact]
    public async Task Recover_AfterALostResponse_AuthorizesByMatchWithoutReEmitting()
    {
        await LoseResponseAsync();
        _f.Arca.Forbid(FakeArca.Authorize);
        var stored = await Store.GetAsync(IssueFixture.AttemptKey("sale"), Ct);

        var recovered = await RecoverAsync();

        var authorized = recovered.Should().BeOfType<IssueResult.Authorized>().Subject;
        authorized.RecoveredByMatch.Should().BeTrue();
        authorized.Voucher.Coordinates.Number.Should().Be(77);
        authorized.Voucher.Cae.Should().Be(FakeArca.Cae);
        authorized.Recovery.Should().NotBeNull();
        _f.Arca.CallCount(FakeArca.Authorize).Should().Be(1);
        (await Store.GetAsync(IssueFixture.AttemptKey("sale"), Ct)).Should().Be(stored);
    }

    [Fact]
    public async Task Recover_WhenTheNumberIsEmpty_IsIndeterminateNotFoundAndNeverResends()
    {
        _f.Arca.OnceTimeout(FakeArca.Authorize);
        _f.Arca.OnceFail(FakeArca.Query);
        await IssueAsync();
        _f.Arca.Forbid(FakeArca.Authorize);

        var recovered = await RecoverAsync();

        var indeterminate = recovered.Should().BeOfType<IssueResult.Indeterminate>().Subject;
        indeterminate.Attempted.Number.Should().Be(77);
        indeterminate.Lookup.Should().BeOfType<IndeterminateLookup.NotFound>();
        _f.Arca.CallCount(FakeArca.Authorize).Should().Be(1);
    }

    [Fact]
    public async Task Recover_OfARejectedKeyWithAnEmptyNumber_ReportsTheNumberNotTheRejection()
    {
        _f.Arca.OnceReject(10015);
        (await IssueAsync()).Should().BeOfType<IssueResult.Rejected>();
        _f.Arca.Forbid(FakeArca.Authorize);

        var recovered = await RecoverAsync();

        recovered.Should().BeOfType<IssueResult.Indeterminate>().Which.Lookup.Should().BeOfType<IndeterminateLookup.NotFound>();
    }

    [Fact]
    public async Task Recover_OfARecordedConflict_RepeatsItWithoutCalls()
    {
        await _f.Client.IssueAsync(IssueFixture.Request(), new IssueOptions { IdempotencyKey = "first" }, Ct);
        _f.Arca.OnceStaleLast(76);
        (await IssueAsync()).Should().BeOfType<IssueResult.Conflict>();
        var calls = _f.Arca.TotalCalls;

        var recovered = await RecoverAsync();

        recovered.Should().BeOfType<IssueResult.Conflict>().Which.Found.Number.Should().Be(77);
        _f.Arca.TotalCalls.Should().Be(calls);
    }

    [Fact]
    public async Task Recover_WhenTheNumberHoldsAnotherVoucher_ReturnsAConflictAndRecordsIt()
    {
        await LoseResponseAsync();
        var other = new XElement(_f.Arca.Voucher(1, IssueFixture.InvoiceC, 77)!);
        other.Element(_ns + "ImpTotal")!.Value = "999.00";
        _f.Arca.Once(FakeArca.Query, FakeArca.Found(other));
        _f.Arca.Forbid(FakeArca.Authorize);

        var recovered = await RecoverAsync();

        recovered.Should().BeOfType<IssueResult.Conflict>();
        StoreRecords.ReadSettled((await Store.GetAsync(IssueFixture.SettledKey("sale"), Ct))!).Kind.Should().Be(SettledKind.Conflict);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Recover_WhenRecordingTheConflictFails_StillReturnsTheConflict(bool timeout)
    {
        var scripted = new ScriptedStore(new InMemoryIdempotencyStore());
        using var f = new IssueFixture(store: scripted);
        f.Arca.OnceLoseResponse();
        f.Arca.OnceFail(FakeArca.Query);
        (await f.Client.IssueAsync(IssueFixture.Request(), _sale, Ct)).Should().BeOfType<IssueResult.Indeterminate>();
        var other = new XElement(f.Arca.Voucher(1, IssueFixture.InvoiceC, 77)!);
        other.Element(_ns + "ImpTotal")!.Value = "999.00";
        f.Arca.Once(FakeArca.Query, FakeArca.Found(other));
        scripted.FailOnce(StoreOp.Add, k => k == IssueFixture.SettledKey("sale"), failure: timeout ? new TaskCanceledException("store timeout") : null);

        var recovered = await f.Client.RecoverAsync("sale", cancellationToken: Ct);

        recovered.Should().BeOfType<IssueResult.Conflict>();
        (await scripted.GetAsync(IssueFixture.SettledKey("sale"), Ct)).Should().BeNull();
    }

    [Fact]
    public async Task Recover_WhenTheLookupFails_IsIndeterminateFailedAndLeavesTheReservation()
    {
        await LoseResponseAsync();
        _f.Arca.OnceFail(FakeArca.Query);
        _f.Arca.Forbid(FakeArca.Authorize);

        var recovered = await RecoverAsync();

        recovered.Should().BeOfType<IssueResult.Indeterminate>().Which.Lookup.Should().BeOfType<IndeterminateLookup.Failed>();
        (await Store.GetAsync(IssueFixture.AttemptKey("sale"), Ct)).Should().NotBeNull();
    }

    [Fact]
    public async Task Recover_IncludeRequest_ReturnsTheStoredVoucherAndForceRefreshUsesAFreshTicket()
    {
        await LoseResponseAsync();
        _f.Arca.Forbid(FakeArca.Authorize);
        var logins = _f.Arca.LoginCount;

        var recovered = await RecoverAsync(options: new RecoverOptions { IncludeRequest = true, ForceRefresh = true });

        recovered.Should().BeOfType<IssueResult.Authorized>().Which.Request!.VoucherNumber.Should().Be(77);
        _f.Arca.LoginCount.Should().Be(logins + 1);
    }

    [Fact]
    public async Task Recover_AfterCancellationMidIssue_SettlesTheAbortedReservation()
    {
        using var cts = new CancellationTokenSource();
        _f.Arca.Once(FakeArca.Authorize, body =>
        {
            _f.Arca.Commit(body);
            cts.Cancel();
            throw new HttpRequestException("response lost");
        });
        (await _f.Client.IssueAsync(IssueFixture.Request(), _sale, cts.Token)).Should().BeOfType<IssueResult.Indeterminate>().Which.Lookup.Should().BeOfType<IndeterminateLookup.Aborted>();
        _f.Arca.Forbid(FakeArca.Authorize);

        (await RecoverAsync()).Should().BeOfType<IssueResult.Authorized>().Which.RecoveredByMatch.Should().BeTrue();
    }

    // ---- caos A: respuesta perdida y consultas ilegibles (wsfe-lookup-recovery) ----
    // Omitido del original: "CbteHasta inválido con CbteDesde válido". El mapper de la Fase 3 valida solo el número preferido (CbteDesde, o CbteHasta si falta).

    [Theory]
    [InlineData("CbteDesde")]
    [InlineData("PtoVta")]
    [InlineData("CbteTipo")]
    public async Task Chaos_UnparseableLookupCoordinates_KeepTheReservationAndRecoverOnceTheVoucherIsReadable(string field)
    {
        await LoseResponseAsync();
        var stored = await Store.GetAsync(IssueFixture.AttemptKey("sale"), Ct);
        _f.Arca.Forbid(FakeArca.Authorize);
        var broken = new XElement(_f.Arca.Voucher(1, IssueFixture.InvoiceC, 77)!);
        (broken.Element(_ns + field) ?? throw new InvalidOperationException(field)).Value = "abc";
        _f.Arca.Once(FakeArca.Query, FakeArca.Found(broken));
        _f.Arca.Once(FakeArca.Query, FakeArca.Found(broken));

        var viaRecover = await RecoverAsync();
        var viaIssue = await IssueAsync();

        viaRecover.Should().BeOfType<IssueResult.Indeterminate>().Which.Lookup.Should().BeOfType<IndeterminateLookup.Failed>();
        viaIssue.Should().BeOfType<IssueResult.Indeterminate>().Which.Lookup.Should().BeOfType<IndeterminateLookup.Failed>();
        (await Store.GetAsync(IssueFixture.AttemptKey("sale"), Ct)).Should().Be(stored);
        (await RecoverAsync()).Should().BeOfType<IssueResult.Authorized>().Which.RecoveredByMatch.Should().BeTrue();
        (await IssueAsync()).Should().BeOfType<IssueResult.Authorized>().Which.RecoveredByMatch.Should().BeTrue();
        _f.Arca.CallCount(FakeArca.Authorize).Should().Be(1);
    }

    // ---- caos B: crash entre la reserva y el envío ----

    [Fact]
    public async Task Chaos_CrashBetweenReservationAndSend_RecoverNeverSendsAndTheRetryIssuesTheReservedNumber()
    {
        var scripted = new ScriptedStore(new InMemoryIdempotencyStore());
        scripted.FailAfterOnce(StoreOp.Add, k => k == IssueFixture.AttemptKey("sale"));
        using var f = new IssueFixture(store: scripted);
        var crash = () => f.Client.IssueAsync(IssueFixture.Request(), _sale, Ct);
        await crash.Should().ThrowAsync<ArcaConfigurationException>();
        f.Arca.Forbid(FakeArca.Authorize);

        var recovered = await f.Client.RecoverAsync("sale", cancellationToken: Ct);

        recovered.Should().BeOfType<IssueResult.Indeterminate>().Which.Lookup.Should().BeOfType<IndeterminateLookup.NotFound>();
        f.Arca.CallCount(FakeArca.Authorize).Should().Be(0);
        // La reserva sobrevivió: el reintento envía exactamente el número reservado.
        using var retry = new IssueFixture(store: scripted);
        retry.Arca.SetLast(1, IssueFixture.InvoiceC, 76);
        var resent = await retry.Client.IssueAsync(IssueFixture.Request(), _sale, Ct);
        resent.Should().BeOfType<IssueResult.Authorized>().Which.Voucher.Coordinates.Number.Should().Be(77);
        retry.Arca.CallCount(FakeArca.Authorize).Should().Be(1);
        f.Arca.VerifyForbidden();
    }

    [Fact]
    public async Task Chaos_RecoverRunningWhileTheSameKeyIsBeingIssued_WaitsAndAuthorizesByMatch()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _f.Arca.Once(FakeArca.Authorize, async _ =>
        {
            entered.SetResult();
            await release.Task;
            return null;
        });
        var issuing = IssueAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        var recovering = RecoverAsync();
        await Task.WhenAny(recovering, Task.Delay(50, Ct));
        recovering.IsCompleted.Should().BeFalse("recover must wait for the sequence lock");

        release.SetResult();

        (await issuing).Should().BeOfType<IssueResult.Authorized>().Which.RecoveredByMatch.Should().BeFalse();
        (await recovering).Should().BeOfType<IssueResult.Authorized>().Which.RecoveredByMatch.Should().BeTrue();
        _f.Arca.CallCount(FakeArca.Authorize).Should().Be(1);
    }

    [Fact]
    public async Task Chaos_ConcurrentRecoversOfTheSameKey_BothAuthorizeByMatch()
    {
        await LoseResponseAsync();
        _f.Arca.Forbid(FakeArca.Authorize);

        var outcomes = await Task.WhenAll(RecoverAsync(), RecoverAsync());

        outcomes.Should().AllBeOfType<IssueResult.Authorized>().And.OnlyContain(o => ((IssueResult.Authorized)o).RecoveredByMatch);
    }

    // ---- caos D: fallas del store y del lock ----

    [Fact]
    public async Task Chaos_AStoreFailureDuringRecover_ThrowsAConfigurationErrorAndNeverCallsArca()
    {
        var scripted = new ScriptedStore(new InMemoryIdempotencyStore());
        using var f = new IssueFixture(store: scripted);
        await f.Client.IssueAsync(IssueFixture.Request(), _sale, Ct);
        f.Arca.Forbid(FakeArca.Authorize);
        var calls = f.Arca.TotalCalls;
        scripted.FailOnce(StoreOp.Get, k => k == IssueFixture.SettledKey("sale"));

        var act = () => f.Client.RecoverAsync("sale", cancellationToken: Ct);

        await act.Should().ThrowAsync<ArcaConfigurationException>().WithMessage("ARCA store operation failed.");
        f.Arca.TotalCalls.Should().Be(calls);
        f.Arca.VerifyForbidden();
    }

    [Fact]
    public async Task Chaos_RecoverStopsWaitingForTheLockWhenCancelledAndNeverConsults()
    {
        _f.Arca.OnceReject(10015);
        await IssueAsync();
        var holding = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var lockKey = StoreKeys.SequenceLock(ArcaEnvironment.Test, IssueFixture.TaxId, 1, IssueFixture.InvoiceC);
        var holder = Store.WithLockAsync(lockKey, async _ =>
        {
            holding.SetResult();
            await release.Task;
            return 0;
        }, Ct);
        await holding.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        var lookups = _f.Arca.CallCount(FakeArca.Query);
        using var cts = new CancellationTokenSource();

        var recovering = _f.Client.RecoverAsync("sale", cancellationToken: cts.Token);
        await cts.CancelAsync();

        await ((Func<Task>)(() => recovering)).Should().ThrowAsync<OperationCanceledException>();
        _f.Arca.CallCount(FakeArca.Query).Should().Be(lookups);
        release.SetResult();
        await holder;
        (await RecoverAsync()).Should().BeOfType<IssueResult.Indeterminate>();
    }

    [Fact]
    public async Task Chaos_RecoverGivesUpOnALockThatStaysHeld_WithoutConsulting()
    {
        await LoseResponseAsync();
        var holding = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var lockKey = StoreKeys.SequenceLock(ArcaEnvironment.Test, IssueFixture.TaxId, 1, IssueFixture.InvoiceC);
        var holder = Store.WithLockAsync(lockKey, async _ =>
        {
            holding.SetResult();
            await release.Task;
            return 0;
        }, Ct);
        await holding.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        var lookups = _f.Arca.CallCount(FakeArca.Query);
        var recovering = RecoverAsync();
        await Task.WhenAny(recovering, Task.Delay(50, Ct));

        _f.Time.Advance(InMemoryIdempotencyStore.LockTimeout + TimeSpan.FromSeconds(1));

        (await ((Func<Task>)(() => recovering)).Should().ThrowAsync<ArcaLockTimeoutException>()).Which.Reason.Should().Be(ArcaLockTimeoutReason.Held);
        _f.Arca.CallCount(FakeArca.Query).Should().Be(lookups);
        release.SetResult();
        await holder;
    }
}
