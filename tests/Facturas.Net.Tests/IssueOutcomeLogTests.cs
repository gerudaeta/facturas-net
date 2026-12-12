using AwesomeAssertions;
using Facturas.Net.Tests.Support;
using Microsoft.Extensions.Logging;

namespace Facturas.Net.Tests;

/// <summary>Fija el log que deja <see cref="ArcaClient"/> por cada resultado fiscal: nivel, EventId y coordenadas, nunca el CUIT.</summary>
public sealed class IssueOutcomeLogTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Issue_Authorized_LogsInformation70WithTheVoucher()
    {
        var log = new ListLogger();
        using var f = new IssueFixture(loggerFactory: new SingleLoggerFactory(log));

        (await f.Client.IssueAsync(IssueFixture.Request(), null, Ct)).Should().BeOfType<IssueResult.Authorized>();

        AssertSingle(log, 70, LogLevel.Information, "Issue", "77");
    }

    [Fact]
    public async Task Issue_Rejected_LogsWarning71WithTheCodesAndNoMessage()
    {
        var log = new ListLogger();
        using var f = new IssueFixture(loggerFactory: new SingleLoggerFactory(log));
        f.Arca.OnceReject(10016);

        var rejected = (await f.Client.IssueAsync(IssueFixture.Request(), null, Ct)).Should().BeOfType<IssueResult.Rejected>().Subject;

        var message = AssertSingle(log, 71, LogLevel.Warning, "Issue", "77");
        message.Should().Contain("10016");
        rejected.Issues.Select(i => i.Message).Should().NotContain(m => message.Contains(m, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Issue_Indeterminate_LogsWarning72WithTheReasonAndRecoverHint()
    {
        var log = new ListLogger();
        using var f = new IssueFixture(loggerFactory: new SingleLoggerFactory(log));
        f.Arca.OnceTimeout(FakeArca.Authorize);

        (await f.Client.IssueAsync(IssueFixture.Request(), new IssueOptions { IdempotencyKey = "sale" }, Ct)).Should().BeOfType<IssueResult.Indeterminate>();

        var message = AssertSingle(log, 72, LogLevel.Warning, "Issue", "77");
        message.Should().Contain("TransportError").And.Contain("RecoverAsync").And.NotContain("RecoverExportAsync");
    }

    [Fact]
    public async Task Issue_Conflict_LogsError73WithTheReason()
    {
        var log = new ListLogger();
        using var f = new IssueFixture(loggerFactory: new SingleLoggerFactory(log));
        (await f.Client.IssueAsync(IssueFixture.Request(), new IssueOptions { IdempotencyKey = "sale-1" }, Ct)).Should().BeOfType<IssueResult.Authorized>();
        f.Arca.OnceStaleLast(76);

        var conflict = (await f.Client.IssueAsync(IssueFixture.Request(), new IssueOptions { IdempotencyKey = "sale-2" }, Ct)).Should().BeOfType<IssueResult.Conflict>().Subject;

        log.EventIds.Should().Equal(new EventId(70), new EventId(73));
        log.Entries[1].Level.Should().Be(LogLevel.Error);
        log.Entries[1].Message.Should().Contain(conflict.Reason).And.Contain("77").And.NotContain(IssueFixture.TaxId);
    }

    [Fact]
    public async Task IssueExport_Authorized_LogsInformation70()
    {
        var log = new ListLogger();
        using var f = new WsfexFixture(loggerFactory: new SingleLoggerFactory(log));

        (await f.Client.IssueAsync(WsfexFixture.Services(), null, Ct)).Should().BeOfType<ExportIssueResult.Authorized>();

        AssertSingle(log, 70, LogLevel.Information, "Issue", "1").Should().NotContain(WsfexFixture.TaxId);
    }

    private static string AssertSingle(ListLogger log, int eventId, LogLevel level, string operation, string number)
    {
        log.EventIds.Select(e => e.Id).Should().Equal(eventId);
        var (actual, message) = log.Entries.Single();
        actual.Should().Be(level);
        message.Should().Contain(operation).And.Contain(number).And.NotContain(IssueFixture.TaxId);
        return message;
    }

    /// <summary>Entrega el logger dado solo para la categoría de <see cref="ArcaClient"/>; el resto no registra nada.</summary>
    private sealed class SingleLoggerFactory(ListLogger logger) : ILoggerFactory
    {
        public ILogger CreateLogger(string categoryName) =>
            categoryName == typeof(ArcaClient).FullName ? logger : Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;

        public void AddProvider(ILoggerProvider provider)
        {
        }

        public void Dispose()
        {
        }
    }
}
