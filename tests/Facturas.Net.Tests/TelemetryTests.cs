using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Xml.Linq;
using AwesomeAssertions;
using Facturas.Net.Internal;
using Facturas.Net.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace Facturas.Net.Tests;

/// <summary>Fija las trazas y métricas que emite el SDK. Otras clases de test también emiten, así que se busca un elemento que coincida, no un conteo exacto.</summary>
public sealed class TelemetryTests : IDisposable
{
    private const string Soap12 = "http://www.w3.org/2003/05/soap-envelope";
    private readonly List<Activity> _activities = [];
    private readonly List<(string Name, double Value, Dictionary<string, object?> Tags)> _measurements = [];
    private readonly object _gate = new();
    private readonly ActivityListener _activityListener;
    private readonly MeterListener _meterListener;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public TelemetryTests()
    {
        _activityListener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == ArcaTelemetry.SourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity =>
            {
                lock (_gate)
                {
                    _activities.Add(activity);
                }
            },
        };
        ActivitySource.AddActivityListener(_activityListener);

        _meterListener = new MeterListener
        {
            InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Meter.Name == ArcaTelemetry.SourceName)
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            },
        };
        _meterListener.SetMeasurementEventCallback<double>((i, v, t, _) => Record(i.Name, v, t));
        _meterListener.SetMeasurementEventCallback<long>((i, v, t, _) => Record(i.Name, v, t));
        _meterListener.Start();
    }

    public void Dispose()
    {
        _activityListener.Dispose();
        _meterListener.Dispose();
    }

    [Fact]
    public async Task SoapCall_Succeeds_EmitsSpanAndDuration()
    {
        var operation = "ProbeOk";
        await Post(Soap(new XElement(XName.Get("Ok", "urn:t"))), operation);

        var span = Spans().Single(a => Tag(a, "arca.operation") == operation);
        span.Kind.Should().Be(ActivityKind.Client);
        span.Status.Should().NotBe(ActivityStatusCode.Error);
        Tag(span, "arca.service").Should().NotBeNullOrEmpty();
        Tag(span, "server.address").Should().Be("wsfe.test");
        Measurements("arca.soap.duration").Should().Contain(m => (string?)m.Tags.GetValueOrDefault("arca.operation") == operation && !m.Tags.ContainsKey("error.type") && m.Value >= 0);
    }

    [Fact]
    public async Task SoapCall_Fault_MarksSpanAsError()
    {
        var operation = "ProbeFault";
        var fault = Soap(new XElement(XNamespace.Get(Soap12) + "Fault", new XElement("faultcode", "Server"), new XElement("faultstring", "boom")));

        var act = () => Post(fault, operation);

        await act.Should().ThrowAsync<ArcaSoapFaultException>();
        var span = Spans().Single(a => Tag(a, "arca.operation") == operation);
        span.Status.Should().Be(ActivityStatusCode.Error);
        Tag(span, "error.type").Should().Be(typeof(ArcaSoapFaultException).FullName);
        Measurements("arca.soap.duration").Should().Contain(m => (string?)m.Tags.GetValueOrDefault("arca.operation") == operation && (string?)m.Tags.GetValueOrDefault("error.type") == typeof(ArcaSoapFaultException).FullName);
    }

    [Fact]
    public async Task Issue_Authorized_EmitsSpanAndCounter()
    {
        using var f = new IssueFixture();

        (await f.Client.IssueAsync(IssueFixture.Request(), null, Ct)).Should().BeOfType<IssueResult.Authorized>();

        Spans().Should().Contain(a => a.OperationName == "ArcaClient Issue" && Tag(a, "arca.result") == "authorized");
        Measurements("arca.issue.results").Should().Contain(m => (string?)m.Tags.GetValueOrDefault("arca.operation") == "Issue" && (string?)m.Tags.GetValueOrDefault("arca.result") == "authorized");
        AssertNoSensitiveTags(IssueFixture.TaxId);
    }

    [Fact]
    public async Task Issue_Rejected_TagsRejected()
    {
        using var f = new IssueFixture();
        f.Arca.OnceReject(10016);

        (await f.Client.IssueAsync(IssueFixture.Request(), null, Ct)).Should().BeOfType<IssueResult.Rejected>();

        Spans().Should().Contain(a => a.OperationName == "ArcaClient Issue" && Tag(a, "arca.result") == "rejected");
        Measurements("arca.issue.results").Should().Contain(m => (string?)m.Tags.GetValueOrDefault("arca.operation") == "Issue" && (string?)m.Tags.GetValueOrDefault("arca.result") == "rejected");
    }

    private void AssertNoSensitiveTags(string secret)
    {
        foreach (var activity in Spans())
        {
            activity.TagObjects.Select(t => t.Value?.ToString()).Should().NotContain(v => v != null && v.Contains(secret, StringComparison.Ordinal));
        }

        foreach (var (_, _, tags) in Snapshot())
        {
            tags.Values.Select(v => v?.ToString()).Should().NotContain(v => v != null && v.Contains(secret, StringComparison.Ordinal));
        }
    }

    private static async Task Post(string response, string operationName)
    {
        using var factory = new FakeHttpClientFactory(FakeHttpHandler.Returning(response, 200, "application/soap+xml"));
        var transport = new SoapTransport(factory, TimeSpan.FromSeconds(5), NullLogger.Instance);
        await transport.PostAsync(new Uri("https://wsfe.test/service"), ArcaService.Wsfe, new XElement(XName.Get("Probe", "urn:t")), Ct, operationName);
    }

    private static string Soap(XElement body) =>
        new XElement(XNamespace.Get(Soap12) + "Envelope", new XElement(XNamespace.Get(Soap12) + "Body", body)).ToString(SaveOptions.DisableFormatting);

    private List<Activity> Spans()
    {
        lock (_gate)
        {
            return [.. _activities];
        }
    }

    private static string? Tag(Activity activity, string key) => activity.GetTagItem(key)?.ToString();

    private void Record(string name, double value, ReadOnlySpan<KeyValuePair<string, object?>> tags)
    {
        var copy = new Dictionary<string, object?>();
        foreach (var tag in tags)
        {
            copy[tag.Key] = tag.Value;
        }

        lock (_gate)
        {
            _measurements.Add((name, value, copy));
        }
    }

    private List<(string Name, double Value, Dictionary<string, object?> Tags)> Snapshot()
    {
        lock (_gate)
        {
            return [.. _measurements];
        }
    }

    private List<(string Name, double Value, Dictionary<string, object?> Tags)> Measurements(string name) => [.. Snapshot().Where(m => m.Name == name)];
}
