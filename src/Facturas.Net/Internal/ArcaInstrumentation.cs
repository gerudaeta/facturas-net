using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Runtime.CompilerServices;

namespace Facturas.Net.Internal;

/// <summary>Fuente de trazas y medidores del SDK (ver <see cref="ArcaTelemetry"/>). Sin listeners no tiene costo apreciable.</summary>
internal static class ArcaInstrumentation
{
    internal const string ServiceTag = "arca.service";
    internal const string OperationTag = "arca.operation";
    internal const string ResultTag = "arca.result";
    internal const string ErrorTypeTag = "error.type";
    internal const string ServerAddressTag = "server.address";

    private const string AsyncSuffix = "Async";
    private const string Authorized = "authorized";
    private const string Rejected = "rejected";
    private const string Indeterminate = "indeterminate";
    private const string Conflict = "conflict";

    private static readonly string? _version = typeof(ArcaInstrumentation).Assembly.GetName().Version?.ToString();
    private static readonly Meter _meter = new(ArcaTelemetry.SourceName, _version);

    internal static ActivitySource Source { get; } = new(ArcaTelemetry.SourceName, _version);

    internal static Histogram<double> SoapDuration { get; } = _meter.CreateHistogram<double>("arca.soap.duration", unit: "s", description: "Duración de cada llamada SOAP a ARCA.");

    internal static Counter<long> IssueResults { get; } = _meter.CreateCounter<long>("arca.issue.results", description: "Resultados de las operaciones fiscales de ArcaClient.");

    /// <summary>
    /// Ejecuta una operación fiscal pública dentro de un span <c>"ArcaClient {método}"</c> y cuenta su resultado. El método se toma del llamador
    /// (sin el sufijo <c>Async</c>). Si la llamada lanza, marca el error y relanza.
    /// </summary>
    internal static async Task<T> TraceAsync<T>(Func<Task<T>> call, [CallerMemberName] string member = "")
        where T : class
    {
        var operation = member.EndsWith(AsyncSuffix, StringComparison.Ordinal) ? member[..^AsyncSuffix.Length] : member;
        using var activity = Source.StartActivity($"ArcaClient {operation}");
        activity?.SetTag(OperationTag, operation);
        try
        {
            var result = await call().ConfigureAwait(false);
            var outcome = Outcome(result);
            activity?.SetTag(ResultTag, outcome);
            IssueResults.Add(1, new(OperationTag, operation), new(ResultTag, outcome));
            return result;
        }
        catch (Exception ex)
        {
            var type = Fail(activity, ex);
            IssueResults.Add(1, new(OperationTag, operation), new(ErrorTypeTag, type));
            throw;
        }
    }

    /// <summary>Marca el span como fallido y devuelve el nombre completo del tipo de la excepción.</summary>
    internal static string Fail(Activity? activity, Exception exception)
    {
        var type = exception.GetType().FullName ?? exception.GetType().Name;
        activity?.SetStatus(ActivityStatusCode.Error);
        activity?.SetTag(ErrorTypeTag, type);
        return type;
    }

    private static string Outcome(object result) => result switch
    {
        IssueResult.Authorized or ExportIssueResult.Authorized => Authorized,
        IssueResult.Rejected or ExportIssueResult.Rejected => Rejected,
        IssueResult.Indeterminate or ExportIssueResult.Indeterminate => Indeterminate,
        _ => Conflict,
    };
}
