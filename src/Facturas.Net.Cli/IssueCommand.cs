using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace Facturas.Net.Cli;

/// <summary>Flags de <c>issue</c>: los de <c>check</c> más la condición del emisor.</summary>
/// <param name="Shared">Los flags que comparte con <c>check</c>.</param>
/// <param name="Issuer">Condición del emisor (<c>monotributo</c>, <c>responsable_inscripto</c>, <c>exento</c>, <c>no_alcanzado</c>).</param>
internal sealed record IssueFlags(CheckFlags Shared, string? Issuer = null);

/// <summary>Los nombres con que la CLI llama a las condiciones del emisor.</summary>
internal static class IssuerNames
{
    public const string Monotributo = "monotributo";
    public const string RegisteredTaxpayer = "responsable_inscripto";
    public const string Exempt = "exento";
    public const string NotSubjectToVat = "no_alcanzado";

    /// <summary>Los cuatro, en el orden en que se muestran.</summary>
    public static IReadOnlyList<string> All { get; } = [Monotributo, RegisteredTaxpayer, Exempt, NotSubjectToVat];

    /// <summary>La condición que nombra el texto, o <c>null</c> si no nombra ninguna.</summary>
    public static IssuerCondition? Parse(string value) => value switch
    {
        Monotributo => IssuerCondition.Monotributo,
        RegisteredTaxpayer => IssuerCondition.RegisteredTaxpayer,
        Exempt => IssuerCondition.Exempt,
        NotSubjectToVat => IssuerCondition.NotSubjectToVat,
        _ => null,
    };
}

/// <summary>Una factura de ARS 1 en homologación, solo a pedido. Se niega a correr en cualquier otro entorno.</summary>
internal static class IssueCommand
{
    /// <summary>Un peso, en centavos. El smoke test nunca emite más que esto.</summary>
    private const long SmokeTestMinorUnits = 100;
    private const int SalesPointDigits = 5;
    private const int VoucherNumberDigits = 8;
    private const char ThousandsSeparator = '.';
    private const char DecimalSeparator = ',';
    private const int GroupSize = 3;
    private const int CentsDigits = 2;
    private const string Indent = "  ";
    private const string Body = "      ";

    /// <summary>Corre <c>issue</c> y devuelve el código de salida.</summary>
    public static async Task<int> RunAsync(CliIo io, IssueFlags flags, CliWriter writer, bool json, CancellationToken cancellationToken)
    {
        var checkFlags = flags.Shared;

        // Se niega antes que nada cuando ya se sabe que el entorno es el equivocado. Si nada lo dice, corren las capas, que nombran el problema
        // real, y la guardia de abajo vuelve a correr con lo que hallaron.
        var environment = CheckCommand.ResolveCheckEnvironment(io, checkFlags);
        if (environment is not null && CredentialFiles.ToEnvironment(environment) != ArcaEnvironment.Test)
        {
            return await RefuseAsync(io, cancellationToken);
        }

        // Con --json lo que se pregunta sale por stderr: stdout es un solo objeto JSON.
        var parameters = await ResolveInputAsync(json ? io with { Stdout = io.Stderr } : io, flags, cancellationToken);
        if (parameters is not { } input)
        {
            return CliExit.Usage;
        }

        var (report, client) = await CheckCommand.RunLayersAsync(io, checkFlags, cancellationToken);
        if (!report.Ok || client is null)
        {
            if (json)
            {
                writer.Json(report.ToJson());
            }
            else
            {
                CheckCommand.WriteReport(writer, report);
            }

            return CliExit.Failed;
        }

        if (report.Environment != ArcaEnvironment.Test)
        {
            return await RefuseAsync(io, cancellationToken);
        }

        var request = BuildSmokeTestRequest(input.Issuer, input.SalesPoint);

        // Las capas pasaron, así que ARCA contestó hace un momento; todavía puede fallar en el próximo número o en la autorización.
        // Eso es un diagnóstico como cualquier otro, no una traza, y con --json sigue siendo un solo objeto.
        IssueResult result;
        try
        {
            result = await client.IssueAsync(request, cancellationToken: cancellationToken);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            return WriteIssueError(writer, report, error, json);
        }

        if (json)
        {
            writer.Json(ResultToJson(result));
            return result is IssueResult.Authorized ? CliExit.Ok : CliExit.Failed;
        }

        return WriteResult(writer, result, request);
    }

    /// <summary>ARS 1: un ítem con IVA para la clase B, un importe liso para la clase C.</summary>
    public static IssueRequest BuildSmokeTestRequest(IssuerCondition issuer, int salesPoint) => new()
    {
        Issuer = issuer,
        SalesPoint = salesPoint,
        To = Receiver.FinalConsumer(),
        Items = [issuer == IssuerCondition.RegisteredTaxpayer ? LineItem.GrossWithVat(SmokeTestMinorUnits, VatRate.TwentyOne) : LineItem.Plain(SmokeTestMinorUnits)],
    };

    /// <summary>Centavos a la forma castellana: miles con <c>.</c>, decimales con <c>,</c>.</summary>
    public static string FormatMinorUnits(long minorUnits)
    {
        var digits = Math.Abs((decimal)minorUnits).ToString("0", CultureInfo.InvariantCulture).PadLeft(CentsDigits + 1, '0');
        var whole = digits[..^CentsDigits];
        var grouped = new StringBuilder();
        for (var i = 0; i < whole.Length; i++)
        {
            if (i > 0 && (whole.Length - i) % GroupSize == 0)
            {
                grouped.Append(ThousandsSeparator);
            }

            grouped.Append(whole[i]);
        }

        return $"{(minorUnits < 0 ? "-" : "")}{grouped}{DecimalSeparator}{digits[^CentsDigits..]}";
    }

    /// <summary>Imprime el resultado fiscal y devuelve el código de salida.</summary>
    public static int WriteResult(CliWriter writer, IssueResult result, IssueRequest request)
    {
        switch (result)
        {
            case IssueResult.Authorized authorized:
                writer.Ok(DescribeVoucher(authorized.Voucher));
                WriteIssueCall(writer, request);
                return CliExit.Ok;
            case IssueResult.Rejected rejected:
                writer.Fail($"Factura rechazada - {DescribeCoordinates(rejected.Attempted)}");
                foreach (var issue in rejected.Issues)
                {
                    writer.Note($"{issue.Code.ToString(CultureInfo.InvariantCulture)} {issue.Message}");
                }

                return CliExit.Failed;
            case IssueResult.Conflict conflict:
                writer.Fail($"conflicto en {DescribeCoordinates(conflict.Attempted)}");
                writer.Note(conflict.Reason);
                writer.Note("Hay otro comprobante en ese número; detené el flujo e investigá.");
                return CliExit.Failed;
            case IssueResult.Indeterminate indeterminate:
                writer.Fail($"indeterminado {DescribeCoordinates(indeterminate.Attempted)}");
                writer.Note($"{ReasonName(indeterminate.Attempt.Reason)}, consulta {LookupName(indeterminate.Lookup)}");
                // `issue` no usa clave ni almacén de idempotencia: repetir el comando puede emitir otro comprobante.
                writer.Note("No se sabe si ARCA emitió el comprobante. Conservá el número y la evidencia, y verificá en ARCA si ese comprobante existe antes de repetir: repetir el comando puede emitir un duplicado.");
                return CliExit.Failed;
            default:
                throw new ArgumentOutOfRangeException(nameof(result));
        }
    }

    private static async Task<int> RefuseAsync(CliIo io, CancellationToken cancellationToken)
    {
        await io.Stderr.WriteAsync($"issue solo emite en homologación. Cambiá {ArcaEnvironmentVariables.Environment}={CredentialFiles.Name(ArcaEnvironment.Test)}.\n".AsMemory(), cancellationToken);
        return CliExit.Failed;
    }

    /// <summary>El mismo mensaje seguro y el mismo código que imprimen las capas de <c>check</c>, en las dos formas.</summary>
    private static int WriteIssueError(CliWriter writer, CliCheckReport report, Exception error, bool json)
    {
        var (diagnosis, code) = Diagnoses.DescribeUnknownError(error);
        if (json)
        {
            var node = new JsonObject { ["ok"] = false };
            if (report.Environment is { } environment)
            {
                node["environment"] = CredentialFiles.Name(environment);
            }

            if (report.TaxId is not null)
            {
                node["taxId"] = report.TaxId;
            }

            var failure = new JsonObject();
            if (code is not null)
            {
                failure["code"] = code;
            }

            failure["message"] = diagnosis;
            node["error"] = failure;
            writer.Json(node);
            return CliExit.Failed;
        }

        writer.Fail("emisión");
        writer.Note(diagnosis);
        writer.Note("No sabemos si ARCA llegó a autorizar; consultá el punto de venta antes de repetir.");
        return CliExit.Failed;
    }

    private static async Task<(IssuerCondition Issuer, int SalesPoint)?> ResolveInputAsync(CliIo io, IssueFlags flags, CancellationToken cancellationToken)
    {
        var interactive = Prompt.IsInteractive(io);
        var salesPoint = await ResolveSalesPointAsync(io, flags, interactive, cancellationToken);
        if (salesPoint is null)
        {
            await io.Stderr.WriteAsync("Falta el punto de venta. Pasá --sales-point 3.\n".AsMemory(), cancellationToken);
            return null;
        }

        var issuer = await ResolveIssuerAsync(io, flags, interactive, cancellationToken);
        if (issuer is null)
        {
            await io.Stderr.WriteAsync($"Falta la condición del emisor. Pasá --issuer {string.Join('|', IssuerNames.All)}.\n".AsMemory(), cancellationToken);
            return null;
        }

        return (issuer.Value, salesPoint.Value);
    }

    private static async Task<int?> ResolveSalesPointAsync(CliIo io, IssueFlags flags, bool interactive, CancellationToken cancellationToken)
    {
        if (flags.Shared.SalesPoint is { } given)
        {
            return given;
        }

        // Se lee como --sales-point: un error de tipeo es un error de tipeo también en el prompt.
        return interactive ? SalesPoint.Parse(await Prompt.AskAsync(io, "Punto de venta: ", cancellationToken)) : null;
    }

    private static async Task<IssuerCondition?> ResolveIssuerAsync(CliIo io, IssueFlags flags, bool interactive, CancellationToken cancellationToken)
    {
        var fromFlag = flags.Issuer?.Trim();
        if (!string.IsNullOrEmpty(fromFlag))
        {
            return IssuerNames.Parse(fromFlag);
        }

        return interactive
            ? IssuerNames.Parse(await Prompt.AskAsync(io, $"Emisor [{string.Join('/', IssuerNames.All)}]: ", cancellationToken))
            : null;
    }

    private static string DescribeVoucher(IssuedVoucher voucher) => string.Join(
        "   ",
        $"Factura {voucher.VoucherClass} emitida - {DescribeCoordinates(voucher.Coordinates)}",
        $"CAE {voucher.Cae}",
        $"Vto. CAE {voucher.CaeExpiry.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}",
        $"ARS {FormatMinorUnits(voucher.Amounts.SentTotal)}");

    private static string DescribeCoordinates(VoucherCoordinates coordinates) =>
        $"{coordinates.SalesPoint.ToString(CultureInfo.InvariantCulture).PadLeft(SalesPointDigits, '0')}-{coordinates.Number.ToString(CultureInfo.InvariantCulture).PadLeft(VoucherNumberDigits, '0')}";

    /// <summary>Imprime la llamada exacta, para que el smoke test sirva además de primer snippet.</summary>
    private static void WriteIssueCall(CliWriter writer, IssueRequest request)
    {
        writer.Blank();
        writer.Line("Esta es la llamada que hizo el CLI. Pegala en tu aplicación:");
        writer.Blank();
        writer.Line($"{Indent}var factura = await arca.{nameof(ArcaClient.IssueAsync)}(new {nameof(IssueRequest)}");
        writer.Line($"{Indent}{{");
        writer.Line($"{Body}{nameof(IssueRequest.Issuer)} = {nameof(IssuerCondition)}.{request.Issuer},");
        writer.Line($"{Body}{nameof(IssueRequest.SalesPoint)} = {request.SalesPoint.ToString(CultureInfo.InvariantCulture)},");
        writer.Line($"{Body}{nameof(IssueRequest.To)} = {nameof(Receiver)}.{nameof(Receiver.FinalConsumer)}(),");
        writer.Line($"{Body}{nameof(IssueRequest.Items)} = [{string.Join(", ", request.Items!.Select(FormatItem))}],");
        writer.Line($"{Indent}}});");
    }

    private static string FormatItem(LineItem item) => item.Vat is { } vat
        ? $"{nameof(LineItem)}.{nameof(LineItem.GrossWithVat)}({item.Amount.ToString(CultureInfo.InvariantCulture)}, {nameof(VatRate)}.{vat})"
        : $"{nameof(LineItem)}.{nameof(LineItem.Plain)}({item.Amount.ToString(CultureInfo.InvariantCulture)})";

    private static string ReasonName(IndeterminateReason reason) => reason switch
    {
        IndeterminateReason.AuthenticationRejected => "authentication_rejected",
        IndeterminateReason.TransportError => "transport_error",
        IndeterminateReason.SoapFault => "soap_fault",
        IndeterminateReason.InvalidResponse => "invalid_response",
        IndeterminateReason.IncompleteResponse => "incomplete_response",
        IndeterminateReason.ContradictoryResponse => "contradictory_response",
        IndeterminateReason.UnexpectedError => "unexpected_error",
        _ => throw new ArgumentOutOfRangeException(nameof(reason)),
    };

    private static string LookupName(IndeterminateLookup lookup) => lookup switch
    {
        IndeterminateLookup.NotFound => "not_found",
        IndeterminateLookup.Incomplete => "incomplete",
        IndeterminateLookup.Failed => "failed",
        IndeterminateLookup.Aborted => "aborted",
        IndeterminateLookup.Blocked => "blocked",
        IndeterminateLookup.Superseded => "superseded",
        _ => throw new ArgumentOutOfRangeException(nameof(lookup)),
    };

    private static JsonObject CoordinatesToJson(VoucherCoordinates coordinates) => new()
    {
        ["salesPoint"] = coordinates.SalesPoint,
        ["voucherType"] = (int)coordinates.VoucherType,
        ["number"] = coordinates.Number,
    };

    /// <summary>El resultado como JSON, sin reflexión: lo que sirve para decidir (nunca una credencial ni la respuesta cruda).</summary>
    private static JsonObject ResultToJson(IssueResult result)
    {
        switch (result)
        {
            case IssueResult.Authorized authorized:
                var voucher = authorized.Voucher;
                var node = CoordinatesToJson(voucher.Coordinates);
                node["voucherClass"] = voucher.VoucherClass.ToString();
                node["date"] = voucher.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                node["cae"] = voucher.Cae;
                node["caeExpiry"] = voucher.CaeExpiry.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                node["amounts"] = new JsonObject
                {
                    ["computedTotal"] = voucher.Amounts.ComputedTotal,
                    ["sentTotal"] = voucher.Amounts.SentTotal,
                    ["vatAdjustment"] = voucher.Amounts.VatAdjustment,
                };
                return new JsonObject { ["kind"] = "authorized", ["recoveredByMatch"] = authorized.RecoveredByMatch, ["voucher"] = node };
            case IssueResult.Rejected rejected:
                return new JsonObject
                {
                    ["kind"] = "rejected",
                    ["attempted"] = CoordinatesToJson(rejected.Attempted),
                    ["issues"] = new JsonArray([.. rejected.Issues.Select(issue => (JsonNode)new JsonObject { ["code"] = issue.Code, ["message"] = issue.Message })]),
                };
            case IssueResult.Conflict conflict:
                return new JsonObject { ["kind"] = "conflict", ["attempted"] = CoordinatesToJson(conflict.Attempted), ["reason"] = conflict.Reason };
            case IssueResult.Indeterminate indeterminate:
                return new JsonObject
                {
                    ["kind"] = "indeterminate",
                    ["attempted"] = CoordinatesToJson(indeterminate.Attempted),
                    ["reason"] = ReasonName(indeterminate.Attempt.Reason),
                    ["lookup"] = LookupName(indeterminate.Lookup),
                };
            default:
                throw new ArgumentOutOfRangeException(nameof(result));
        }
    }
}
