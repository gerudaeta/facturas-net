using System.Text.Json.Nodes;
using System.Xml.Linq;
using AwesomeAssertions;
using Facturas.Net.Internal;
using Facturas.Net.Tests.Support;

namespace Facturas.Net.Tests.Issuance;

/// <summary>
/// Barrera de secuencia, desplazamiento (superseded), sucesión y reenvío de rechazados: puerto de <c>vouchers-sequence.test.ts</c> (solo WSFE con store
/// coordinado). Omitidos: store sin <c>withLock</c> (D10), WSMTXCA, y los de store de archivo/lease (el lease es de cada implementación).
/// </summary>
public sealed class IssueSequenceTests : IDisposable
{
    private static readonly XNamespace _ns = WsfeHarness.Namespace;
    private const string Second = "20987654321";
    private const string Owner = IssueFixture.TaxId;
    private static readonly IssueRequest _other = IssueFixture.Request(25_000);
    private readonly IssueFixture _f = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private IIdempotencyStore Store => _f.Store!;

    public void Dispose() => _f.Dispose();

    private static IssueOptions Opt(string key, string? represented = null, long? number = null) =>
        new() { IdempotencyKey = key, RepresentedTaxId = represented, Number = number };

    private Task<IssueResult> IssueAsync(string key, IssueRequest? request = null, ArcaClient? client = null, string? represented = null, long? number = null) =>
        (client ?? _f.Client).IssueAsync(request ?? IssueFixture.Request(), Opt(key, represented, number), Ct);

    private Task<IssueResult> IssueWithTokenAsync(string key, CancellationToken token) =>
        _f.Client.IssueAsync(IssueFixture.Request(), Opt(key), token);

    private Task<IssueResult> RecoverAsync(string key, ArcaClient? client = null, string? represented = null) =>
        (client ?? _f.Client).RecoverAsync(key, new RecoverOptions { RepresentedTaxId = represented }, Ct);

    /// <summary>La escritura nunca llega a ARCA y la consulta tampoco puede responder.</summary>
    private async Task StrandAsync(string key, IssueRequest? request = null, ArcaClient? client = null, string? represented = null, long? number = null)
    {
        _f.Arca.OnceFail(FakeArca.Authorize);
        _f.Arca.OnceFail(FakeArca.Query);
        (await IssueAsync(key, request, client, represented, number)).Should().BeOfType<IssueResult.Indeterminate>();
    }

    /// <summary>La escritura de key1 espera en la cola de ARCA: su respuesta se pierde y la consulta falla. Devuelve quien la procesa después.</summary>
    private async Task<Action> QueueAsync(string key = "key1")
    {
        Action deliver = () => { };
        _f.Arca.Once(FakeArca.Authorize, body =>
        {
            deliver = () => _f.Arca.Commit(body);
            throw new HttpRequestException("response lost");
        });
        _f.Arca.OnceFail(FakeArca.Query);
        (await IssueAsync(key)).Should().BeOfType<IssueResult.Indeterminate>();
        return () => deliver();
    }

    /// <summary>key2 (otros datos) encuentra libre el 77, se lo toma a key1 y su escritura se pierde.</summary>
    private async Task SupersedeAsync()
    {
        _f.Arca.Once(FakeArca.Authorize, _ =>
        {
            _f.Arca.OnceFail(FakeArca.Query);
            throw new HttpRequestException("response lost");
        });
        (await IssueAsync("key2", _other)).Should().BeOfType<IssueResult.Indeterminate>();
    }

    /// <summary>Una escritura ajena toma el número justo antes de que llegue la de esta llamada, que recibe 10016.</summary>
    private void StrangerTakesTheNumber() =>
        _f.Arca.Once(FakeArca.Authorize, body =>
        {
            _f.Arca.Commit(body);
            return Task.FromResult<HttpResponseMessage?>(FakeArca.Reject(10016));
        });

    private async Task<SettledRecord?> SettledAsync(string key, string taxId = Owner) =>
        await Store.GetAsync(StoreKeys.Settled(ArcaEnvironment.Test, taxId, key), Ct) is { } json ? StoreRecords.ReadSettled(json) : null;

    private async Task<AttemptRecord?> AttemptAsync(string key, string taxId = Owner) =>
        await Store.GetAsync(IssueFixture.AttemptKey(key, taxId), Ct) is { } json ? StoreRecords.ReadAttempt(json) : null;

    private async Task RewriteAsync(string storeKey, Action<JsonObject> edit)
    {
        var json = JsonNode.Parse((await Store.GetAsync(storeKey, Ct))!)!.AsObject();
        edit(json);
        await Store.SetAsync(storeKey, json.ToJsonString(), Ct);
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            (DateTime.UtcNow < deadline).Should().BeTrue("the condition must hold within 10 s");
            await Task.Delay(5, Ct);
        }
    }

    private static Task Settle(Task task) => Task.WhenAny(task, Task.Delay(50, Ct));

    private static void AssertNumber(IssueResult result, long number) =>
        result.Should().BeOfType<IssueResult.Authorized>().Which.Voucher.Coordinates.Number.Should().Be(number);

    // ---- sequence coordination ----

    [Fact]
    public async Task KeylessSaleTakingTheNumberFirst_LeavesTheKeysFirstSendAsARecordedConflict()
    {
        _f.Arca.Once(FakeArca.Authorize, async _ =>
        {
            await _f.Client.IssueAsync(IssueFixture.Request(), cancellationToken: Ct);
            return null;
        });

        (await IssueAsync("key1")).Should().BeOfType<IssueResult.Conflict>();

        (await SettledAsync("key1")).Should().NotBeNull();
        foreach (var outcome in new[] { await IssueAsync("key1"), await RecoverAsync("key1") })
        {
            outcome.Should().BeOfType<IssueResult.Conflict>();
        }
    }

    [Fact]
    public async Task Barrier_BlocksTheNextClaimOnAnUnresolvedOneUntilRecoverSettlesIt()
    {
        _f.Arca.OnceLoseResponse();
        _f.Arca.OnceFail(FakeArca.Query);
        (await IssueAsync("a")).Should().BeOfType<IssueResult.Indeterminate>();
        _f.Arca.OnceFail(FakeArca.Query);
        var writes = _f.Arca.CallCount(FakeArca.Authorize);

        var blocked = await IssueAsync("b");

        blocked.Should().BeOfType<IssueResult.Indeterminate>().Which.Lookup.Should().Be(new IndeterminateLookup.Blocked("a", Owner));
        _f.Arca.CallCount(FakeArca.Authorize).Should().Be(writes);
        (await AttemptAsync("b")).Should().BeNull();

        var recovered = await RecoverAsync("a");

        recovered.Should().BeOfType<IssueResult.Authorized>().Which.RecoveredByMatch.Should().BeTrue();
        AssertNumber(recovered, 77);
        AssertNumber(await IssueAsync("b"), 78);
    }

    // ---- superseded claims ----

    [Fact]
    public async Task Superseded_NeverGivesAKeyTheCaeOfTheKeyThatReplacedIt()
    {
        await StrandAsync("key1");

        var second = await IssueAsync("key2");

        AssertNumber(second, 77);
        (await SettledAsync("key1")).Should().Match<SettledRecord>(s => s!.Kind == SettledKind.Superseded && s.Number == 77 && s.By == "key2" && s.ByTaxId == Owner);
        var writes = _f.Arca.CallCount(FakeArca.Authorize);
        foreach (var outcome in new[] { await IssueAsync("key1"), await RecoverAsync("key1") })
        {
            var indeterminate = outcome.Should().BeOfType<IssueResult.Indeterminate>().Subject;
            indeterminate.Attempted.Number.Should().Be(77);
            indeterminate.Lookup.Should().Be(new IndeterminateLookup.Superseded("key2", Owner));
        }

        _f.Arca.CallCount(FakeArca.Authorize).Should().Be(writes);
    }

    [Fact]
    public async Task Superseded_StaysInConflictWhenItsSuccessorMetAStranger()
    {
        await StrandAsync("key1");
        StrangerTakesTheNumber();
        (await IssueAsync("key2")).Should().BeOfType<IssueResult.Conflict>().Which.Found.Number.Should().Be(77);
        var writes = _f.Arca.CallCount(FakeArca.Authorize);

        foreach (var outcome in new[] { await IssueAsync("key1"), await RecoverAsync("key1") })
        {
            var conflict = outcome.Should().BeOfType<IssueResult.Conflict>().Subject;
            conflict.Attempted.Number.Should().Be(77);
            conflict.Found.Number.Should().Be(77);
        }

        _f.Arca.CallCount(FakeArca.Authorize).Should().Be(writes);
    }

    [Fact]
    public async Task Superseded_FollowsTheKeysThatTookTheNumberFromEachOther()
    {
        await StrandAsync("key1");
        _f.Arca.Once(FakeArca.Authorize, _ =>
        {
            _f.Arca.OnceFail(FakeArca.Query);
            throw new HttpRequestException("response lost");
        });
        (await IssueAsync("key2")).Should().BeOfType<IssueResult.Indeterminate>();
        AssertNumber(await IssueAsync("key3"), 77);
        var writes = _f.Arca.CallCount(FakeArca.Authorize);

        (await RecoverAsync("key1")).Should().BeOfType<IssueResult.Indeterminate>().Which.Lookup.Should().Be(new IndeterminateLookup.Superseded("key2", Owner));
        (await RecoverAsync("key2")).Should().BeOfType<IssueResult.Indeterminate>().Which.Lookup.Should().Be(new IndeterminateLookup.Superseded("key3", Owner));

        _f.Arca.CallCount(FakeArca.Authorize).Should().Be(writes);
    }

    [Fact]
    public async Task Superseded_NeverResendsAStrandedNumberWhileAnotherKeyClaimsTheSequence()
    {
        await StrandAsync("key1");

        var outcomes = await Task.WhenAll(IssueAsync("key1"), IssueAsync("key2"));

        var numbers = outcomes.OfType<IssueResult.Authorized>().Select(o => o.Voucher.Coordinates.Number).ToList();
        numbers.Should().NotBeEmpty().And.OnlyHaveUniqueItems();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Barrier_DoesNotSupersedeWhenArcaSaysTheSequenceAlreadyMoved(bool manualNumber)
    {
        await StrandAsync("key1");
        // ARCA avanzó más allá del 77 con un escritor que la consulta no ve: nada puede declararse libre. Un número manual no cambia la respuesta.
        _f.Arca.SetLast(IssueFixture.SalesPoint, IssueFixture.InvoiceC, 77);
        var writes = _f.Arca.CallCount(FakeArca.Authorize);

        var outcome = await IssueAsync("key2", number: manualNumber ? 77 : null);

        outcome.Should().BeOfType<IssueResult.Indeterminate>().Which.Lookup.Should().Be(new IndeterminateLookup.Blocked("key1", Owner));
        (await SettledAsync("key1")).Should().BeNull();
        _f.Arca.CallCount(FakeArca.Authorize).Should().Be(writes);
    }

    [Fact]
    public async Task Barrier_SupersedesOnlyForAClaimThatTakesTheStrandedNumber()
    {
        await StrandAsync("key1");
        var writes = _f.Arca.CallCount(FakeArca.Authorize);

        var outcome = await IssueAsync("key2", number: 78);

        outcome.Should().BeOfType<IssueResult.Indeterminate>().Which.Lookup.Should().Be(new IndeterminateLookup.Blocked("key1", Owner));
        (await SettledAsync("key1")).Should().BeNull();
        _f.Arca.CallCount(FakeArca.Authorize).Should().Be(writes);
    }

    [Fact]
    public async Task Barrier_BlockedResponseCarriesTheCurrentRequestWhenAsked()
    {
        await StrandAsync("key1");

        var outcome = await _f.Client.IssueAsync(IssueFixture.Request(25_000), Opt("key2", number: 78) with { IncludeRequest = true }, Ct);

        outcome.Should().BeOfType<IssueResult.Indeterminate>().Which.Request!.TotalAmount.Should().Be(25_000);
    }

    [Fact]
    public async Task Barrier_ResolvesTheMarkerWhenARetryReachesArcaSoTheNextKeyNeedsNoConsultation()
    {
        await StrandAsync("key1");

        AssertNumber(await IssueAsync("key1"), 77);

        StoreRecords.ReadSequence((await Store.GetAsync(IssueFixture.SequenceKey(), Ct))!).Should().Match<SequenceRecord>(m => m.Key == "key1" && m.ResolvedAt != null);
        var lookups = _f.Arca.CallCount(FakeArca.Query);
        AssertNumber(await IssueAsync("key2"), 78);
        _f.Arca.CallCount(FakeArca.Query).Should().Be(lookups);
    }

    [Fact]
    public async Task Superseded_StaysBlockedWhileItsNumberStaysEmpty()
    {
        await StrandAsync("key1");
        _f.Arca.OnceReject(10016);
        (await IssueAsync("key2")).Should().BeOfType<IssueResult.Rejected>();
        var writes = _f.Arca.CallCount(FakeArca.Authorize);

        foreach (var outcome in new[] { await IssueAsync("key1"), await RecoverAsync("key1") })
        {
            var indeterminate = outcome.Should().BeOfType<IssueResult.Indeterminate>().Subject;
            indeterminate.Attempted.Number.Should().Be(77);
            indeterminate.Lookup.Should().Be(new IndeterminateLookup.Blocked("key2", Owner));
        }

        _f.Arca.CallCount(FakeArca.Authorize).Should().Be(writes);
    }

    [Fact]
    public async Task Rejected_NeverGivesAKeyItsSuccessorsCae()
    {
        _f.Arca.OnceReject(10015);
        (await IssueAsync("key1")).Should().BeOfType<IssueResult.Rejected>().Which.Attempted.Number.Should().Be(77);
        var lookups = _f.Arca.CallCount(FakeArca.Query);

        // El rechazo resuelve el claim: la clave siguiente toma el 77 sin consultar.
        var second = await IssueAsync("key2");

        AssertNumber(second, 77);
        second.Should().BeOfType<IssueResult.Authorized>().Which.Voucher.Cae.Should().Be(FakeArca.Cae);
        _f.Arca.CallCount(FakeArca.Query).Should().Be(lookups);
        var writes = _f.Arca.CallCount(FakeArca.Authorize);
        foreach (var outcome in new[] { await IssueAsync("key1"), await RecoverAsync("key1") })
        {
            outcome.Should().BeOfType<IssueResult.Conflict>().Which.Attempted.Number.Should().Be(77);
        }

        _f.Arca.CallCount(FakeArca.Authorize).Should().Be(writes);
    }

    [Fact]
    public async Task Rejected_KeyStaysOffANumberTakenOutsideTheBarrier()
    {
        _f.Arca.OnceReject(10015);
        (await IssueAsync("key1")).Should().BeOfType<IssueResult.Rejected>();
        AssertNumber(await _f.Client.IssueAsync(IssueFixture.Request(), cancellationToken: Ct), 77);
        var writes = _f.Arca.CallCount(FakeArca.Authorize);

        foreach (var outcome in new[] { await RecoverAsync("key1"), await IssueAsync("key1") })
        {
            outcome.Should().BeOfType<IssueResult.Conflict>().Which.Found.Number.Should().Be(77);
        }

        _f.Arca.CallCount(FakeArca.Authorize).Should().Be(writes);
    }

    [Fact]
    public async Task Rejected_KeyIsResentWhileItsNumberIsStillFree()
    {
        _f.Arca.OnceReject(10015);
        (await IssueAsync("key1")).Should().BeOfType<IssueResult.Rejected>();

        var resent = await IssueAsync("key1");

        resent.Should().BeOfType<IssueResult.Authorized>().Which.RecoveredByMatch.Should().BeFalse();
        AssertNumber(resent, 77);
        _f.Arca.CallCount(FakeArca.Authorize).Should().Be(2);
        (await IssueAsync("key1")).Should().BeOfType<IssueResult.Authorized>().Which.RecoveredByMatch.Should().BeTrue();
        _f.Arca.CallCount(FakeArca.Authorize).Should().Be(2);
    }

    [Fact]
    public async Task Rejected_ConcurrentSameKeyCallResendsItsRejectedNumber()
    {
        _f.Arca.OnceReject(10015);

        var outcomes = await Task.WhenAll(IssueAsync("sale"), IssueAsync("sale"));

        outcomes.Select(o => o.GetType().Name).Order().Should().Equal(nameof(IssueResult.Authorized), nameof(IssueResult.Rejected));
        (await SettledAsync("sale")).Should().BeNull();
        _f.Arca.Calls(FakeArca.Authorize).Select(c => c.Descendants(_ns + "CbteDesde").Single().Value).Should().Equal("77", "77");
    }

    [Fact]
    public async Task Rejected_ManualNumberDoesNotBlockTheSequence()
    {
        // ARCA solo toma el 77: el 80 manual se rechaza.
        (await IssueAsync("key1", number: 80)).Should().BeOfType<IssueResult.Rejected>().Which.Attempted.Number.Should().Be(80);
        AssertNumber(await IssueAsync("key2"), 77);
        (await SettledAsync("key1")).Should().BeNull();

        var recovered = await RecoverAsync("key1");

        var indeterminate = recovered.Should().BeOfType<IssueResult.Indeterminate>().Subject;
        indeterminate.Attempted.Number.Should().Be(80);
        indeterminate.Lookup.Should().BeOfType<IndeterminateLookup.NotFound>();
        (await IssueAsync("key1", number: 80)).Should().BeOfType<IssueResult.Rejected>().Which.Attempted.Number.Should().Be(80);
    }

    // ---- rejected retries ----

    [Fact]
    public async Task Retry_TwoConcurrentRetriesOfARejectedKeyGetItsOwnVoucher()
    {
        _f.Arca.OnceReject(10015);
        (await IssueAsync("key1")).Should().BeOfType<IssueResult.Rejected>();

        var outcomes = await Task.WhenAll(IssueAsync("key1"), IssueAsync("key1"));

        outcomes.Should().AllBeOfType<IssueResult.Authorized>();
        outcomes.ToList().ForEach(o => AssertNumber(o, 77));
        (await SettledAsync("key1")).Should().BeNull();
        _f.Arca.CallCount(FakeArca.Authorize).Should().Be(2);
    }

    [Fact]
    public async Task Retry_ReopensTheClaimBeforeARejectedKeyResends()
    {
        _f.Arca.OnceReject(10015);
        (await IssueAsync("key1")).Should().BeOfType<IssueResult.Rejected>();
        // El reenvío no tiene respuesta y la consulta posterior no puede responder.
        _f.Arca.Once(FakeArca.Query, FakeArca.Absent());
        _f.Arca.OnceFail(FakeArca.Authorize);
        _f.Arca.OnceFail(FakeArca.Query);

        (await IssueAsync("key1")).Should().BeOfType<IssueResult.Indeterminate>();

        StoreRecords.ReadSequence((await Store.GetAsync(IssueFixture.SequenceKey(), Ct))!).ResolvedAt.Should().BeNull();
        AssertNumber(await IssueAsync("key2"), 77);
        (await IssueAsync("key1")).Should().BeOfType<IssueResult.Indeterminate>().Which.Lookup.Should().Be(new IndeterminateLookup.Superseded("key2", Owner));
    }

    [Fact]
    public async Task Retry_NeverResendsANumberAnotherKeyHoldsUnresolved()
    {
        _f.Arca.OnceReject(10015);
        (await IssueAsync("key1")).Should().BeOfType<IssueResult.Rejected>();
        await StrandAsync("key2");
        var writes = _f.Arca.CallCount(FakeArca.Authorize);

        var outcome = await IssueAsync("key1");

        var indeterminate = outcome.Should().BeOfType<IssueResult.Indeterminate>().Subject;
        indeterminate.Attempted.Number.Should().Be(77);
        indeterminate.Lookup.Should().Be(new IndeterminateLookup.Blocked("key2", Owner));
        _f.Arca.CallCount(FakeArca.Authorize).Should().Be(writes);
    }

    [Fact]
    public async Task Retry_WaitsForRecoverOnTheSameSequence()
    {
        _f.Arca.OnceReject(10015);
        (await IssueAsync("key1")).Should().BeOfType<IssueResult.Rejected>();
        var gate = new TaskCompletionSource();
        _f.Arca.Once(FakeArca.Query, async _ =>
        {
            await gate.Task;
            return null;
        });
        var lookups = _f.Arca.CallCount(FakeArca.Query);
        var recovering = RecoverAsync("key1");
        await WaitForAsync(() => _f.Arca.CallCount(FakeArca.Query) > lookups);
        var retrying = IssueAsync("key1");
        await Settle(retrying);

        gate.SetResult();

        // recover() todavía ve el rechazo y el número vacío; el reenvío va después.
        (await recovering).Should().BeOfType<IssueResult.Indeterminate>().Which.Lookup.Should().BeOfType<IndeterminateLookup.NotFound>();
        AssertNumber(await retrying, 77);
        (await SettledAsync("key1")).Should().BeNull();
        (await RecoverAsync("key1")).Should().BeOfType<IssueResult.Authorized>().Which.RecoveredByMatch.Should().BeTrue();
    }

    [Fact]
    public async Task Recover_ReadsTheRejectionAgainOnceItHoldsTheLock()
    {
        _f.Arca.OnceReject(10015);
        (await IssueAsync("key1")).Should().BeOfType<IssueResult.Rejected>();
        var gate = new TaskCompletionSource();
        _f.Arca.Once(FakeArca.Query, async _ =>
        {
            await gate.Task;
            return null;
        });
        var lookups = _f.Arca.CallCount(FakeArca.Query);
        var retrying = IssueAsync("key1");
        await WaitForAsync(() => _f.Arca.CallCount(FakeArca.Query) > lookups);
        var recovering = RecoverAsync("key1");
        await Settle(recovering);

        gate.SetResult();

        AssertNumber(await retrying, 77);
        (await recovering).Should().BeOfType<IssueResult.Authorized>().Which.RecoveredByMatch.Should().BeTrue();
        (await SettledAsync("key1")).Should().BeNull();
    }

    [Fact]
    public async Task Recover_NeverTakesAStrangersCaeDuringARetry()
    {
        _f.Arca.OnceReject(10015);
        (await IssueAsync("key1")).Should().BeOfType<IssueResult.Rejected>();
        var gate = new TaskCompletionSource();
        _f.Arca.Once(FakeArca.Query, async _ =>
        {
            await gate.Task;
            return null;
        });
        var lookups = _f.Arca.CallCount(FakeArca.Query);
        var recovering = RecoverAsync("key1");
        await WaitForAsync(() => _f.Arca.CallCount(FakeArca.Query) > lookups);
        // El reenvío va al 77, pero una venta sin clave con los mismos datos llegó primero.
        StrangerTakesTheNumber();
        var retrying = IssueAsync("key1");
        await Settle(retrying);

        gate.SetResult();

        (await recovering).Should().NotBeOfType<IssueResult.Authorized>();
        (await retrying).Should().BeOfType<IssueResult.Conflict>().Which.Found.Number.Should().Be(77);
        (await RecoverAsync("key1")).Should().BeOfType<IssueResult.Conflict>();
    }

    [Fact]
    public async Task Retry_TreatsAVoucherLandingDuringTheResendAsAStrangers()
    {
        _f.Arca.OnceReject(10015);
        (await IssueAsync("key1")).Should().BeOfType<IssueResult.Rejected>();
        StrangerTakesTheNumber();

        (await IssueAsync("key1")).Should().BeOfType<IssueResult.Conflict>().Which.Found.Number.Should().Be(77);
    }

    [Fact]
    public async Task Retry_ADoubleSubmitNeverSupersedesItsOwnKey()
    {
        _f.Arca.OnceFail(FakeArca.Authorize);
        _f.Arca.OnceFail(FakeArca.Query);

        var outcomes = await Task.WhenAll(IssueAsync("sale"), IssueAsync("sale"));

        outcomes.Select(o => o.GetType().Name).Order().Should().Equal(nameof(IssueResult.Authorized), nameof(IssueResult.Indeterminate));
        (await SettledAsync("sale")).Should().BeNull();
    }

    [Fact]
    public async Task Barrier_LetsTheNextKeyPassARejectionWhoseMarkerNeverResolved()
    {
        var scripted = new ScriptedStore(new InMemoryIdempotencyStore());
        // El marcador se escribe al reservar (1.ª vez) y al resolver tras el rechazo (2.ª): la 2.ª se pierde, el rechazo queda marcado.
        scripted.FailOnce(StoreOp.Set, k => k == IssueFixture.SequenceKey(), skip: 1);
        using var f = new IssueFixture(store: scripted);
        f.Arca.OnceReject(10015);
        // La falla es posterior a la respuesta de ARCA: el rechazo se devuelve igual.
        (await f.Client.IssueAsync(IssueFixture.Request(), Opt("key1"), Ct)).Should().BeOfType<IssueResult.Rejected>();
        var lookups = f.Arca.CallCount(FakeArca.Query);

        var second = await f.Client.IssueAsync(IssueFixture.Request(), Opt("key2"), Ct);

        AssertNumber(second, 77);
        f.Arca.CallCount(FakeArca.Query).Should().Be(lookups);
        (await f.Client.IssueAsync(IssueFixture.Request(), Opt("key1"), Ct)).Should().BeOfType<IssueResult.Conflict>().Which.Found.Number.Should().Be(77);
    }

    [Fact]
    public async Task Barrier_BlocksBehindAnUnansweredManualNumberAheadOfTheSequence()
    {
        await StrandAsync("key1", number: 80);

        // ARCA está en 77: key2 nunca escribiría el 80, así que key1 sigue sin resolver.
        var outcome = await IssueAsync("key2");

        outcome.Should().BeOfType<IssueResult.Indeterminate>().Which.Lookup.Should().Be(new IndeterminateLookup.Blocked("key1", Owner));
        (await SettledAsync("key1")).Should().BeNull();
    }

    // ---- issuers sharing a sequence ----

    [Fact]
    public async Task Issuers_ARejectedKeyNeverTakesAnotherIssuersClaimOnTheSameKey()
    {
        var b = _f.Sibling(Second);
        _f.Arca.OnceReject(10015);
        (await IssueAsync("sale", represented: IssueFixture.Represented)).Should().BeOfType<IssueResult.Rejected>();
        // El otro emisor reclama el 77 bajo la misma clave y su escritura se pierde.
        await StrandAsync("sale", client: b, represented: IssueFixture.Represented);
        var writes = _f.Arca.CallCount(FakeArca.Authorize);

        var outcome = await IssueAsync("sale", represented: IssueFixture.Represented);

        outcome.Should().BeOfType<IssueResult.Indeterminate>().Which.Lookup.Should().Be(new IndeterminateLookup.Blocked("sale", Second));
        _f.Arca.CallCount(FakeArca.Authorize).Should().Be(writes);
    }

    [Fact]
    public async Task Issuers_TheMarkerNamesTheIssuerThatHoldsTheClaim()
    {
        await StrandAsync("sale-1", represented: IssueFixture.Represented);

        StoreRecords.ReadSequence((await Store.GetAsync(IssueFixture.SequenceKey(IssueFixture.Represented), Ct))!)
            .Should().Match<SequenceRecord>(m => m.Key == "sale-1" && m.IssuerTaxId == Owner && m.Number == 77);
    }

    [Fact]
    public async Task Issuers_TheMarkerNamesTheIssuerThatReclaimedARejectedKey()
    {
        var b = _f.Sibling(Second);
        _f.Arca.OnceReject(10015);
        (await IssueAsync("sale", represented: IssueFixture.Represented)).Should().BeOfType<IssueResult.Rejected>();
        // El reenvío encuentra libre el 77, sale y no tiene respuesta.
        _f.Arca.Once(FakeArca.Query, FakeArca.Absent());
        _f.Arca.OnceFail(FakeArca.Authorize);
        _f.Arca.OnceFail(FakeArca.Query);
        (await IssueAsync("sale", represented: IssueFixture.Represented)).Should().BeOfType<IssueResult.Indeterminate>();
        _f.Arca.OnceFail(FakeArca.Query);
        var writes = _f.Arca.CallCount(FakeArca.Authorize);

        var outcome = await IssueAsync("other", client: b, represented: IssueFixture.Represented);

        outcome.Should().BeOfType<IssueResult.Indeterminate>().Which.Lookup.Should().Be(new IndeterminateLookup.Blocked("sale", Owner));
        _f.Arca.CallCount(FakeArca.Authorize).Should().Be(writes);
    }

    [Fact]
    public async Task Issuers_AnotherIssuerIsBlockedOnTheUnresolvedClaim()
    {
        await StrandAsync("sale-1", represented: IssueFixture.Represented);
        _f.Arca.OnceFail(FakeArca.Query);
        var writes = _f.Arca.CallCount(FakeArca.Authorize);

        var outcome = await IssueAsync("sale-2", client: _f.Sibling(Second), represented: IssueFixture.Represented);

        var indeterminate = outcome.Should().BeOfType<IssueResult.Indeterminate>().Subject;
        indeterminate.Attempted.Number.Should().Be(77);
        indeterminate.Lookup.Should().Be(new IndeterminateLookup.Blocked("sale-1", Owner));
        _f.Arca.CallCount(FakeArca.Authorize).Should().Be(writes);
    }

    [Theory]
    [InlineData("sale-2")]
    [InlineData("sale-1")]
    public async Task Issuers_NeverGiveOneIssuersKeyTheCaeOfAKeyFromAnotherIssuer(string key)
    {
        await StrandAsync("sale-1", represented: IssueFixture.Represented);

        // El segundo emisor prueba que el 77 está libre y desplaza la clave del primero.
        AssertNumber(await IssueAsync(key, client: _f.Sibling(Second), represented: IssueFixture.Represented), 77);

        (await SettledAsync("sale-1")).Should().Match<SettledRecord>(s => s!.Kind == SettledKind.Superseded && s.Number == 77 && s.By == key && s.ByTaxId == Second);
        var writes = _f.Arca.CallCount(FakeArca.Authorize);
        var recovered = await RecoverAsync("sale-1", represented: IssueFixture.Represented);
        var indeterminate = recovered.Should().BeOfType<IssueResult.Indeterminate>().Subject;
        indeterminate.Attempted.Number.Should().Be(77);
        indeterminate.Lookup.Should().Be(new IndeterminateLookup.Superseded(key, Second));
        _f.Arca.CallCount(FakeArca.Authorize).Should().Be(writes);
    }

    [Fact]
    public async Task Issuers_FollowTheSuccessionIntoTheOtherIssuersRecords()
    {
        await StrandAsync("sale-1", represented: IssueFixture.Represented);
        StrangerTakesTheNumber();

        (await IssueAsync("sale-2", client: _f.Sibling(Second), represented: IssueFixture.Represented)).Should().BeOfType<IssueResult.Conflict>();

        (await SettledAsync("sale-1")).Should().Match<SettledRecord>(s => s!.Kind == SettledKind.Superseded && s.By == "sale-2" && s.ByTaxId == Second);
        var recovered = await RecoverAsync("sale-1", represented: IssueFixture.Represented);
        var conflict = recovered.Should().BeOfType<IssueResult.Conflict>().Subject;
        conflict.Attempted.Number.Should().Be(77);
        conflict.Found.Number.Should().Be(77);
    }

    [Fact]
    public async Task Issuers_ReadAMarkerWrittenBeforeItNamedItsIssuer()
    {
        await StrandAsync("sale-1", represented: IssueFixture.Represented);
        await RewriteAsync(IssueFixture.SequenceKey(IssueFixture.Represented), json => json.Remove("issuerTaxId"));
        _f.Arca.OnceFail(FakeArca.Query);

        var outcome = await IssueAsync("sale-2", represented: IssueFixture.Represented);

        // Sin emisor, el marcador se lee como un claim del propio llamador.
        outcome.Should().BeOfType<IssueResult.Indeterminate>().Which.Lookup.Should().Be(new IndeterminateLookup.Blocked("sale-1", Owner));
    }

    [Fact]
    public async Task Issuers_ASupersededRecordWrittenBeforeItNamedASuccessorIssuerNamesTheCaller()
    {
        await StrandAsync("sale-1", represented: IssueFixture.Represented);
        AssertNumber(await IssueAsync("sale-2", represented: IssueFixture.Represented), 77);
        await RewriteAsync(IssueFixture.SettledKey("sale-1"), json => json.Remove("byTaxId"));

        var recovered = await RecoverAsync("sale-1", represented: IssueFixture.Represented);

        recovered.Should().BeOfType<IssueResult.Indeterminate>().Which.Lookup.Should().Be(new IndeterminateLookup.Superseded("sale-2", Owner));
    }

    [Fact]
    public async Task Issuers_AMarkerWhoseIssuerIsNotAStringIsRefused()
    {
        await StrandAsync("sale-1", represented: IssueFixture.Represented);
        await RewriteAsync(IssueFixture.SequenceKey(IssueFixture.Represented), json => json["issuerTaxId"] = 20_123);

        var act = () => IssueAsync("sale-2", represented: IssueFixture.Represented);

        await act.Should().ThrowAsync<ArcaConfigurationException>().WithMessage("*Invalid ARCA sequence record*");
    }

    [Fact]
    public async Task Issuers_AnUnrepresentedClaimIsConsultedInTheNumberingItAdvanced()
    {
        // El contribuyente emite con su propio certificado: su reserva no nombra CUIT representado. Un contador que lo representa comparte el store.
        var taxpayer = _f.Sibling(IssueFixture.Represented);
        await StrandAsync("sale-1", client: taxpayer);
        var lookups = _f.Arca.Calls(FakeArca.Query).Count;

        var outcome = await IssueAsync("sale-2", represented: IssueFixture.Represented);

        AssertNumber(outcome, 77);
        // La consulta de la barrera lee la numeración del contribuyente, no la propia del contador.
        _f.Arca.Calls(FakeArca.Query).Skip(lookups).First().Descendants(_ns + "Cuit").Single().Value.Should().Be(IssueFixture.Represented);
        (await SettledAsync("sale-1", IssueFixture.Represented)).Should().Match<SettledRecord>(s => s!.Kind == SettledKind.Superseded && s.By == "sale-2" && s.ByTaxId == Owner);
        (await RecoverAsync("sale-1", taxpayer)).Should().BeOfType<IssueResult.Indeterminate>().Which.Lookup.Should().Be(new IndeterminateLookup.Superseded("sale-2", Owner));
    }

    [Fact]
    public async Task Issuers_ASupersededRecordWhoseSuccessorIssuerIsNotAStringIsRefused()
    {
        await StrandAsync("sale-1", represented: IssueFixture.Represented);
        AssertNumber(await IssueAsync("sale-2", client: _f.Sibling(Second), represented: IssueFixture.Represented), 77);
        await RewriteAsync(IssueFixture.SettledKey("sale-1"), json => json["byTaxId"] = 20_987);

        var act = () => RecoverAsync("sale-1", represented: IssueFixture.Represented);

        await act.Should().ThrowAsync<ArcaConfigurationException>().WithMessage("*Invalid ARCA settled record*");
    }

    // ---- claim durability ----

    [Fact]
    public async Task Claim_WritesTheSequenceMarkerBeforeTheReservation()
    {
        var scripted = new ScriptedStore(new InMemoryIdempotencyStore());
        scripted.FailOnce(StoreOp.Set, k => k == IssueFixture.SequenceKey());
        using var f = new IssueFixture(store: scripted);

        var act = () => f.Client.IssueAsync(IssueFixture.Request(), Opt("a"), Ct);

        await act.Should().ThrowAsync<ArcaConfigurationException>().WithMessage("ARCA store operation failed.");
        f.Arca.CallCount(FakeArca.Authorize).Should().Be(0);
        (await scripted.GetAsync(IssueFixture.AttemptKey("a"), Ct)).Should().BeNull();
        (await scripted.GetAsync(IssueFixture.SequenceKey(), Ct)).Should().BeNull();
        AssertNumber(await f.Client.IssueAsync(IssueFixture.Request(), Opt("b"), Ct), 77);
        var recover = () => f.Client.RecoverAsync("a", cancellationToken: Ct);
        (await recover.Should().ThrowAsync<ArcaValidationException>()).Which.Code.Should().Be(ArcaValidationCodes.ReservationNotFound);
        var again = await f.Client.IssueAsync(IssueFixture.Request(), Opt("a"), Ct);
        again.Should().BeOfType<IssueResult.Authorized>().Which.RecoveredByMatch.Should().BeFalse();
        AssertNumber(again, 78);
    }

    [Fact]
    public async Task Claim_HandsOverANumberWhoseMarkerHasNoReservation()
    {
        var scripted = new ScriptedStore(new InMemoryIdempotencyStore());
        scripted.FailOnce(StoreOp.Add, k => k == IssueFixture.AttemptKey("a"));
        using var f = new IssueFixture(store: scripted);
        var act = () => f.Client.IssueAsync(IssueFixture.Request(), Opt("a"), Ct);
        await act.Should().ThrowAsync<ArcaConfigurationException>();
        f.Arca.CallCount(FakeArca.Authorize).Should().Be(0);
        StoreRecords.ReadSequence((await scripted.GetAsync(IssueFixture.SequenceKey(), Ct))!).Should().Match<SequenceRecord>(m => m.Key == "a" && m.Number == 77);
        (await scripted.GetAsync(IssueFixture.AttemptKey("a"), Ct)).Should().BeNull();

        // Esa clave nunca envió: la barrera libera sin consultar a ARCA.
        AssertNumber(await f.Client.IssueAsync(IssueFixture.Request(), Opt("b"), Ct), 77);

        f.Arca.CallCount(FakeArca.Query).Should().Be(0);
        var recover = () => f.Client.RecoverAsync("a", cancellationToken: Ct);
        (await recover.Should().ThrowAsync<ArcaValidationException>()).Which.Field.Should().Be("idempotencyKey");
        AssertNumber(await f.Client.IssueAsync(IssueFixture.Request(), Opt("a"), Ct), 78);
    }

    [Fact]
    public async Task Claim_AReservationLostBeforeItsSubmissionNeverTakesTheNextKeysCae()
    {
        var scripted = new ScriptedStore(new InMemoryIdempotencyStore());
        // El proceso muere con la reserva escrita y el envío sin hacer.
        scripted.FailAfterOnce(StoreOp.Add, k => k == IssueFixture.AttemptKey("a"));
        using var f = new IssueFixture(store: scripted);
        var act = () => f.Client.IssueAsync(IssueFixture.Request(), Opt("a"), Ct);
        await act.Should().ThrowAsync<ArcaConfigurationException>();
        f.Arca.CallCount(FakeArca.Authorize).Should().Be(0);

        // Mismos datos fiscales bajo la clave siguiente: la barrera prueba que el 77 está libre.
        var second = await f.Client.IssueAsync(IssueFixture.Request(), Opt("b"), Ct);

        second.Should().BeOfType<IssueResult.Authorized>().Which.RecoveredByMatch.Should().BeFalse();
        AssertNumber(second, 77);
        foreach (var outcome in new[] { await f.Client.RecoverAsync("a", cancellationToken: Ct), await f.Client.IssueAsync(IssueFixture.Request(), Opt("a"), Ct) })
        {
            var indeterminate = outcome.Should().BeOfType<IssueResult.Indeterminate>().Subject;
            indeterminate.Attempted.Number.Should().Be(77);
            indeterminate.Lookup.Should().Be(new IndeterminateLookup.Superseded("b", Owner));
        }

        f.Arca.CallCount(FakeArca.Authorize).Should().Be(1);
    }

    [Fact]
    public async Task Claim_ReadsTheSequenceMarkerOncePerIssuance()
    {
        var scripted = new ScriptedStore(new InMemoryIdempotencyStore());
        using var f = new IssueFixture(store: scripted);
        foreach (var key in new[] { "a", "b" })
        {
            scripted.ResetReads();

            (await f.Client.IssueAsync(IssueFixture.Request(), Opt(key), Ct)).Should().BeOfType<IssueResult.Authorized>();

            // La barrera lo lee; el claim resuelve el marcador que acaba de escribir.
            scripted.Reads(IssueFixture.SequenceKey()).Should().Be(1);
        }
    }

    [Fact]
    public async Task Claim_TheMarkerStaysOnTheWinnerWhenASameKeyCallLosesTheRace()
    {
        var outcomes = await Task.WhenAll(IssueAsync("sale"), IssueAsync("sale"));

        outcomes.Should().AllBeOfType<IssueResult.Authorized>();
        _f.Arca.CallCount(FakeArca.Authorize).Should().Be(1);
        _f.Arca.CallCount(FakeArca.LastAuthorized).Should().Be(1);
        StoreRecords.ReadSequence((await Store.GetAsync(IssueFixture.SequenceKey(), Ct))!).Should().Match<SequenceRecord>(m => m.Key == "sale" && m.Number == 77 && m.ResolvedAt != null);
        AssertNumber(await IssueAsync("next"), 78);
    }

    // ---- deadline ----

    [Fact]
    public async Task Deadline_AnswersAbortedAfterTheWriteAndRecoverSettlesIt()
    {
        using var cts = new CancellationTokenSource();
        _f.Arca.Once(FakeArca.Authorize, body =>
        {
            // La escritura llegó a ARCA; el deadline del llamador vence antes de la respuesta.
            _f.Arca.Commit(body);
            cts.Cancel();
            throw new HttpRequestException("response lost");
        });

        var outcome = await IssueWithTokenAsync("sale", cts.Token);

        var indeterminate = outcome.Should().BeOfType<IssueResult.Indeterminate>().Subject;
        indeterminate.Attempted.Number.Should().Be(77);
        indeterminate.Lookup.Should().BeOfType<IndeterminateLookup.Aborted>();
        _f.Arca.CallCount(FakeArca.Query).Should().Be(0);
        var recovered = await RecoverAsync("sale");
        recovered.Should().BeOfType<IssueResult.Authorized>().Which.RecoveredByMatch.Should().BeTrue();
        recovered.Should().BeOfType<IssueResult.Authorized>().Which.Voucher.Cae.Should().Be(FakeArca.Cae);
    }

    // ---- rejections after an unanswered send ----

    /// <summary>La escritura llega a ARCA, la respuesta se pierde y la consulta no puede responder.</summary>
    private async Task StrandLandedAsync(string key)
    {
        _f.Arca.OnceLoseResponse();
        _f.Arca.OnceFail(FakeArca.Query);
        (await IssueAsync(key)).Should().BeOfType<IssueResult.Indeterminate>();
    }

    /// <summary>La primera consulta del reintento va atrasada (vacía) y la siguiente falla.</summary>
    private void LagThenFail()
    {
        _f.Arca.Once(FakeArca.Query, FakeArca.Absent());
        _f.Arca.OnceFail(FakeArca.Query);
    }

    [Fact]
    public async Task UnansweredSend_ARejectionThatFollowsAnUnansweredClaimIsNeverMarked()
    {
        await StrandLandedAsync("key1");
        LagThenFail();

        // El 10016 dice que el 77 está tomado, quizá por la propia escritura de la clave: se desconoce.
        (await IssueAsync("key1")).Should().BeOfType<IssueResult.Indeterminate>().Which.Lookup.Should().BeOfType<IndeterminateLookup.Failed>();

        (await AttemptAsync("key1"))!.RejectedAt.Should().BeNull();
        (await IssueAsync("key1")).Should().BeOfType<IssueResult.Authorized>().Which.RecoveredByMatch.Should().BeTrue();
        (await SettledAsync("key1")).Should().BeNull();
    }

    [Fact]
    public async Task UnansweredSend_RecoverMatchesTheKeysOwnVoucherAfterThatRejection()
    {
        await StrandLandedAsync("key1");
        LagThenFail();
        await IssueAsync("key1");

        var recovered = await RecoverAsync("key1");

        recovered.Should().BeOfType<IssueResult.Authorized>().Which.RecoveredByMatch.Should().BeTrue();
        AssertNumber(recovered, 77);
        (await SettledAsync("key1")).Should().BeNull();
    }

    [Fact]
    public async Task UnansweredSend_ARejectionThatFollowsAnUnansweredResendIsNeverMarked()
    {
        _f.Arca.OnceReject(10015);
        (await IssueAsync("key1")).Should().BeOfType<IssueResult.Rejected>();
        // El reenvío tras el rechazo aterriza sin respuesta: el 77 está vacío cuando se lo revisa y la consulta posterior falla.
        _f.Arca.Once(FakeArca.Query, FakeArca.Absent());
        _f.Arca.OnceLoseResponse();
        _f.Arca.OnceFail(FakeArca.Query);
        (await IssueAsync("key1")).Should().BeOfType<IssueResult.Indeterminate>();
        LagThenFail();

        (await IssueAsync("key1")).Should().BeOfType<IssueResult.Indeterminate>().Which.Lookup.Should().BeOfType<IndeterminateLookup.Failed>();

        (await AttemptAsync("key1"))!.RejectedAt.Should().BeNull();
        (await IssueAsync("key1")).Should().BeOfType<IssueResult.Authorized>().Which.RecoveredByMatch.Should().BeTrue();
        (await SettledAsync("key1")).Should().BeNull();
    }

    // ---- a superseded key's own late write ----

    [Theory]
    [InlineData("key1", "key2")]
    [InlineData("key2", "key1")]
    public async Task LateWrite_GivesKey1TheVoucherItsLateRequestWrote(string first, string next)
    {
        var deliver = await QueueAsync();
        await SupersedeAsync();
        deliver();
        var writes = _f.Arca.CallCount(FakeArca.Authorize);
        var outcomes = new Dictionary<string, IssueResult>();

        foreach (var key in new[] { first, next })
        {
            outcomes[key] = await IssueAsync(key, key == "key1" ? null : _other);
        }

        var own = outcomes["key1"].Should().BeOfType<IssueResult.Authorized>().Subject;
        own.RecoveredByMatch.Should().BeTrue();
        own.Voucher.Coordinates.Number.Should().Be(77);
        own.Voucher.Cae.Should().Be(FakeArca.Cae);
        // El comprobante no es de key2: key2 queda para que una persona lo resuelva.
        var conflict = outcomes["key2"].Should().BeOfType<IssueResult.Conflict>().Subject;
        conflict.Attempted.Number.Should().Be(77);
        conflict.Found.Number.Should().Be(77);
        AssertNumber(await RecoverAsync("key1"), 77);
        _f.Arca.CallCount(FakeArca.Authorize).Should().Be(writes);
    }

    [Fact]
    public async Task LateWrite_ReadsTheNumberOnceToMatchBothKeys()
    {
        var deliver = await QueueAsync();
        await SupersedeAsync();
        deliver();
        var lookups = _f.Arca.CallCount(FakeArca.Query);

        (await RecoverAsync("key1")).Should().BeOfType<IssueResult.Authorized>();

        _f.Arca.CallCount(FakeArca.Query).Should().Be(lookups + 1);
    }

    [Fact]
    public async Task LateWrite_TheVoucherStaysWithTheSuccessorWhenItHasTheSuccessorsData()
    {
        await QueueAsync();
        AssertNumber(await IssueAsync("key2", _other), 77);
        var writes = _f.Arca.CallCount(FakeArca.Authorize);

        foreach (var outcome in new[] { await IssueAsync("key1"), await RecoverAsync("key1") })
        {
            var indeterminate = outcome.Should().BeOfType<IssueResult.Indeterminate>().Subject;
            indeterminate.Attempted.Number.Should().Be(77);
            indeterminate.Lookup.Should().Be(new IndeterminateLookup.Superseded("key2", Owner));
        }

        _f.Arca.CallCount(FakeArca.Authorize).Should().Be(writes);
    }

    [Fact]
    public async Task LateWrite_NeverGivesKey1TheCaeOfALaterKeyWithTheSameData()
    {
        await QueueAsync();
        // key2 toma el 77 y ARCA lo rechaza: el 77 vuelve a estar libre.
        _f.Arca.OnceReject(10015);
        (await IssueAsync("key2", _other)).Should().BeOfType<IssueResult.Rejected>();
        // key3 manda los mismos datos que key1 y ARCA lo autoriza en el 77.
        AssertNumber(await IssueAsync("key3"), 77);
        var writes = _f.Arca.CallCount(FakeArca.Authorize);

        foreach (var outcome in new[] { await IssueAsync("key1"), await RecoverAsync("key1") })
        {
            var conflict = outcome.Should().BeOfType<IssueResult.Conflict>().Subject;
            conflict.Attempted.Number.Should().Be(77);
            conflict.Found.Number.Should().Be(77);
        }

        _f.Arca.CallCount(FakeArca.Authorize).Should().Be(writes);
    }

    [Fact]
    public async Task LateWrite_TheVoucherIsComparedWithEveryKeyThatTookTheNumber()
    {
        await QueueAsync();
        await SupersedeAsync();
        AssertNumber(await IssueAsync("key3"), 77);

        (await RecoverAsync("key1")).Should().BeOfType<IssueResult.Indeterminate>().Which.Lookup.Should().Be(new IndeterminateLookup.Superseded("key2", Owner));
    }

    [Fact]
    public async Task LateWrite_TheVoucherStaysWithTheSuccessorWhenItsReservationIsGone()
    {
        var deliver = await QueueAsync();
        await SupersedeAsync();
        deliver();
        // No hay con qué comparar: el comprobante no se puede mostrar como solo de key1.
        await Store.DeleteAsync(IssueFixture.AttemptKey("key2"), Ct);

        (await RecoverAsync("key1")).Should().BeOfType<IssueResult.Indeterminate>().Which.Lookup.Should().Be(new IndeterminateLookup.Superseded("key2", Owner));
    }

    [Theory]
    [InlineData(16, true)]
    [InlineData(15, false)]
    public async Task LateWrite_ASuccessionOfSixteenHopsCountsAsDisputed(int lastSuperseded, bool disputed)
    {
        await StrandAsync("key0");
        // Una venta sin clave toma el 77 con otros datos: lo que hay ahí es de un extraño para key0.
        await _f.Client.IssueAsync(_other, cancellationToken: Ct);
        // key0 -> key1 -> ... : cada clave desplazó a la anterior. El recorrido lee key1..key16 y una cadena que no termina antes se considera disputada.
        for (var i = 0; i <= lastSuperseded; i++)
        {
            await Store.SetAsync(IssueFixture.SettledKey($"key{i}"), SupersededJson(77, $"key{i + 1}"), Ct);
        }

        var recovered = await RecoverAsync("key0");

        if (disputed)
        {
            recovered.Should().BeOfType<IssueResult.Conflict>().Which.Found.Number.Should().Be(77);
        }
        else
        {
            recovered.Should().BeOfType<IssueResult.Indeterminate>().Which.Lookup.Should().Be(new IndeterminateLookup.Superseded("key1", Owner));
        }
    }

    private static string SupersededJson(long number, string by) =>
        StoreRecords.Serialize(new SettledRecord { V = StoreRecords.CurrentVersion, Kind = SettledKind.Superseded, Number = number, By = by, ByTaxId = Owner, SettledAt = DateTimeOffset.UnixEpoch });

    // ---- a 10016 whose consultation fails ----

    [Fact]
    public async Task Rejection10016_KeepsAClaimsRejectionWhenItsConsultationFails()
    {
        _f.Arca.Once(FakeArca.Authorize, body =>
        {
            // Un escritor ajeno toma el 77 justo antes que la escritura de key1.
            _f.Arca.Commit(body);
            _f.Arca.OnceFail(FakeArca.Query);
            return Task.FromResult<HttpResponseMessage?>(FakeArca.Reject(10016));
        });

        (await IssueAsync("key1")).Should().BeOfType<IssueResult.Rejected>().Which.Attempted.Number.Should().Be(77);
    }

    [Fact]
    public async Task Rejection10016_AnAbortedConsultationOfAResendIsAnsweredAsAborted()
    {
        await StrandLandedAsync("key1");
        using var cts = new CancellationTokenSource();
        // El reintento ve vacío el 77, reenvía, recibe 10016 y lo abortan mientras consulta de nuevo.
        _f.Arca.Once(FakeArca.Query, FakeArca.Absent());
        _f.Arca.Once(FakeArca.Query, _ =>
        {
            cts.Cancel();
            throw new HttpRequestException("aborted");
        });

        var outcome = await IssueWithTokenAsync("key1", cts.Token);

        outcome.Should().BeOfType<IssueResult.Indeterminate>().Which.Lookup.Should().BeOfType<IndeterminateLookup.Aborted>();
        (await AttemptAsync("key1"))!.RejectedAt.Should().BeNull();
        AssertNumber(await IssueAsync("key1"), 77);
    }

    // ---- recover holds the sequence ----

    [Fact]
    public async Task Recover_HoldsTheSequenceSoTheNextKeyCannotTakeTheNumberMeanwhile()
    {
        await StrandAsync("key1");
        var gate = new TaskCompletionSource();
        _f.Arca.Once(FakeArca.Query, async _ =>
        {
            await gate.Task;
            return null;
        });
        var lookups = _f.Arca.CallCount(FakeArca.Query);
        var recovering = RecoverAsync("key1");
        await WaitForAsync(() => _f.Arca.CallCount(FakeArca.Query) > lookups);
        // key2 encontraría libre el 77, se lo tomaría a key1 y lo escribiría mientras tanto.
        var taking = IssueAsync("key2");
        await Settle(taking);

        gate.SetResult();

        (await recovering).Should().BeOfType<IssueResult.Indeterminate>().Which.Lookup.Should().BeOfType<IndeterminateLookup.NotFound>();
        var second = await taking;
        AssertNumber(second, 77);
        second.Should().BeOfType<IssueResult.Authorized>().Which.Voucher.Cae.Should().Be(FakeArca.Cae);
        (await RecoverAsync("key1")).Should().NotBeOfType<IssueResult.Authorized>();
    }

    // ---- settling what ARCA answered ----

    [Fact]
    public async Task Settle_KeepsTheClaimOpenAfterARejectionThatFollowsAnUnansweredSend()
    {
        await StrandAsync("key1");
        // El reintento es rechazado por sus méritos, pero el primer envío todavía podría aterrizar.
        _f.Arca.OnceReject(10015);
        (await IssueAsync("key1")).Should().BeOfType<IssueResult.Rejected>();

        // La clave siguiente consulta a key1 antes de tomar el 77.
        AssertNumber(await IssueAsync("key2"), 77);

        foreach (var outcome in new[] { await IssueAsync("key1"), await RecoverAsync("key1") })
        {
            outcome.Should().NotBeOfType<IssueResult.Authorized>();
        }
    }

    [Fact]
    public async Task Settle_RecoverRecordsTheConflictItFindsForARejectedKey()
    {
        _f.Arca.OnceReject(10015);
        await IssueAsync("key1");
        // Una venta sin clave toma el 77.
        await _f.Client.IssueAsync(IssueFixture.Request(), cancellationToken: Ct);

        (await RecoverAsync("key1")).Should().BeOfType<IssueResult.Conflict>();

        (await SettledAsync("key1")).Should().NotBeNull();
    }

    [Fact]
    public async Task Settle_AResendsRejectionIsMarkedEvenWhenItsConsultationFails()
    {
        _f.Arca.OnceReject(10015);
        (await IssueAsync("key1")).Should().BeOfType<IssueResult.Rejected>();
        // El reenvío encuentra libre el 77, recibe 10016 y no puede consultarlo.
        _f.Arca.Once(FakeArca.Query, FakeArca.Absent());
        _f.Arca.OnceReject(10016);
        _f.Arca.OnceFail(FakeArca.Query);

        (await IssueAsync("key1")).Should().BeOfType<IssueResult.Rejected>();

        (await AttemptAsync("key1"))!.RejectedAt.Should().NotBeNull();
        // Una venta sin clave con los mismos datos toma el 77: es de un extraño.
        await _f.Client.IssueAsync(IssueFixture.Request(), cancellationToken: Ct);
        (await IssueAsync("key1")).Should().BeOfType<IssueResult.Conflict>().Which.Found.Number.Should().Be(77);
    }
}
