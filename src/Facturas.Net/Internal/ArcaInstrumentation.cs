using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;

namespace Facturas.Net.Internal;

/// <summary>Fuente de trazas y medidores del SDK (ver <see cref="ArcaTelemetry"/>). Sin listeners no tiene costo apreciable.</summary>
internal static partial class ArcaInstrumentation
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
    /// Ejecuta una operación fiscal pública dentro de un span <c>"ArcaClient {método}"</c>, cuenta su resultado y lo deja en el log. El método se toma del llamador
    /// (sin el sufijo <c>Async</c>). Si la llamada lanza, marca el error y relanza.
    /// </summary>
    internal static async Task<T> TraceAsync<T>(ILogger logger, Func<Task<T>> call, [CallerMemberName] string member = "")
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
            LogOutcome(logger, operation, result);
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

    // Un log por resultado fiscal; nunca CUIT, CAE, importes ni los mensajes de ARCA (solo sus códigos).
    private static void LogOutcome(ILogger logger, string operation, object result)
    {
        switch (result)
        {
            case IssueResult.Authorized { Voucher.Coordinates: var c }:
                LogAuthorized(logger, operation, c.SalesPoint, c.VoucherType, c.Number);
                break;
            case ExportIssueResult.Authorized { Voucher.Coordinates: var c }:
                LogAuthorized(logger, operation, c.SalesPoint, c.VoucherType, c.Number);
                break;
            case IssueResult.Rejected { Attempted: var c } r:
                LogRejected(logger, operation, c.SalesPoint, c.VoucherType, c.Number, string.Join(',', r.Issues.Select(i => i.Code)));
                break;
            case ExportIssueResult.Rejected { Attempted: var c } r:
                LogRejected(logger, operation, c.SalesPoint, c.VoucherType, c.Number, string.Join(',', r.Issues.Select(i => i.Code)));
                break;
            case IssueResult.Indeterminate { Attempted: var c } r:
                LogIndeterminate(logger, operation, c.SalesPoint, c.VoucherType, c.Number, r.Attempt.Reason.ToString(), nameof(ArcaClient.RecoverAsync));
                break;
            case ExportIssueResult.Indeterminate { Attempted: var c } r:
                LogIndeterminate(logger, operation, c.SalesPoint, c.VoucherType, c.Number, (r.Attempt as WsfexAuthorizationOutcome.Indeterminate)?.Reason.ToString() ?? "Unknown", nameof(ArcaClient.RecoverExportAsync));
                break;
            case IssueResult.Conflict { Attempted: var c } r:
                LogConflict(logger, operation, c.SalesPoint, c.VoucherType, c.Number, r.Reason);
                break;
            case ExportIssueResult.Conflict { Attempted: var c } r:
                LogConflict(logger, operation, c.SalesPoint, c.VoucherType, c.Number, r.Reason);
                break;
        }
    }

    [LoggerMessage(EventId = 70, Level = LogLevel.Information, Message = "{Operation} authorized: salesPoint={SalesPoint} voucherType={VoucherType} number={Number}")]
    private static partial void LogAuthorized(ILogger logger, string operation, int salesPoint, VoucherType voucherType, long number);

    [LoggerMessage(EventId = 71, Level = LogLevel.Warning, Message = "{Operation} rejected by ARCA: salesPoint={SalesPoint} voucherType={VoucherType} number={Number} codes={Codes}")]
    private static partial void LogRejected(ILogger logger, string operation, int salesPoint, VoucherType voucherType, long number, string codes);

    [LoggerMessage(EventId = 72, Level = LogLevel.Warning, Message = "{Operation} indeterminate: salesPoint={SalesPoint} voucherType={VoucherType} number={Number} reason={Reason}; resolve it with {RecoverMethod}")]
    private static partial void LogIndeterminate(ILogger logger, string operation, int salesPoint, VoucherType voucherType, long number, string reason, string recoverMethod);

    [LoggerMessage(EventId = 73, Level = LogLevel.Error, Message = "{Operation} conflict: salesPoint={SalesPoint} voucherType={VoucherType} number={Number} reason={Reason}")]
    private static partial void LogConflict(ILogger logger, string operation, int salesPoint, VoucherType voucherType, long number, string reason);
}
