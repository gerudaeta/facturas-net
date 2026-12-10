using AwesomeAssertions;
using Facturas.Net.Internal;
using Facturas.Net.Tests.Support;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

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
            .Awaiting(() => StoreCall.LockAsync<int>(store, "k", _ => throw boom, NullLogger.Instance, Ct))
            .Should().ThrowAsync<InvalidOperationException>();

        failure.Which.Should().BeSameAs(boom);
    }

    [Fact]
    public async Task LockAsync_WrapsAFailureToAcquireTheLock()
    {
        var failure = (await FluentActions
            .Awaiting(() => StoreCall.LockAsync(new BrokenLockStore(new TimeoutException("redis down")), "k", _ => Task.FromResult(1), NullLogger.Instance, Ct))
            .Should().ThrowAsync<ArcaConfigurationException>()).Which;

        failure.Message.Should().Be("ARCA store operation failed.");
        failure.InnerException.Should().BeOfType<TimeoutException>();
    }

    [Fact]
    public async Task LockAsync_LetsLockTimeoutAndCancellationFromTheStoreThrough()
    {
        await FluentActions
            .Awaiting(() => StoreCall.LockAsync(new BrokenLockStore(new ArcaLockTimeoutException("held")), "k", _ => Task.FromResult(1), NullLogger.Instance, Ct))
            .Should().ThrowAsync<ArcaLockTimeoutException>();
        await FluentActions
            .Awaiting(() => StoreCall.LockAsync(new BrokenLockStore(new OperationCanceledException()), "k", _ => Task.FromResult(1), NullLogger.Instance, Ct))
            .Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task LockAsync_ActionCompletedAndReleaseFails_ReturnsTheResultAndLogsTheFailure()
    {
        var logger = new ListLogger();
        var store = new ReleaseFailsStore(new IOException("release failed"));

        var result = await StoreCall.LockAsync(store, "k", _ => Task.FromResult(42), logger, Ct);

        result.Should().Be(42);
        logger.Entries.Should().ContainSingle().Which.Level.Should().Be(LogLevel.Warning);
    }

    [Fact]
    public async Task LockAsync_ActionFailsAndReleaseFails_PropagatesTheActionFailure()
    {
        var boom = new InvalidOperationException("action failed");
        var store = new ReleaseFailsStore(new IOException("release failed"));

        var failure = await FluentActions
            .Awaiting(() => StoreCall.LockAsync<int>(store, "k", _ => throw boom, NullLogger.Instance, Ct))
            .Should().ThrowAsync<InvalidOperationException>();

        failure.Which.Should().BeSameAs(boom);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LockAsync_ActionCompletedAndReleaseIsCancelledOrTimesOut_ReturnsTheResult(bool lockTimeout)
    {
        var store = new ReleaseFailsStore(lockTimeout ? new ArcaLockTimeoutException("release") : new OperationCanceledException());

        var result = await StoreCall.LockAsync(store, "k", _ => Task.FromResult(7), NullLogger.Instance, Ct);

        result.Should().Be(7);
    }

    [Fact]
    public async Task LockAsync_CancelledBeforeTheActionCompleted_StillPropagates()
    {
        var store = new ReleaseFailsStore(new OperationCanceledException(), runAction: false);

        await FluentActions
            .Awaiting(() => StoreCall.LockAsync(store, "k", _ => Task.FromResult(1), NullLogger.Instance, Ct))
            .Should().ThrowAsync<OperationCanceledException>();
    }

    private sealed class ReleaseFailsStore(Exception failure, bool runAction = true) : IIdempotencyStore
    {
        public Task<string?> GetAsync(string key, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);

        public Task SetAsync(string key, string value, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<bool> AddAsync(string key, string value, CancellationToken cancellationToken = default) => Task.FromResult(true);

        public Task DeleteAsync(string key, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public async Task<T> WithLockAsync<T>(string key, Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken = default)
        {
            if (runAction)
            {
                await action(cancellationToken);
            }

            throw failure;
        }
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
