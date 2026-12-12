using System.Security.Cryptography;
using System.Text;
using AwesomeAssertions;
using Facturas.Net.Tests.Support;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Facturas.Net.Tests.Wsaa;

public class WsaaClientTests
{
    private static readonly Lazy<TestCertificate> _sharedCertificate = new(() => new TestCertificate());
    private static readonly DateTimeOffset _start = new(2026, 3, 4, 12, 0, 0, TimeSpan.Zero);

    private sealed class Harness
    {
        public Harness(HttpMessageHandler handler, ITokenCache? cache = null, ListLogger? logger = null)
        {
            Time = new FakeTimeProvider(_start);
            Cache = cache ?? new InMemoryTokenCache();
            Logger = logger ?? new ListLogger();
            Options = new ArcaOptions
            {
                TaxId = "20111111112",
                Environment = ArcaEnvironment.Test,
                CertificatePem = _sharedCertificate.Value.CertificatePem,
                PrivateKeyPem = _sharedCertificate.Value.PrivateKeyPem,
            };
            Client = new WsaaClient(new FakeHttpClientFactory(handler), Options, Cache, Time, new LoggerAdapter(Logger));
        }

        public FakeTimeProvider Time { get; }

        public ITokenCache Cache { get; }

        public ListLogger Logger { get; }

        public ArcaOptions Options { get; }

        public WsaaClient Client { get; }

        public string CacheKey(string serviceId) =>
            $"test:{serviceId}:{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Options.CertificatePem)))}";
    }

    private sealed class LoggerAdapter(ListLogger inner) : ILogger<WsaaClient>
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            inner.Log(logLevel, eventId, state, exception, formatter);
    }

    private sealed class DictionaryCache(params WsaaTicket?[] reads) : ITokenCache
    {
        private readonly Queue<WsaaTicket?> _reads = new(reads);

        public ValueTask<WsaaTicket?> GetAsync(string key, CancellationToken cancellationToken) =>
            new(_reads.Count > 0 ? _reads.Dequeue() : null);

        public ValueTask SetAsync(string key, WsaaTicket ticket, CancellationToken cancellationToken) => ValueTask.CompletedTask;
    }

    private static string LoginResponse(string token = "token", string sign = "sign", string expiresAt = "2099-01-01T00:00:00Z") =>
        Fixtures.Read("Wsaa/login-cms.response.xml")
            .Replace("<token>token</token>", $"<token>{token}</token>")
            .Replace("<sign>sign</sign>", $"<sign>{sign}</sign>")
            .Replace("2099-01-01T00:00:00Z", expiresAt);

    private static WsaaTicket Ticket(string token, DateTimeOffset expiresAt) => new(token, "sign", expiresAt);

    [Fact]
    public async Task GetTicketAsync_FirstCall_LogsInAndCaches()
    {
        var handler = FakeHttpHandler.Returning(LoginResponse());
        var harness = new Harness(handler);

        var first = await harness.Client.GetTicketAsync(ArcaService.Wsfe, cancellationToken: TestContext.Current.CancellationToken);
        var second = await harness.Client.GetTicketAsync(ArcaService.Wsfe, cancellationToken: TestContext.Current.CancellationToken);

        first.Should().Be(new WsaaTicket("token", "sign", DateTimeOffset.Parse("2099-01-01T00:00:00Z")));
        second.Should().Be(first);
        var request = handler.Requests.Should().ContainSingle().Subject;
        request.Uri.Should().Be(ArcaEndpoints.GetUrl(ArcaService.Wsaa, ArcaEnvironment.Test));
        request.Body.Should().Contain("<loginCms ").And.Contain("<in0>");
        (await harness.Cache.GetAsync(harness.CacheKey("wsfe"), TestContext.Current.CancellationToken)).Should().Be(first);
    }

    private sealed class FailingSetCache : ITokenCache
    {
        public ValueTask<WsaaTicket?> GetAsync(string key, CancellationToken cancellationToken) => new((WsaaTicket?)null);

        public ValueTask SetAsync(string key, WsaaTicket ticket, CancellationToken cancellationToken) =>
            throw new IOException("disk full");
    }

    [Fact]
    public async Task GetTicketAsync_CacheWriteFails_ReportsConfigurationErrorButKeepsTheTicketInProcess()
    {
        var ct = TestContext.Current.CancellationToken;
        var handler = FakeHttpHandler.Returning(LoginResponse(token: "secret-token", sign: "secret-sign"));
        var harness = new Harness(handler, new FailingSetCache());

        var first = () => harness.Client.GetTicketAsync(ArcaService.Wsfe, cancellationToken: ct);
        var error = (await first.Should().ThrowAsync<ArcaConfigurationException>()).Which;
        var second = await harness.Client.GetTicketAsync(ArcaService.Wsfe, cancellationToken: ct);

        error.InnerException.Should().BeOfType<IOException>();
        error.Message.Should().NotContain("secret-token").And.NotContain("secret-sign");
        second.Token.Should().Be("secret-token");
        handler.Requests.Should().ContainSingle();
    }

    [Fact]
    public async Task GetTicketAsync_WsaaService_Throws()
    {
        var harness = new Harness(FakeHttpHandler.Returning(LoginResponse()));

        var act = () => harness.Client.GetTicketAsync(ArcaService.Wsaa, cancellationToken: TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Constructor_InvalidOptions_Throws()
    {
        var act = () => new WsaaClient(new FakeHttpClientFactory(), new ArcaOptions(), new InMemoryTokenCache(), TimeProvider.System, NullLogger<WsaaClient>.Instance);

        act.Should().Throw<ArcaConfigurationException>();
    }

    [Fact]
    public async Task GetTicketAsync_ConcurrentCalls_ShareOneLoginAndReuseCache()
    {
        var handler = new GatedHttpHandler();
        var harness = new Harness(handler);

        var first = harness.Client.GetTicketAsync(ArcaService.Wsfe, cancellationToken: TestContext.Current.CancellationToken);
        var second = harness.Client.GetTicketAsync(ArcaService.Wsfe, cancellationToken: TestContext.Current.CancellationToken);
        (await handler.NextRequestAsync()).Respond(LoginResponse());

        var results = await Task.WhenAll(first, second);
        var third = await harness.Client.GetTicketAsync(ArcaService.Wsfe, cancellationToken: TestContext.Current.CancellationToken);

        results[1].Should().Be(results[0]);
        third.Should().Be(results[0]);
        handler.RequestCount.Should().Be(1);
    }

    [Fact]
    public async Task GetTicketAsync_ForcedRefreshesQueueBehindOrdinaryAndShareOneLogin()
    {
        var handler = new GatedHttpHandler();
        var harness = new Harness(handler);
        var ct = TestContext.Current.CancellationToken;

        var ordinary = harness.Client.GetTicketAsync(ArcaService.Wsfe, cancellationToken: ct);
        var ordinaryFollower = harness.Client.GetTicketAsync(ArcaService.Wsfe, cancellationToken: ct);
        var forced1 = harness.Client.GetTicketAsync(ArcaService.Wsfe, forceRefresh: true, cancellationToken: ct);
        var forced2 = harness.Client.GetTicketAsync(ArcaService.Wsfe, forceRefresh: true, cancellationToken: ct);
        (await handler.NextRequestAsync()).Respond(LoginResponse(token: "ordinary-token"));

        (await Task.WhenAll(ordinary, ordinaryFollower)).Select(t => t.Token).Should().Equal("ordinary-token", "ordinary-token");
        var forcedRequest = await handler.NextRequestAsync();
        var ordinaryDuringForced = harness.Client.GetTicketAsync(ArcaService.Wsfe, cancellationToken: ct);
        forcedRequest.Respond(LoginResponse(token: "forced-token"));

        (await Task.WhenAll(forced1, forced2, ordinaryDuringForced)).Select(t => t.Token)
            .Should().Equal("forced-token", "forced-token", "forced-token");
        handler.RequestCount.Should().Be(2);
    }

    [Fact]
    public async Task GetTicketAsync_OrdinaryAndForcedCallersJoinActiveForcedLogin()
    {
        var handler = new GatedHttpHandler();
        var harness = new Harness(handler);
        var ct = TestContext.Current.CancellationToken;

        var leader = harness.Client.GetTicketAsync(ArcaService.Wsmtxca, forceRefresh: true, cancellationToken: ct);
        var ordinaryFollower = harness.Client.GetTicketAsync(ArcaService.Wsmtxca, cancellationToken: ct);
        var forcedFollower = harness.Client.GetTicketAsync(ArcaService.Wsmtxca, forceRefresh: true, cancellationToken: ct);
        (await handler.NextRequestAsync()).Respond(LoginResponse(token: "forced-token"));

        (await Task.WhenAll(leader, ordinaryFollower, forcedFollower)).Select(t => t.Token)
            .Should().Equal("forced-token", "forced-token", "forced-token");
        handler.RequestCount.Should().Be(1);
    }

    [Fact]
    public async Task GetTicketAsync_QueuedForcedRefreshRunsOnceAfterOrdinaryFails()
    {
        var handler = new GatedHttpHandler();
        var harness = new Harness(handler);
        var ct = TestContext.Current.CancellationToken;

        var ordinary = harness.Client.GetTicketAsync(ArcaService.Wsfe, cancellationToken: ct);
        var forced1 = harness.Client.GetTicketAsync(ArcaService.Wsfe, forceRefresh: true, cancellationToken: ct);
        var forced2 = harness.Client.GetTicketAsync(ArcaService.Wsfe, forceRefresh: true, cancellationToken: ct);
        (await handler.NextRequestAsync()).Fail(new HttpRequestException("ordinary WSAA failure"));

        await ordinary.Invoking(t => t).Should().ThrowAsync<ArcaTransportException>();
        (await handler.NextRequestAsync()).Respond(LoginResponse(token: "recovered-token"));

        (await Task.WhenAll(forced1, forced2)).Select(t => t.Token).Should().Equal("recovered-token", "recovered-token");
        handler.RequestCount.Should().Be(2);
    }

    [Fact]
    public async Task GetTicketAsync_ForceRefreshBypassesCache_AndRestartNeedsNewLogin()
    {
        var handler = FakeHttpHandler.Returning(LoginResponse());
        var harness = new Harness(handler);
        var ct = TestContext.Current.CancellationToken;

        await harness.Client.GetTicketAsync(ArcaService.Wsfe, cancellationToken: ct);
        await harness.Client.GetTicketAsync(ArcaService.Wsfe, forceRefresh: true, cancellationToken: ct);
        handler.Requests.Should().HaveCount(2);

        var restarted = new Harness(handler);
        await restarted.Client.GetTicketAsync(ArcaService.Wsfe, cancellationToken: ct);
        handler.Requests.Should().HaveCount(3);
    }

    [Theory]
    [InlineData(-10, true)]
    [InlineData(60, true)]
    [InlineData(61, false)]
    public async Task GetTicketAsync_CachedTicketNearExpiry_TriggersLogin(int secondsToExpiry, bool expectLogin)
    {
        var handler = FakeHttpHandler.Returning(LoginResponse(token: "fresh"));
        var harness = new Harness(handler);
        var ct = TestContext.Current.CancellationToken;
        await harness.Cache.SetAsync(harness.CacheKey("wsfe"), Ticket("cached", _start.AddSeconds(secondsToExpiry)), ct);

        var ticket = await harness.Client.GetTicketAsync(ArcaService.Wsfe, cancellationToken: ct);

        ticket.Token.Should().Be(expectLogin ? "fresh" : "cached");
        handler.Requests.Count.Should().Be(expectLogin ? 1 : 0);
    }

    [Fact]
    public async Task GetTicketAsync_CallerCancellation_DoesNotCancelSharedLogin()
    {
        var handler = new GatedHttpHandler();
        var harness = new Harness(handler);
        var ct = TestContext.Current.CancellationToken;
        using var cts = new CancellationTokenSource();

        var cancelled = harness.Client.GetTicketAsync(ArcaService.Wsfe, cancellationToken: cts.Token);
        var other = harness.Client.GetTicketAsync(ArcaService.Wsfe, cancellationToken: ct);
        var pending = await handler.NextRequestAsync();
        await cts.CancelAsync();

        await cancelled.Invoking(t => t).Should().ThrowAsync<OperationCanceledException>();
        pending.CancellationToken.IsCancellationRequested.Should().BeFalse();
        pending.Respond(LoginResponse());
        (await other).Token.Should().Be("token");
        (await harness.Cache.GetAsync(harness.CacheKey("wsfe"), ct)).Should().NotBeNull();
    }

    [Fact]
    public async Task GetTicketAsync_Logs_NeverContainTokenOrSign()
    {
        var logger = new ListLogger();
        var harness = new Harness(FakeHttpHandler.Returning(LoginResponse(token: "tok-SECRET", sign: "sig-SECRET")), logger: logger);

        await harness.Client.GetTicketAsync(ArcaService.Wsfe, cancellationToken: TestContext.Current.CancellationToken);

        logger.Entries.Should().Contain(e => e.Level == LogLevel.Information && e.Message.Contains("WSAA login succeeded"));
        logger.Entries.Should().NotContain(e => e.Message.Contains("SECRET"));
    }

    [Fact]
    public async Task GetTicketAsync_AlreadyAuthenticated_RecoversUsableTicketFromCacheEvenWhenForced()
    {
        var handler = FakeHttpHandler.Returning(Fixtures.Read("Wsaa/login-cms-already-authenticated.response.xml"), status: 500);
        var harness = new Harness(handler);
        var ct = TestContext.Current.CancellationToken;
        var cached = Ticket("cached", _start.AddHours(1));
        await harness.Cache.SetAsync(harness.CacheKey("wsfe"), cached, ct);

        var ticket = await harness.Client.GetTicketAsync(ArcaService.Wsfe, forceRefresh: true, cancellationToken: ct);

        ticket.Should().Be(cached);
        harness.Logger.Entries.Should().Contain(e => e.Level == LogLevel.Warning && e.Message.Contains("Recovered WSAA coe.alreadyAuthenticated fault"));
    }

    [Fact]
    public async Task GetTicketAsync_AlreadyAuthenticated_RecoversTicketWrittenByAnotherProcessDuringLogin()
    {
        var handler = FakeHttpHandler.Returning(Fixtures.Read("Wsaa/login-cms-already-authenticated.response.xml"), status: 500);
        var other = Ticket("from-other-process", _start.AddHours(1));
        var harness = new Harness(handler, cache: new DictionaryCache(null, other));

        var ticket = await harness.Client.GetTicketAsync(ArcaService.Wsfe, cancellationToken: TestContext.Current.CancellationToken);

        ticket.Should().Be(other);
    }

    [Fact]
    public async Task GetTicketAsync_AlreadyAuthenticated_WithDefaultCacheAndNoTicket_ThrowsConfigurationError()
    {
        var handler = FakeHttpHandler.Returning(Fixtures.Read("Wsaa/login-cms-already-authenticated.response.xml"), status: 500);
        var harness = new Harness(handler);

        var act = () => harness.Client.GetTicketAsync(ArcaService.Wsfe, cancellationToken: TestContext.Current.CancellationToken);

        var error = (await act.Should().ThrowAsync<ArcaConfigurationException>()).Which;
        error.Message.Should().Be("WSAA login failed because another process likely owns a valid TA. Configure a durable ITokenCache for multi-process or serverless deployments.");
        error.InnerException.Should().BeOfType<ArcaSoapFaultException>();
    }

    [Fact]
    public async Task GetTicketAsync_AlreadyAuthenticated_WithCustomCacheAndNoTicket_RethrowsFault()
    {
        var handler = FakeHttpHandler.Returning(Fixtures.Read("Wsaa/login-cms-already-authenticated.response.xml"), status: 500);
        var harness = new Harness(handler, cache: new DictionaryCache());

        var act = () => harness.Client.GetTicketAsync(ArcaService.Wsfe, cancellationToken: TestContext.Current.CancellationToken);

        (await act.Should().ThrowAsync<ArcaSoapFaultException>()).Which.FaultCode.Should().Be("ns1:coe.alreadyAuthenticated");
        harness.Logger.Entries.Should().Contain(e => e.Level == LogLevel.Error && e.Message.Contains("WSAA SOAP fault response"));
    }

    [Fact]
    public async Task GetTicketAsync_OtherFault_IsLoggedAndRethrown()
    {
        var handler = FakeHttpHandler.Returning(Fixtures.Read("Wsaa/login-cms-fault-with-detail.response.xml"), status: 500);
        var harness = new Harness(handler);

        var act = () => harness.Client.GetTicketAsync(ArcaService.Wsfe, cancellationToken: TestContext.Current.CancellationToken);

        (await act.Should().ThrowAsync<ArcaSoapFaultException>()).Which.FaultCode.Should().Be("soap:Server");
        harness.Logger.Entries.Should().Contain(e => e.Level == LogLevel.Error && e.Message.Contains("WSAA SOAP fault response"));
        harness.Logger.Entries.Should().NotContain(e => e.Message.Contains("token-value") || e.Message.Contains("sign-value"));
    }
}
