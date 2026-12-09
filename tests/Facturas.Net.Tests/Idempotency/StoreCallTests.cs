using AwesomeAssertions;
using Facturas.Net.Internal;

namespace Facturas.Net.Tests.Idempotency;

public class StoreCallTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RunAsync_WrapsAnyStoreFailureAsConfigurationError()
    {
        var inner = new IOException("disk gone");

        var failure = (await FluentActions
            .Awaiting(() => StoreCall.RunAsync<string?>(() => throw inner))
            .Should().ThrowAsync<ArcaConfigurationException>()).Which;

        failure.Message.Should().Be("ARCA store operation failed.");
        failure.InnerException.Should().BeSameAs(inner);
        failure.Code.Should().Be("ARCA_CONFIGURATION_ERROR");
    }

    [Fact]
    public async Task RunAsync_WrapsAFaultedTask()
    {
        await FluentActions
            .Awaiting(() => StoreCall.RunAsync(async () => { await Task.Yield(); throw new InvalidOperationException("x"); }))
            .Should().ThrowAsync<ArcaConfigurationException>();
    }

    [Fact]
    public async Task RunAsync_ReturnsTheValueAndLetsCancellationThrough()
    {
        (await StoreCall.RunAsync(() => Task.FromResult<string?>("v"))).Should().Be("v");
        await FluentActions
            .Awaiting(() => StoreCall.RunAsync<string?>(() => throw new OperationCanceledException()))
            .Should().ThrowAsync<OperationCanceledException>();
        await FluentActions
            .Awaiting(() => StoreCall.RunAsync<string?>(() => throw new TaskCanceledException()))
            .Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task LockAsync_PropagatesTheActionFailureUnchanged()
    {
        var store = new InMemoryIdempotencyStore();
        var boom = new InvalidOperationException("action failed");

        var failure = await FluentActions
            .Awaiting(() => StoreCall.LockAsync<int>(store, "k", _ => throw boom, Ct))
            .Should().ThrowAsync<InvalidOperationException>();

        failure.Which.Should().BeSameAs(boom);
    }

    [Fact]
    public async Task LockAsync_WrapsAFailureToAcquireTheLock()
    {
        var failure = (await FluentActions
            .Awaiting(() => StoreCall.LockAsync(new BrokenLockStore(new TimeoutException("redis down")), "k", _ => Task.FromResult(1), Ct))
            .Should().ThrowAsync<ArcaConfigurationException>()).Which;

        failure.Message.Should().Be("ARCA store operation failed.");
        failure.InnerException.Should().BeOfType<TimeoutException>();
    }

    [Fact]
    public async Task LockAsync_LetsLockTimeoutAndCancellationFromTheStoreThrough()
    {
        await FluentActions
            .Awaiting(() => StoreCall.LockAsync(new BrokenLockStore(new ArcaLockTimeoutException("held")), "k", _ => Task.FromResult(1), Ct))
            .Should().ThrowAsync<ArcaLockTimeoutException>();
        await FluentActions
            .Awaiting(() => StoreCall.LockAsync(new BrokenLockStore(new OperationCanceledException()), "k", _ => Task.FromResult(1), Ct))
            .Should().ThrowAsync<OperationCanceledException>();
    }

    private sealed class BrokenLockStore(Exception failure) : IIdempotencyStore
    {
        public Task<string?> GetAsync(string key, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);

        public Task SetAsync(string key, string value, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<bool> AddAsync(string key, string value, CancellationToken cancellationToken = default) => Task.FromResult(true);

        public Task DeleteAsync(string key, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<T> WithLockAsync<T>(string key, Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken = default) =>
            throw failure;
    }
}
