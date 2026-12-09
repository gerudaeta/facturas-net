using AwesomeAssertions;
using Microsoft.Extensions.Time.Testing;

namespace Facturas.Net.Tests.Idempotency;

public class InMemoryIdempotencyStoreTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ImplementsTheAtomicKeyValueContract()
    {
        var store = new InMemoryIdempotencyStore();

        (await store.GetAsync("a", Ct)).Should().BeNull();
        (await store.AddAsync("a", "first", Ct)).Should().BeTrue();
        (await store.AddAsync("a", "second", Ct)).Should().BeFalse();
        (await store.GetAsync("a", Ct)).Should().Be("first");
        await store.SetAsync("a", "third", Ct);
        (await store.GetAsync("a", Ct)).Should().Be("third");
        await store.DeleteAsync("a", Ct);
        (await store.GetAsync("a", Ct)).Should().BeNull();
        await store.DeleteAsync("a", Ct);
    }

    [Fact]
    public async Task AddAsync_ParallelCallsOnTheSameKey_ExactlyOneCreates()
    {
        var store = new InMemoryIdempotencyStore();

        var results = await Task.WhenAll(Enumerable.Range(0, 50).Select(_ => Task.Run(() => store.AddAsync("race", "value", Ct), Ct)));

        results.Count(created => created).Should().Be(1);
    }

    [Fact]
    public async Task Operations_HonorAnAlreadyCancelledToken()
    {
        var store = new InMemoryIdempotencyStore();
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await FluentActions.Awaiting(() => store.GetAsync("k", cts.Token)).Should().ThrowAsync<OperationCanceledException>();
        await FluentActions.Awaiting(() => store.AddAsync("k", "v", cts.Token)).Should().ThrowAsync<OperationCanceledException>();
        (await store.GetAsync("k", Ct)).Should().BeNull();
    }

    [Fact]
    public async Task WithLockAsync_LetsOneHolderAtATimeRunAndReleasesOnFailure()
    {
        var store = new InMemoryIdempotencyStore();
        var running = 0;
        var maxConcurrent = 0;

        async Task<string> Hold(CancellationToken _)
        {
            maxConcurrent = Math.Max(maxConcurrent, Interlocked.Increment(ref running));
            await Task.Delay(20, Ct);
            Interlocked.Decrement(ref running);
            return "done";
        }

        var held = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => store.WithLockAsync("sequence", Hold, Ct)));

        held.Should().AllBe("done");
        maxConcurrent.Should().Be(1);
        await FluentActions
            .Awaiting(() => store.WithLockAsync<int>("sequence", _ => throw new InvalidOperationException("fail"), Ct))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("fail");
        (await store.WithLockAsync("sequence", _ => Task.FromResult(3), Ct)).Should().Be(3);
    }

    [Fact]
    public async Task WithLockAsync_DifferentKeysDoNotBlockEachOther()
    {
        var store = new InMemoryIdempotencyStore();
        var gate = new TaskCompletionSource();
        var holding = store.WithLockAsync("one", async _ => { await gate.Task; return 1; }, Ct);

        var other = await store.WithLockAsync("two", _ => Task.FromResult(2), Ct);

        other.Should().Be(2);
        gate.SetResult();
        (await holding).Should().Be(1);
    }

    [Fact]
    public async Task WithLockAsync_PassesTheCallerTokenToTheAction()
    {
        var store = new InMemoryIdempotencyStore();
        using var cts = new CancellationTokenSource();

        var seen = await store.WithLockAsync("k", token => Task.FromResult(token), cts.Token);

        seen.Should().Be(cts.Token);
    }

    [Fact]
    public async Task WithLockAsync_CancelledWhileWaiting_ThrowsOperationCanceledAndLeavesTheLockUsable()
    {
        var store = new InMemoryIdempotencyStore();
        var gate = new TaskCompletionSource();
        var entered = new TaskCompletionSource();
        var holding = store.WithLockAsync("sequence", async _ =>
        {
            entered.SetResult();
            await gate.Task;
            return "held";
        }, Ct);
        await entered.Task;
        using var cts = new CancellationTokenSource();
        var skipped = false;
        var waiting = store.WithLockAsync("sequence", _ => { skipped = true; return Task.FromResult("skipped"); }, cts.Token);
        var behind = store.WithLockAsync("sequence", _ => Task.FromResult("next"), Ct);

        await cts.CancelAsync();

        await FluentActions.Awaiting(() => waiting).Should().ThrowAsync<OperationCanceledException>();
        skipped.Should().BeFalse();
        gate.SetResult();
        (await holding).Should().Be("held");
        (await behind).Should().Be("next");
        await FluentActions
            .Awaiting(() => store.WithLockAsync("sequence", _ => Task.FromResult("skipped"), cts.Token))
            .Should().ThrowAsync<OperationCanceledException>();
        skipped.Should().BeFalse();
    }

    [Fact]
    public async Task WithLockAsync_WhenTheLastWaiterCancels_TheLockStaysHeld()
    {
        var store = new InMemoryIdempotencyStore();
        var gate = new TaskCompletionSource();
        var entered = new TaskCompletionSource();
        var holding = store.WithLockAsync("sequence", async _ => { entered.SetResult(); await gate.Task; return 0; }, Ct);
        await entered.Task;
        using var cts = new CancellationTokenSource();
        var waiting = store.WithLockAsync("sequence", _ => Task.FromResult(0), cts.Token);
        await cts.CancelAsync();
        await FluentActions.Awaiting(() => waiting).Should().ThrowAsync<OperationCanceledException>();
        var released = false;
        bool? ranWhileHeld = null;
        var next = store.WithLockAsync("sequence", _ => { ranWhileHeld = !released; return Task.FromResult(0); }, Ct);

        await Task.Delay(50, Ct);
        released = true;
        gate.SetResult();
        await holding;
        await next;

        ranWhileHeld.Should().BeFalse();
    }

    [Fact]
    public async Task WithLockAsync_StillHeldPastTheTimeout_ThrowsLockTimeoutWithoutRunningTheActionNorNamingTheKey()
    {
        var clock = new FakeTimeProvider();
        var store = new InMemoryIdempotencyStore(clock);
        const string key = "arca:v1:lock:sequence:production:20123456786:1:11";
        var gate = new TaskCompletionSource();
        var entered = new TaskCompletionSource();
        var holding = store.WithLockAsync(key, async _ => { entered.SetResult(); await gate.Task; return 0; }, Ct);
        await entered.Task;
        var ran = false;
        var waiting = store.WithLockAsync(key, _ => { ran = true; return Task.FromResult(0); }, Ct);

        clock.Advance(InMemoryIdempotencyStore.LockTimeout + TimeSpan.FromSeconds(1));

        var failure = (await FluentActions.Awaiting(() => waiting).Should().ThrowAsync<ArcaLockTimeoutException>()).Which;
        failure.Reason.Should().Be(ArcaLockTimeoutReason.Held);
        failure.Code.Should().Be("ARCA_LOCK_TIMEOUT");
        failure.Message.Should().Be("ARCA store lock stayed held; no work was attempted.").And.NotContain("20123456786");
        ran.Should().BeFalse();
        gate.SetResult();
        await holding;
    }

    [Fact]
    public void LockTimeout_IsTwoMinutes() => InMemoryIdempotencyStore.LockTimeout.Should().Be(TimeSpan.FromSeconds(120));
}
