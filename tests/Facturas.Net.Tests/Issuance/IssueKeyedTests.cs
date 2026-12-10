using System.Xml.Linq;
using AwesomeAssertions;
using Facturas.Net.Internal;
using Facturas.Net.Tests.Support;

namespace Facturas.Net.Tests.Issuance;

/// <summary>IssueAsync con clave de idempotencia y store: reserva, replay, conflicto y concurrencia.</summary>
public sealed class IssueKeyedTests : IDisposable
{
    private static readonly XNamespace _ns = WsfeHarness.Namespace;
    private static readonly IssueOptions _sale = new() { IdempotencyKey = "sale" };
    private readonly IssueFixture _f = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private IIdempotencyStore Store => _f.Store!;

    public void Dispose() => _f.Dispose();

    private async Task<AttemptRecord> AttemptAsync(string key = "sale") =>
        StoreRecords.ReadAttempt((await Store.GetAsync(IssueFixture.AttemptKey(key), Ct))!);

    [Fact]
    public async Task Issue_ReservesBeforeWritingAndResolvesTheSequenceMarker()
    {
        string? reservedWhenSent = null;
        _f.Arca.Once(FakeArca.Authorize, async _ =>
        {
            reservedWhenSent = await Store.GetAsync(IssueFixture.AttemptKey("sale"), Ct);
            return null;
        });

        var result = await _f.Client.IssueAsync(IssueFixture.Request(), _sale, Ct);

        result.Should().BeOfType<IssueResult.Authorized>().Which.RecoveredByMatch.Should().BeFalse();
        reservedWhenSent.Should().NotBeNull();
        var record = await AttemptAsync();
        record.Should().Match<AttemptRecord>(r => r.Number == 77 && r.Operation == StoreOperation.Issue && r.RejectedAt == null && r.SalesPoint == 1 && r.VoucherType == 11);
        record.Sent.VoucherNumber.Should().Be(77);
        var marker = StoreRecords.ReadSequence((await Store.GetAsync(IssueFixture.SequenceKey(), Ct))!);
        marker.Should().Match<SequenceRecord>(m => m.Key == "sale" && m.Number == 77 && m.IssuerTaxId == IssueFixture.TaxId && m.ResolvedAt != null);
        (await Store.GetAsync(IssueFixture.SettledKey("sale"), Ct)).Should().BeNull();
    }

    [Fact]
    public async Task Replay_ReturnsTheSameVoucherByMatchWithoutAuthorizingAgain()
    {
        await _f.Client.IssueAsync(IssueFixture.Request(), _sale, Ct);
        var stored = await Store.GetAsync(IssueFixture.AttemptKey("sale"), Ct);

        var replay = await _f.Client.IssueAsync(IssueFixture.Request(), _sale, Ct);

        var authorized = replay.Should().BeOfType<IssueResult.Authorized>().Subject;
        authorized.RecoveredByMatch.Should().BeTrue();
        authorized.Voucher.Coordinates.Number.Should().Be(77);
        _f.Arca.CallCount(FakeArca.LastAuthorized).Should().Be(1);
        _f.Arca.CallCount(FakeArca.Authorize).Should().Be(1);
        _f.Arca.CallCount(FakeArca.Query).Should().Be(1);
        (await Store.GetAsync(IssueFixture.AttemptKey("sale"), Ct)).Should().Be(stored);
    }

    [Fact]
    public async Task Replay_WithATributeWithoutDescription_DoesNotThrow()
    {
        var request = IssueFixture.Request() with { Taxes = [new Tribute(2, 10_000, 3m, 300)] };
        await _f.Client.IssueAsync(request, _sale, Ct);

        var replay = await _f.Client.IssueAsync(request, _sale, Ct);

        replay.Should().BeOfType<IssueResult.Authorized>();
    }

    [Theory]
    [InlineData("mismatch")]
    [InlineData("incomplete")]
    [InlineData("failed")]
    public async Task Replay_NeverWritesWhenTheLookupDoesNotConfirm(string mode)
    {
        await _f.Client.IssueAsync(IssueFixture.Request(), _sale, Ct);
        var voucher = new XElement(_f.Arca.Voucher(1, IssueFixture.InvoiceC, 77)!);
        if (mode == "mismatch")
        {
            voucher.Element(_ns + "ImpTotal")!.Value = "999.00";
        }

        if (mode == "incomplete")
        {
            voucher.Element(_ns + "CodAutorizacion")!.Remove();
        }

        if (mode == "failed")
        {
            _f.Arca.OnceFail(FakeArca.Query);
        }
        else
        {
            _f.Arca.Once(FakeArca.Query, FakeArca.Found(voucher));
        }

        var replay = await _f.Client.IssueAsync(IssueFixture.Request(), _sale, Ct);

        replay.Should().BeAssignableTo<IssueResult>().Which.Should().Match<IssueResult>(r => mode == "mismatch" ? r is IssueResult.Conflict : r is IssueResult.Indeterminate);
        if (replay is IssueResult.Indeterminate indeterminate)
        {
            indeterminate.Lookup.Should().BeOfType(mode == "failed" ? typeof(IndeterminateLookup.Failed) : typeof(IndeterminateLookup.Incomplete));
        }

        _f.Arca.CallCount(FakeArca.Authorize).Should().Be(1);
    }

    [Fact]
    public async Task SameKeyWithAnotherPayloadOrOptions_ThrowsMismatchWithZeroExtraCalls()
    {
        await _f.Client.IssueAsync(IssueFixture.Request(), _sale, Ct);
        var before = _f.Arca.TotalCalls;

        var otherPayload = () => _f.Client.IssueAsync(IssueFixture.Request(20_000), _sale, Ct);
        var otherRepresented = () => _f.Client.IssueAsync(IssueFixture.Request(), _sale with { RepresentedTaxId = IssueFixture.Represented }, Ct);
        var otherNumber = () => _f.Client.IssueAsync(IssueFixture.Request(), _sale with { Number = 77 }, Ct);

        foreach (var act in new[] { otherPayload, otherRepresented, otherNumber })
        {
            var error = (await act.Should().ThrowAsync<ArcaValidationException>()).Which;
            error.Code.Should().Be(ArcaValidationCodes.IdempotencyMismatch);
            error.Field.Should().Be("options.idempotencyKey");
        }

        _f.Arca.TotalCalls.Should().Be(before);
    }

    [Fact]
    public async Task ForceRefreshAndIncludeRequest_DoNotChangeTheFingerprint()
    {
        await _f.Client.IssueAsync(IssueFixture.Request(), _sale, Ct);

        var replay = await _f.Client.IssueAsync(IssueFixture.Request(), _sale with { ForceRefresh = true, IncludeRequest = true }, Ct);

        replay.Should().BeOfType<IssueResult.Authorized>().Which.Request!.VoucherNumber.Should().Be(77);
    }

    [Fact]
    public async Task Replay_ReusesAKeyAfterItsDateLeftTheWindowButANewKeyIsRefused()
    {
        var request = IssueFixture.Request(date: new DateOnly(2026, 3, 4));
        await _f.Client.IssueAsync(request, _sale, Ct);
        _f.Time.Advance(TimeSpan.FromDays(15));

        var replay = await _f.Client.IssueAsync(request, _sale, Ct);
        var fresh = () => _f.Client.IssueAsync(request, new IssueOptions { IdempotencyKey = "other" }, Ct);

        replay.Should().BeOfType<IssueResult.Authorized>();
        (await fresh.Should().ThrowAsync<ArcaValidationException>()).Which.Field.Should().Be("date");
        _f.Arca.CallCount(FakeArca.Authorize).Should().Be(1);
        _f.Arca.CallCount(FakeArca.LastAuthorized).Should().Be(1);
        (await Store.GetAsync(IssueFixture.AttemptKey("other"), Ct)).Should().BeNull();
    }

    [Fact]
    public async Task Replay_AfterNotFound_ResendsTheStoredNumberAndDateAcrossMidnight()
    {
        _f.Arca.OnceTimeout(FakeArca.Authorize);
        var first = await _f.Client.IssueAsync(IssueFixture.Request(), _sale, Ct);
        first.Should().BeOfType<IssueResult.Indeterminate>().Which.Lookup.Should().BeOfType<IndeterminateLookup.NotFound>();
        _f.Time.Advance(TimeSpan.FromDays(1));

        var replay = await _f.Client.IssueAsync(IssueFixture.Request(), _sale, Ct);

        replay.Should().BeOfType<IssueResult.Authorized>().Which.RecoveredByMatch.Should().BeFalse();
        var sent = _f.Arca.Calls(FakeArca.Authorize);
        sent.Should().HaveCount(2);
        sent[1].Descendants(_ns + "CbteFch").Single().Value.Should().Be(sent[0].Descendants(_ns + "CbteFch").Single().Value).And.Be("20260304");
        sent[1].Descendants(_ns + "CbteDesde").Single().Value.Should().Be("77");
        _f.Arca.CallCount(FakeArca.LastAuthorized).Should().Be(1);
        _f.Arca.CallCount(FakeArca.Query).Should().Be(2);
    }

    [Fact]
    public async Task Rejection10016_WhenTheNumberIsEmpty_IsRejectedAndMarkedOnTheReservation()
    {
        _f.Arca.OnceReject(10016);

        var result = await _f.Client.IssueAsync(IssueFixture.Request(), _sale, Ct);

        result.Should().BeOfType<IssueResult.Rejected>();
        _f.Arca.CallCount(FakeArca.Query).Should().Be(1);
        _f.Arca.CallCount(FakeArca.Authorize).Should().Be(1);
        (await AttemptAsync()).RejectedAt.Should().NotBeNull();
        (await Store.GetAsync(IssueFixture.SettledKey("sale"), Ct)).Should().BeNull();
        StoreRecords.ReadSequence((await Store.GetAsync(IssueFixture.SequenceKey(), Ct))!).ResolvedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task OtherRejections_NeverConsultTheNumber()
    {
        _f.Arca.OnceReject(10015);

        var result = await _f.Client.IssueAsync(IssueFixture.Request(), _sale, Ct);

        result.Should().BeOfType<IssueResult.Rejected>();
        _f.Arca.CallCount(FakeArca.Query).Should().Be(0);
    }

    [Fact]
    public async Task TwoKeysWithIdenticalData_NeverShareANumber_TheLoserIsAConflictRecordedAndRepeatedWithoutCalls()
    {
        (await _f.Client.IssueAsync(IssueFixture.Request(), new IssueOptions { IdempotencyKey = "sale-1" }, Ct)).Should().BeOfType<IssueResult.Authorized>();
        _f.Arca.OnceStaleLast(76);
        var second = new IssueOptions { IdempotencyKey = "sale-2" };

        var outcome = await _f.Client.IssueAsync(IssueFixture.Request(), second, Ct);

        var conflict = outcome.Should().BeOfType<IssueResult.Conflict>().Subject;
        conflict.Attempted.Number.Should().Be(77);
        conflict.Found.Number.Should().Be(77);
        _f.Arca.CallCount(FakeArca.Query).Should().Be(1);
        var settled = StoreRecords.ReadSettled((await Store.GetAsync(IssueFixture.SettledKey("sale-2"), Ct))!);
        settled.Should().Match<SettledRecord>(s => s.Kind == SettledKind.Conflict && s.Number == 77 && s.Found!.Number == 77);

        var calls = _f.Arca.TotalCalls;
        var repeat = await _f.Client.IssueAsync(IssueFixture.Request(), second, Ct);

        repeat.Should().BeOfType<IssueResult.Conflict>().Which.Reason.Should().Contain("already recorded");
        _f.Arca.TotalCalls.Should().Be(calls);
    }

    [Fact]
    public async Task LostResponseWithAFailedLookup_IsRecoveredByMatchOnTheNextCall()
    {
        _f.Arca.OnceLoseResponse();
        _f.Arca.OnceFail(FakeArca.Query);

        var first = await _f.Client.IssueAsync(IssueFixture.Request(), _sale, Ct);
        var retry = await _f.Client.IssueAsync(IssueFixture.Request(), _sale, Ct);

        first.Should().BeOfType<IssueResult.Indeterminate>().Which.Lookup.Should().BeOfType<IndeterminateLookup.Failed>();
        (await Store.GetAsync(IssueFixture.AttemptKey("sale"), Ct)).Should().NotBeNull();
        retry.Should().BeOfType<IssueResult.Authorized>().Which.RecoveredByMatch.Should().BeTrue();
        _f.Arca.CallCount(FakeArca.Authorize).Should().Be(1);
    }

    [Fact]
    public async Task Replay_OfARejectedKeyWithAnEmptyNumber_ClearsTheMarkBeforeResending()
    {
        _f.Arca.OnceReject(10016);
        await _f.Client.IssueAsync(IssueFixture.Request(), _sale, Ct);
        string? markedWhenResent = "unset";
        _f.Arca.Once(FakeArca.Authorize, async _ =>
        {
            markedWhenResent = (await AttemptAsync()).RejectedAt?.ToString();
            return null;
        });

        var retry = await _f.Client.IssueAsync(IssueFixture.Request(), _sale, Ct);

        retry.Should().BeOfType<IssueResult.Authorized>().Which.Voucher.Coordinates.Number.Should().Be(77);
        markedWhenResent.Should().BeNull();
        (await AttemptAsync()).RejectedAt.Should().BeNull();
        _f.Arca.CallCount(FakeArca.Authorize).Should().Be(2);
        _f.Arca.CallCount(FakeArca.LastAuthorized).Should().Be(1);
    }

    [Fact]
    public async Task Replay_OfARejectedKeyWhoseNumberIsNowTaken_IsAConflictAndNeverResends()
    {
        _f.Arca.OnceReject(10016);
        await _f.Client.IssueAsync(IssueFixture.Request(), _sale, Ct);
        await _f.Client.IssueAsync(IssueFixture.Request(), new IssueOptions { IdempotencyKey = "other" }, Ct);

        var retry = await _f.Client.IssueAsync(IssueFixture.Request(), _sale, Ct);

        retry.Should().BeOfType<IssueResult.Conflict>().Which.Found.Number.Should().Be(77);
        _f.Arca.CallCount(FakeArca.Authorize).Should().Be(2);
        (await Store.GetAsync(IssueFixture.SettledKey("sale"), Ct)).Should().NotBeNull();
    }

    [Fact]
    public async Task ConcurrentCallsWithTheSameKey_SendTheAuthorizationExactlyOnce()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _f.Arca.Once(FakeArca.Authorize, async _ =>
        {
            entered.SetResult();
            await release.Task;
            return null;
        });

        var first = _f.Client.IssueAsync(IssueFixture.Request(), _sale, Ct);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        var second = _f.Client.IssueAsync(IssueFixture.Request(), _sale, Ct);
        release.SetResult();
        var outcomes = await Task.WhenAll(first, second);

        outcomes.Should().AllBeOfType<IssueResult.Authorized>();
        outcomes.Cast<IssueResult.Authorized>().Select(o => o.Voucher.Coordinates.Number).Should().OnlyContain(n => n == 77);
        outcomes.Cast<IssueResult.Authorized>().Count(o => o.RecoveredByMatch).Should().Be(1);
        _f.Arca.CallCount(FakeArca.Authorize).Should().Be(1);
        _f.Arca.CallCount(FakeArca.LastAuthorized).Should().Be(1);
    }

    [Fact]
    public async Task ConcurrentCallsWithDifferentKeys_AreSerializedBySequence()
    {
        var outcomes = await Task.WhenAll(
            _f.Client.IssueAsync(IssueFixture.Request(), new IssueOptions { IdempotencyKey = "one" }, Ct),
            _f.Client.IssueAsync(IssueFixture.Request(), new IssueOptions { IdempotencyKey = "two" }, Ct));

        outcomes.Cast<IssueResult.Authorized>().Select(o => o.Voucher.Coordinates.Number).Order().Should().Equal(77, 78);
    }

    [Fact]
    public async Task TheKeyIsReReadUnderTheLock_AndAWinnerIsNeverGivenANewNumber()
    {
        await _f.Client.IssueAsync(IssueFixture.Request(), _sale, Ct);
        var racing = new RacingStore(Store, IssueFixture.AttemptKey("sale"));
        using var fixture = new IssueFixture(store: racing);
        // La reserva ya existe en el store; la primera lectura (fuera del lock) llega "antes" que el ganador.
        await racing.SetAsync(IssueFixture.AttemptKey("sale"), (await Store.GetAsync(IssueFixture.AttemptKey("sale"), Ct))!, Ct);
        racing.HideFirstRead();
        fixture.Arca.Commit(_f.Arca.Calls(FakeArca.Authorize)[0]);

        var replay = await fixture.Client.IssueAsync(IssueFixture.Request(), _sale, Ct);

        replay.Should().BeOfType<IssueResult.Authorized>().Which.RecoveredByMatch.Should().BeTrue();
        fixture.Arca.CallCount(FakeArca.LastAuthorized).Should().Be(0);
        fixture.Arca.CallCount(FakeArca.Authorize).Should().Be(0);
    }

    [Fact]
    public async Task ReservedNumber_IsClaimedWithoutReadingTheNextOne()
    {
        _f.Arca.SetLast(1, IssueFixture.InvoiceC, 8);

        var result = await _f.Client.IssueAsync(IssueFixture.Request(), _sale with { Number = 9 }, Ct);

        result.Should().BeOfType<IssueResult.Authorized>().Which.Voucher.Coordinates.Number.Should().Be(9);
        _f.Arca.CallCount(FakeArca.LastAuthorized).Should().Be(0);
        (await AttemptAsync()).Number.Should().Be(9);
    }

    [Fact]
    public async Task RepresentedTaxId_OwnsTheSequenceAndThreadsToTheReservation()
    {
        var options = _sale with { RepresentedTaxId = IssueFixture.Represented };

        await _f.Client.IssueAsync(IssueFixture.Request(), options, Ct);

        (await AttemptAsync()).RepresentedTaxId.Should().Be(IssueFixture.Represented);
        (await Store.GetAsync(IssueFixture.SequenceKey(IssueFixture.Represented), Ct)).Should().NotBeNull();
        (await Store.GetAsync(IssueFixture.SequenceKey(), Ct)).Should().BeNull();
    }

    [Fact]
    public async Task StoreFailure_ThrowsAConfigurationErrorWithoutCallingTheProvider()
    {
        using var failing = new IssueFixture(store: new RacingStore(new InMemoryIdempotencyStore(), IssueFixture.AttemptKey("sale")) { FailAdd = true });

        var act = () => failing.Client.IssueAsync(IssueFixture.Request(), _sale, Ct);

        await act.Should().ThrowAsync<ArcaConfigurationException>();
        failing.Arca.CallCount(FakeArca.Authorize).Should().Be(0);
    }

    [Fact]
    public async Task CorruptedReservation_ThrowsAndNeverAuthorizes()
    {
        await Store.SetAsync(IssueFixture.AttemptKey("sale"), "broken", Ct);

        var act = () => _f.Client.IssueAsync(IssueFixture.Request(), _sale, Ct);

        await act.Should().ThrowAsync<ArcaConfigurationException>();
        _f.Arca.TotalCalls.Should().Be(0);
    }

    [Fact]
    public async Task NextNumberReadFailure_ThrowsAfterNothingWasReserved()
    {
        _f.Arca.OnceFail(FakeArca.LastAuthorized);

        var act = () => _f.Client.IssueAsync(IssueFixture.Request(), _sale, Ct);

        await act.Should().ThrowAsync<ArcaTransportException>();
        (await Store.GetAsync(IssueFixture.AttemptKey("sale"), Ct)).Should().BeNull();
        _f.Arca.CallCount(FakeArca.Authorize).Should().Be(0);
    }

    // ---- una falla del store después de la respuesta de ARCA no oculta el resultado fiscal ----

    [Fact]
    public async Task LockReleaseFailsAfterTheIssueCompleted_StillReturnsAuthorized()
    {
        using var f = new IssueFixture(store: new ReleaseFailingStore(new InMemoryIdempotencyStore()));

        var result = await f.Client.IssueAsync(IssueFixture.Request(), _sale, Ct);

        result.Should().BeOfType<IssueResult.Authorized>().Which.Voucher.Coordinates.Number.Should().Be(77);
        f.Arca.CallCount(FakeArca.Authorize).Should().Be(1);
    }

    [Fact]
    public async Task SequenceMarkerWriteFailsAfterAuthorization_StillReturnsAuthorized_AndTheReplayRecoversByMatch()
    {
        var scripted = new ScriptedStore(new InMemoryIdempotencyStore());
        // El marcador se escribe al reservar (1.ª vez) y al resolver tras la respuesta de ARCA (2.ª): la 2.ª falla.
        scripted.FailOnce(StoreOp.Set, k => k == IssueFixture.SequenceKey(), skip: 1);
        using var f = new IssueFixture(store: scripted);

        var result = await f.Client.IssueAsync(IssueFixture.Request(), _sale, Ct);
        var replay = await f.Client.IssueAsync(IssueFixture.Request(), _sale, Ct);

        result.Should().BeOfType<IssueResult.Authorized>();
        replay.Should().BeOfType<IssueResult.Authorized>().Which.RecoveredByMatch.Should().BeTrue();
        f.Arca.CallCount(FakeArca.Authorize).Should().Be(1);
    }

    [Fact]
    public async Task SequenceMarkerWriteTimesOutAfterAuthorization_StillReturnsAuthorized()
    {
        var scripted = new ScriptedStore(new InMemoryIdempotencyStore());
        // Una escritura posterior a la respuesta corre sin token del llamador: una cancelación ahí es un timeout del store, no del llamador.
        scripted.FailOnce(StoreOp.Set, k => k == IssueFixture.SequenceKey(), skip: 1, failure: new TaskCanceledException("store timeout"));
        using var f = new IssueFixture(store: scripted);

        var result = await f.Client.IssueAsync(IssueFixture.Request(), _sale, Ct);

        result.Should().BeOfType<IssueResult.Authorized>();
    }

    [Fact]
    public async Task RejectionMarkWriteFailsAfterTheResponse_StillReturnsRejected()
    {
        var scripted = new ScriptedStore(new InMemoryIdempotencyStore());
        scripted.FailOnce(StoreOp.Set, k => k == IssueFixture.AttemptKey("sale"));
        using var f = new IssueFixture(store: scripted);
        f.Arca.OnceReject(10015);

        var result = await f.Client.IssueAsync(IssueFixture.Request(), _sale, Ct);

        result.Should().BeOfType<IssueResult.Rejected>();
    }

    [Fact]
    public async Task ConflictRecordWriteFailsAfterTheResponse_StillReturnsTheConflict()
    {
        var scripted = new ScriptedStore(new InMemoryIdempotencyStore());
        scripted.FailOnce(StoreOp.Add, k => k == IssueFixture.SettledKey("sale-2"));
        using var f = new IssueFixture(store: scripted);
        (await f.Client.IssueAsync(IssueFixture.Request(), new IssueOptions { IdempotencyKey = "sale-1" }, Ct)).Should().BeOfType<IssueResult.Authorized>();
        f.Arca.OnceStaleLast(76);

        var outcome = await f.Client.IssueAsync(IssueFixture.Request(), new IssueOptions { IdempotencyKey = "sale-2" }, Ct);

        outcome.Should().BeOfType<IssueResult.Conflict>().Which.Found.Number.Should().Be(77);
    }

    [Fact]
    public async Task ReservationWriteFailsBeforeSending_StillThrowsAndNothingIsSent()
    {
        var scripted = new ScriptedStore(new InMemoryIdempotencyStore());
        scripted.FailOnce(StoreOp.Add, k => k == IssueFixture.AttemptKey("sale"));
        using var f = new IssueFixture(store: scripted);

        var act = () => f.Client.IssueAsync(IssueFixture.Request(), _sale, Ct);

        await act.Should().ThrowAsync<ArcaConfigurationException>().WithMessage("ARCA store operation failed.");
        f.Arca.CallCount(FakeArca.Authorize).Should().Be(0);
    }

    // Ejecuta el lock completo y recién al liberarlo falla, como un store cuya conexión cae después de la acción.
    private sealed class ReleaseFailingStore(IIdempotencyStore inner) : IIdempotencyStore
    {
        public Task<string?> GetAsync(string key, CancellationToken cancellationToken = default) => inner.GetAsync(key, cancellationToken);

        public Task SetAsync(string key, string value, CancellationToken cancellationToken = default) => inner.SetAsync(key, value, cancellationToken);

        public Task<bool> AddAsync(string key, string value, CancellationToken cancellationToken = default) => inner.AddAsync(key, value, cancellationToken);

        public Task DeleteAsync(string key, CancellationToken cancellationToken = default) => inner.DeleteAsync(key, cancellationToken);

        public async Task<T> WithLockAsync<T>(string key, Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken = default)
        {
            await inner.WithLockAsync(key, action, cancellationToken);
            throw new IOException("lock release failed");
        }
    }

    [Fact]
    public async Task CancelledWhileWaitingForTheLock_ThrowsAndReservesNothing()
    {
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
        using var cts = new CancellationTokenSource();

        var waiting = _f.Client.IssueAsync(IssueFixture.Request(), _sale, cts.Token);
        await cts.CancelAsync();

        await ((Func<Task>)(() => waiting)).Should().ThrowAsync<OperationCanceledException>();
        release.SetResult();
        await holder;
        (await Store.GetAsync(IssueFixture.AttemptKey("sale"), Ct)).Should().BeNull();
        _f.Arca.CallCount(FakeArca.Authorize).Should().Be(0);
    }

    [Fact]
    public async Task CancelledAfterDispatch_KeepsTheReservationAndIsIndeterminateAborted()
    {
        using var cts = new CancellationTokenSource();
        _f.Arca.Once(FakeArca.Authorize, _ =>
        {
            cts.Cancel();
            throw new OperationCanceledException(cts.Token);
        });

        var result = await _f.Client.IssueAsync(IssueFixture.Request(), _sale, cts.Token);

        result.Should().BeOfType<IssueResult.Indeterminate>().Which.Lookup.Should().BeOfType<IndeterminateLookup.Aborted>();
        (await AttemptAsync()).Number.Should().Be(77);
        StoreRecords.ReadSequence((await Store.GetAsync(IssueFixture.SequenceKey(), Ct))!).ResolvedAt.Should().BeNull();
        _f.Arca.CallCount(FakeArca.Query).Should().Be(0);
    }

    /// <summary>Store que delega en otro y permite ocultar la primera lectura de una clave o fallar los <c>AddAsync</c>.</summary>
    private sealed class RacingStore(IIdempotencyStore inner, string hiddenKey) : IIdempotencyStore
    {
        private int _hide;

        public bool FailAdd { get; init; }

        public void HideFirstRead() => _hide = 1;

        public async Task<string?> GetAsync(string key, CancellationToken cancellationToken = default) =>
            key == hiddenKey && Interlocked.Exchange(ref _hide, 0) == 1 ? null : await inner.GetAsync(key, cancellationToken);

        public Task SetAsync(string key, string value, CancellationToken cancellationToken = default) => inner.SetAsync(key, value, cancellationToken);

        public Task<bool> AddAsync(string key, string value, CancellationToken cancellationToken = default) =>
            FailAdd ? throw new InvalidOperationException("driver") : inner.AddAsync(key, value, cancellationToken);

        public Task DeleteAsync(string key, CancellationToken cancellationToken = default) => inner.DeleteAsync(key, cancellationToken);

        public Task<T> WithLockAsync<T>(string key, Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken = default) =>
            inner.WithLockAsync(key, action, cancellationToken);
    }
}
