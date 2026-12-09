using System.Globalization;
using System.Text.Json.Nodes;

namespace Facturas.Net.Cli;

/// <summary>Flags de <c>check</c> (y la base de los de <c>issue</c>).</summary>
/// <param name="Cert">Archivo del certificado PEM.</param>
/// <param name="Key">Archivo de la clave privada PEM.</param>
/// <param name="TaxId">CUIT, en lugar de <c>ARCA_TAX_ID</c>.</param>
/// <param name="Env">Entorno, en lugar de <c>ARCA_ENVIRONMENT</c>.</param>
/// <param name="Dir">Dónde buscar los archivos.</param>
/// <param name="SalesPoint">Punto de venta a verificar, ya validado.</param>
/// <param name="NoCache">No reusa ni guarda el ticket de WSAA.</param>
internal sealed record CheckFlags(
    string? Cert = null,
    string? Key = null,
    string? TaxId = null,
    string? Env = null,
    string? Dir = null,
    int? SalesPoint = null,
    bool NoCache = false);

/// <summary>Las cinco capas, en el orden en que ARCA las rompe.</summary>
internal enum CliLayerName
{
    Config,
    Certificate,
    Wsaa,
    Wsfe,
    SalesPoints,
}

/// <summary>El resultado de una capa. Lo que no aplica queda <c>null</c> y no se imprime.</summary>
internal sealed record CliLayerReport(CliLayerName Name, bool Ok)
{
    public string? Detail { get; init; }

    public string? ExpiresAt { get; init; }

    public string? Code { get; init; }

    public ArcaAuthenticationReason? Reason { get; init; }

    public string? Diagnosis { get; init; }

    public string? Fix { get; init; }

    public string? Warning { get; init; }
}

/// <summary>Un punto de venta tal como lo informa ARCA.</summary>
/// <param name="Number">Número.</param>
/// <param name="Blocked">Si está bloqueado.</param>
/// <param name="System">Sistema de emisión, si lo informa.</param>
internal sealed record CliSalesPointReport(int Number, bool Blocked, string? System);

/// <summary>El resultado completo de <c>check</c>. Las capas que no se alcanzaron no están (no son <c>false</c>).</summary>
internal sealed class CliCheckReport
{
    public bool Ok { get; set; }

    public ArcaEnvironment? Environment { get; init; }

    public string? TaxId { get; init; }

    public List<CliLayerReport> Layers { get; init; } = [];

    public List<CliSalesPointReport>? SalesPoints { get; set; }

    /// <summary>El reporte como JSON, en el orden en que se lee.</summary>
    public JsonObject ToJson()
    {
        var root = new JsonObject { ["ok"] = Ok };
        if (Environment is { } environment)
        {
            root["environment"] = CredentialFiles.Name(environment);
        }

        if (TaxId is not null)
        {
            root["taxId"] = TaxId;
        }

        root["layers"] = new JsonArray([.. Layers.Select(LayerToJson)]);
        if (SalesPoints is not null)
        {
            root["salesPoints"] = new JsonArray([.. SalesPoints.Select(PointToJson)]);
        }

        return root;
    }

    private static JsonNode LayerToJson(CliLayerReport layer)
    {
        var node = new JsonObject { ["name"] = CheckCommand.JsonName(layer.Name), ["ok"] = layer.Ok };
        Set(node, "detail", layer.Detail);
        Set(node, "expiresAt", layer.ExpiresAt);
        Set(node, "code", layer.Code);
        Set(node, "reason", layer.Reason is { } reason ? CheckCommand.ReasonName(reason) : null);
        Set(node, "diagnosis", layer.Diagnosis);
        Set(node, "fix", layer.Fix);
        Set(node, "warning", layer.Warning);
        return node;
    }

    private static JsonNode PointToJson(CliSalesPointReport point)
    {
        var node = new JsonObject { ["number"] = point.Number, ["blocked"] = point.Blocked };
        Set(node, "system", point.System);
        return node;
    }

    private static void Set(JsonObject node, string name, string? value)
    {
        if (value is not null)
        {
            node[name] = value;
        }
    }
}

/// <summary>El reporte y el cliente que armaron las capas que pasaron, para que <c>issue</c> lo reuse.</summary>
/// <param name="Report">El reporte.</param>
/// <param name="Client">El cliente, si las capas llegaron a armarlo.</param>
internal sealed record CheckResult(CliCheckReport Report, ArcaClient? Client);

/// <summary>Prueba cada capa en orden y nombra la que falla. No escribe nunca en ARCA.</summary>
internal static class CheckCommand
{
    private const int ExpiryWarningDays = 30;
    private const string EmptyInTestWarning = "en homologación ARCA suele no informarlos; probá igual con issue";
    private const string ServerOk = "OK";
    private const string CertFlag = "--cert";
    private const string KeyFlag = "--key";
    private const string TaxIdFlag = "--cuit";
    private const string EnvFlag = "--env";
    private const string AppServerName = "appServer";
    private const string DbServerName = "dbServer";
    private const string AuthServerName = "authServer";
    private const string TicketReused = "ticket vigente";
    private const string TicketObtained = "ticket obtenido";

    /// <summary>El nombre de la capa en el JSON.</summary>
    public static string JsonName(CliLayerName name) => name switch
    {
        CliLayerName.Config => "config",
        CliLayerName.Certificate => "certificate",
        CliLayerName.Wsaa => "wsaa",
        CliLayerName.Wsfe => "wsfe",
        CliLayerName.SalesPoints => "salesPoints",
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };

    /// <summary>El motivo de un rechazo de autenticación como lo escribe el JSON.</summary>
    public static string ReasonName(ArcaAuthenticationReason reason) => reason switch
    {
        ArcaAuthenticationReason.InvalidToken => "invalid_token",
        ArcaAuthenticationReason.MissingRelationship => "missing_relationship",
        ArcaAuthenticationReason.UnauthorizedComputer => "unauthorized_computer",
        ArcaAuthenticationReason.AuthenticationRejected => "authentication_rejected",
        _ => throw new ArgumentOutOfRangeException(nameof(reason)),
    };

    /// <summary>Corre <c>check</c>, lo imprime y devuelve el código de salida.</summary>
    public static async Task<int> RunAsync(CliIo io, CheckFlags flags, CliWriter writer, bool json, CancellationToken cancellationToken)
    {
        var report = (await RunLayersAsync(io, flags, cancellationToken)).Report;
        if (json)
        {
            writer.Json(report.ToJson());
        }
        else
        {
            WriteReport(writer, report);
        }

        return report.Ok ? CliExit.Ok : CliExit.Failed;
    }

    /// <summary>Corre las capas en orden y se detiene en la primera que falla.</summary>
    public static async Task<CheckResult> RunLayersAsync(CliIo io, CheckFlags flags, CancellationToken cancellationToken)
    {
        var (configLayer, config) = ResolveConfigLayer(io, flags);
        if (!configLayer.Ok || config is null)
        {
            return new CheckResult(new CliCheckReport { Layers = [configLayer] }, null);
        }

        var environment = config.Environment!.Value;
        var report = new CliCheckReport { Environment = environment, TaxId = config.TaxId, Layers = [configLayer] };

        var certificate = CheckCertificate(config, io.Time.GetUtcNow());
        report.Layers.Add(certificate);
        if (!certificate.Ok)
        {
            return new CheckResult(report, null);
        }

        // Una sola caché para las dos capas: WSFE reusa el ticket que obtuvo WSAA (un segundo login chocaría como coe.alreadyAuthenticated).
        var sealedCache = flags.NoCache ? null : new SealedTokenCache(io.CacheDir, config.PrivateKeyPem, io.Time);
        ITokenCache cache = (ITokenCache?)sealedCache ?? new InMemoryTokenCache();
        var wsaa = await CheckWsaaAsync(io, config, cache, sealedCache, forceRefresh: flags.NoCache, cancellationToken);
        report.Layers.Add(wsaa);
        if (!wsaa.Ok)
        {
            return new CheckResult(report, null);
        }

        var client = io.CreateClient(config, cache);
        var (wsfe, salesPoints) = await CheckWsfeAsync(client, cancellationToken);
        report.Layers.Add(wsfe);
        if (!wsfe.Ok)
        {
            return new CheckResult(report, client);
        }

        report.SalesPoints = [.. salesPoints.Select(point => new CliSalesPointReport(point.Number, point.Blocked, point.EmissionType))];
        var layer = CheckSalesPoints(report.SalesPoints, environment, flags.SalesPoint);
        report.Layers.Add(layer);
        report.Ok = layer.Ok;
        return new CheckResult(report, client);
    }

    /// <summary>Imprime el reporte como lo haría una shell: una línea por hecho.</summary>
    public static void WriteReport(CliWriter writer, CliCheckReport report)
    {
        foreach (var layer in report.Layers)
        {
            var label = Label(layer.Name);
            if (layer.Ok)
            {
                writer.Ok(label, layer.Detail);
            }
            else
            {
                writer.Fail(label);
                if (layer.Diagnosis is not null)
                {
                    writer.Note(layer.Diagnosis);
                }

                if (layer.Fix is not null)
                {
                    writer.Note(layer.Fix);
                }
            }

            if (layer.Name == CliLayerName.SalesPoints)
            {
                foreach (var point in report.SalesPoints ?? [])
                {
                    writer.Note(DescribeSalesPoint(point));
                }
            }

            if (layer.Warning is not null)
            {
                writer.Warn(label, layer.Warning);
            }
        }
    }

    /// <summary>
    /// El entorno que usaría <c>check</c>, hallado sin tocar ARCA: el flag, la variable o el nombre del par que hay en el directorio.
    /// <c>issue</c> lo pregunta primero porque se niega a escribir en cualquier lado que no sea homologación. <c>null</c> es que nada lo dijo todavía:
    /// las capas nombrarán lo que esté mal.
    /// </summary>
    public static string? ResolveCheckEnvironment(CliIo io, CheckFlags flags)
    {
        if (ChosenEnvironment(io, flags) is { } chosen)
        {
            return chosen;
        }

        try
        {
            var (_, _, discovery) = ResolveCredentials(io, flags, null);
            return discovery is CredentialDiscovery.Found found ? CredentialFiles.Name(found.Credentials.Environment) : null;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            return null;
        }
    }

    private static string Label(CliLayerName name) => name switch
    {
        CliLayerName.Config => "configuración",
        CliLayerName.Certificate => "certificado y clave",
        CliLayerName.Wsaa => "WSAA",
        CliLayerName.Wsfe => "WSFE",
        CliLayerName.SalesPoints => "puntos de venta",
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };

    private static string? ChosenEnvironment(CliIo io, CheckFlags flags)
    {
        var fromFlag = flags.Env?.Trim().ToLowerInvariant();
        if (!string.IsNullOrEmpty(fromFlag))
        {
            return fromFlag;
        }

        var fromVariable = Variable(io, ArcaEnvironmentVariables.Environment);
        return string.IsNullOrEmpty(fromVariable) ? null : fromVariable;
    }

    private static string? Variable(CliIo io, string name) => io.Env.GetValueOrDefault(name)?.Trim();

    private static (string? CertificatePem, string? PrivateKeyPem, CredentialDiscovery Discovery) ResolveCredentials(CliIo io, CheckFlags flags, ArcaEnvironment? environment)
    {
        var certificatePem = ReadPem(io, flags.Cert, io.Env.GetValueOrDefault(ArcaEnvironmentVariables.CertificatePem));
        var privateKeyPem = ReadPem(io, flags.Key, io.Env.GetValueOrDefault(ArcaEnvironmentVariables.PrivateKeyPem));
        CredentialDiscovery discovery = certificatePem is not null && privateKeyPem is not null
            ? new CredentialDiscovery.None()
            : CredentialFiles.Discover(CredentialFiles.ResolveDirectory(io, flags.Dir), environment, certificatePem, privateKeyPem);
        return (certificatePem, privateKeyPem, discovery);
    }

    private static string? ReadPem(CliIo io, string? file, string? fromEnvironment)
    {
        if (string.IsNullOrEmpty(file))
        {
            var trimmed = fromEnvironment?.Trim();
            return string.IsNullOrEmpty(trimmed) ? null : trimmed;
        }

        var text = File.ReadAllText(Path.GetFullPath(file, io.Cwd)).Trim();
        return text.Length == 0 ? null : text;
    }

    private static (CliLayerReport Layer, ArcaOptions? Config) ResolveConfigLayer(CliIo io, CheckFlags flags)
    {
        var chosen = ChosenEnvironment(io, flags);
        string? certificatePem;
        string? privateKeyPem;
        CredentialDiscovery discovery;
        try
        {
            (certificatePem, privateKeyPem, discovery) = ResolveCredentials(io, flags, chosen is null ? null : CredentialFiles.ToEnvironment(chosen));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            var (diagnosis, code) = Diagnoses.DescribeUnknownError(error);
            return (Failed(CliLayerName.Config, new CliDiagnosis(diagnosis), code), null);
        }

        if (DescribeDiscoveryFailure(discovery) is { } failure)
        {
            return (Failed(CliLayerName.Config, failure), null);
        }

        var found = (discovery as CredentialDiscovery.Found)?.Credentials;
        var certificate = certificatePem ?? found?.CertificatePem;
        var privateKey = privateKeyPem ?? found?.PrivateKeyPem;

        var taxId = ResolveTaxId(io, flags, certificate);
        if (taxId.Layer is not null)
        {
            return (taxId.Layer, null);
        }

        if (chosen is null && found is null)
        {
            return (Failed(CliLayerName.Config, Diagnoses.Diagnose(CliDiagnosisKey.ConfigEnvironment)), null);
        }

        if (certificate is null || privateKey is null)
        {
            return (Failed(CliLayerName.Config, Diagnoses.Diagnose(CliDiagnosisKey.ConfigPem)), null);
        }

        var environment = chosen is null ? found!.Environment : CredentialFiles.ToEnvironment(chosen);
        if (environment is null)
        {
            return (Failed(CliLayerName.Config, Diagnoses.Diagnose(CliDiagnosisKey.ConfigEnvironment)), null);
        }

        var config = new ArcaOptions { TaxId = taxId.TaxId!, CertificatePem = certificate, PrivateKeyPem = privateKey, Environment = environment };
        try
        {
            // El CUIT, el entorno y la presencia de los PEM ya están resueltos acá: lo que Validate todavía rechaza es un PEM que no es PEM o una clave cifrada.
            config.Validate();
        }
        catch (ArcaConfigurationException)
        {
            return (Failed(CliLayerName.Config, Diagnoses.Diagnose(CliDiagnosisKey.CertInvalid)), null);
        }

        var detail = string.Join(
            ", ",
            new[]
            {
                DescribeCredentialSource(flags, found, certificatePem),
                taxId.Source,
                DescribeEnvironmentSource(io, flags, environment.Value),
            }.Where(part => part is not null));
        return (new CliLayerReport(CliLayerName.Config, Ok: true) { Detail = detail }, config);
    }

    /// <summary>El CUIT, en orden: el flag, la variable y por último el <c>serialNumber</c> que ARCA escribió en el certificado.</summary>
    private static (string? TaxId, string? Source, CliLayerReport? Layer) ResolveTaxId(CliIo io, CheckFlags flags, string? certificatePem)
    {
        var fromFlag = flags.TaxId?.Trim();
        var given = !string.IsNullOrEmpty(fromFlag) ? fromFlag : Variable(io, ArcaEnvironmentVariables.TaxId);
        if (!string.IsNullOrEmpty(given))
        {
            if (TaxIdRules.DescribeProblem(given) is { } problem)
            {
                return (null, null, Failed(CliLayerName.Config, new CliDiagnosis(problem, TaxIdRules.Fix)));
            }

            return (TaxIdRules.Normalize(given), !string.IsNullOrEmpty(fromFlag) ? TaxIdFlag : ArcaEnvironmentVariables.TaxId, null);
        }

        if (certificatePem is null)
        {
            return (null, null, Failed(CliLayerName.Config, Diagnoses.Diagnose(CliDiagnosisKey.ConfigTaxId)));
        }

        var fromCertificate = ReadCertificateTaxId(certificatePem);
        return fromCertificate is null
            ? (null, null, Failed(CliLayerName.Config, Diagnoses.Diagnose(CliDiagnosisKey.ConfigTaxIdUnknown)))
            : (fromCertificate, $"CUIT {fromCertificate} del certificado", null);
    }

    /// <summary>El CUIT del certificado, o nada si el PEM ni siquiera se lee (la capa 2 le da su propia fila).</summary>
    private static string? ReadCertificateTaxId(string certificatePem)
    {
        try
        {
            return ArcaCsr.ReadCertificateFacts(certificatePem).TaxId;
        }
        catch (Exception error) when (error is System.Security.Cryptography.CryptographicException or ArgumentException)
        {
            return null;
        }
    }

    private static CliDiagnosis? DescribeDiscoveryFailure(CredentialDiscovery discovery) => discovery switch
    {
        CredentialDiscovery.Ambiguous ambiguous => Diagnoses.Diagnose(
            CliDiagnosisKey.ConfigFilesAmbiguous,
            new DiagnosisValues { Files = string.Join(" y ", ambiguous.Files) }),
        CredentialDiscovery.Incomplete incomplete => Diagnoses.Diagnose(
            incomplete.MissingKind == MissingHalf.Certificate ? CliDiagnosisKey.ConfigFilesMissingCertificate : CliDiagnosisKey.ConfigFilesMissingKey,
            new DiagnosisValues { File = incomplete.Present, MissingFile = incomplete.Missing }),
        _ => null,
    };

    /// <summary>Solo vale nombrar un archivo: los PEM del entorno son lo habitual y no se dicen.</summary>
    private static string? DescribeCredentialSource(CheckFlags flags, DiscoveredCredentials? found, string? suppliedCertificate)
    {
        var named = new List<string>();
        if (!string.IsNullOrWhiteSpace(flags.Cert))
        {
            named.Add(CertFlag);
        }

        if (!string.IsNullOrWhiteSpace(flags.Key))
        {
            named.Add(KeyFlag);
        }

        if (found is not null)
        {
            named.Add($"{(suppliedCertificate is not null ? found.KeyFile : found.CertificateFile)} en este directorio");
        }

        return named.Count == 0 ? null : string.Join(" y ", named);
    }

    /// <summary>El nombre del archivo ya dice el entorno, así que no se agrega nada.</summary>
    private static string? DescribeEnvironmentSource(CliIo io, CheckFlags flags, ArcaEnvironment environment)
    {
        if (!string.IsNullOrWhiteSpace(flags.Env))
        {
            return $"{EnvFlag}={CredentialFiles.Name(environment)}";
        }

        return string.IsNullOrEmpty(Variable(io, ArcaEnvironmentVariables.Environment))
            ? null
            : $"{ArcaEnvironmentVariables.Environment}={CredentialFiles.Name(environment)}";
    }

    private static CliLayerReport CheckCertificate(ArcaOptions config, DateTimeOffset now)
    {
        CertificateFacts facts;
        bool matches;
        try
        {
            facts = ArcaCsr.ReadCertificateFacts(config.CertificatePem);
            matches = ArcaCsr.PrivateKeyMatchesCertificate(config.CertificatePem, config.PrivateKeyPem);
        }
        catch (Exception error) when (error is System.Security.Cryptography.CryptographicException or ArgumentException)
        {
            return Failed(CliLayerName.Certificate, Diagnoses.Diagnose(CliDiagnosisKey.CertInvalid));
        }

        // Un certificado de otro CUIT es un error de configuración que ARCA no perdona: WSAA contesta por el dueño del certificado.
        if (facts.TaxId is not null && facts.TaxId != config.TaxId)
        {
            return Failed(
                CliLayerName.Certificate,
                Diagnoses.Diagnose(CliDiagnosisKey.CertTaxIdMismatch, new DiagnosisValues { CertificateTaxId = facts.TaxId, TaxId = config.TaxId }));
        }

        var expiresAt = facts.NotAfter.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (facts.NotAfter <= now)
        {
            return Failed(CliLayerName.Certificate, Diagnoses.Diagnose(CliDiagnosisKey.CertExpired, new DiagnosisValues { Date = expiresAt }));
        }

        if (!matches)
        {
            return Failed(CliLayerName.Certificate, Diagnoses.Diagnose(CliDiagnosisKey.CertMismatch));
        }

        var daysLeft = (int)Math.Floor((facts.NotAfter - now).TotalDays);
        return new CliLayerReport(CliLayerName.Certificate, Ok: true)
        {
            Detail = $"coinciden, vence {expiresAt}",
            ExpiresAt = expiresAt,
            Warning = daysLeft < ExpiryWarningDays ? $"vence en {daysLeft} {(daysLeft == 1 ? "día" : "días")}" : null,
        };
    }

    private static async Task<CliLayerReport> CheckWsaaAsync(
        CliIo io,
        ArcaOptions config,
        ITokenCache cache,
        SealedTokenCache? sealedCache,
        bool forceRefresh,
        CancellationToken cancellationToken)
    {
        try
        {
            var auth = io.CreateAuth(config, cache);
            await auth.GetTicketAsync(ArcaService.Wsfe, forceRefresh, cancellationToken);
            return new CliLayerReport(CliLayerName.Wsaa, Ok: true) { Detail = sealedCache?.WasReused == true ? TicketReused : TicketObtained };
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            return ToWsaaFailure(error, config.Environment!.Value);
        }
    }

    private static CliLayerReport ToWsaaFailure(Exception error, ArcaEnvironment environment)
    {
        var fault = Diagnoses.FindSoapFault(error);
        if (Diagnoses.ForWsaaFaultCode(fault?.FaultCode) is { } key)
        {
            return Failed(CliLayerName.Wsaa, Diagnoses.Diagnose(key), fault!.Code);
        }

        if (Diagnoses.FindTransportError(error) is { } transport)
        {
            var host = ArcaEndpoints.GetUrl(ArcaService.Wsaa, environment).Host;
            return Failed(CliLayerName.Wsaa, Diagnoses.Diagnose(CliDiagnosisKey.WsaaTransport, new DiagnosisValues { Host = host }), transport.Code);
        }

        var (diagnosis, code) = Diagnoses.DescribeUnknownError(error);
        return Failed(CliLayerName.Wsaa, new CliDiagnosis(diagnosis), code);
    }

    private static async Task<(CliLayerReport Layer, IReadOnlyList<WsfeSalesPoint> SalesPoints)> CheckWsfeAsync(ArcaClient client, CancellationToken cancellationToken)
    {
        try
        {
            var status = await client.Wsfe.GetServerStatusAsync(cancellationToken);
            var down = new[] { (AppServerName, status.AppServer), (DbServerName, status.DbServer), (AuthServerName, status.AuthServer) }
                .Where(server => !string.Equals(server.Item2, ServerOk, StringComparison.OrdinalIgnoreCase))
                .Select(server => $"{server.Item1}={server.Item2}")
                .ToList();
            if (down.Count > 0)
            {
                return (Failed(CliLayerName.Wsfe, Diagnoses.Diagnose(CliDiagnosisKey.WsfeServiceError, new DiagnosisValues { Message = string.Join(", ", down) })), []);
            }

            var salesPoints = await client.Wsfe.GetSalesPointsAsync(cancellationToken: cancellationToken);
            return (new CliLayerReport(CliLayerName.Wsfe, Ok: true) { Detail = "servidor ok" }, salesPoints);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            return (ToWsfeFailure(error), []);
        }
    }

    private static CliLayerReport ToWsfeFailure(Exception error)
    {
        if (error is ArcaAuthenticationException authentication)
        {
            return Failed(CliLayerName.Wsfe, Diagnoses.ForAuthenticationReason(authentication.Reason), authentication.Code) with { Reason = authentication.Reason };
        }

        if (error is ArcaServiceException or ArcaSoapFaultException)
        {
            return Failed(
                CliLayerName.Wsfe,
                Diagnoses.Diagnose(CliDiagnosisKey.WsfeServiceError, new DiagnosisValues { Message = error.Message }),
                ((ArcaException)error).Code);
        }

        var (diagnosis, code) = Diagnoses.DescribeUnknownError(error);
        return Failed(CliLayerName.Wsfe, new CliDiagnosis(diagnosis), code);
    }

    private static CliLayerReport CheckSalesPoints(IReadOnlyList<CliSalesPointReport> points, ArcaEnvironment environment, int? requested)
    {
        if (requested is { } number)
        {
            var found = points.FirstOrDefault(point => point.Number == number);
            if (found is null)
            {
                // Homologación suele no informar ninguno aun para los que andan.
                if (points.Count == 0 && environment == ArcaEnvironment.Test)
                {
                    return new CliLayerReport(CliLayerName.SalesPoints, Ok: true) { Detail = $"{number} (no informado)", Warning = EmptyInTestWarning };
                }

                return Failed(CliLayerName.SalesPoints, Diagnoses.Diagnose(CliDiagnosisKey.SalesPointMissing, new DiagnosisValues { SalesPoint = number }));
            }

            return found.Blocked
                ? Failed(CliLayerName.SalesPoints, Diagnoses.Diagnose(CliDiagnosisKey.SalesPointBlocked, new DiagnosisValues { SalesPoint = number }))
                : new CliLayerReport(CliLayerName.SalesPoints, Ok: true) { Detail = DescribeSalesPoint(found) };
        }

        if (points.Count == 0)
        {
            // En homologación una lista vacía suele ser lo normal; en producción es toda la respuesta: no se puede emitir nada.
            return environment == ArcaEnvironment.Test
                ? new CliLayerReport(CliLayerName.SalesPoints, Ok: true) { Detail = "ninguno informado", Warning = EmptyInTestWarning }
                : Failed(CliLayerName.SalesPoints, Diagnoses.Diagnose(CliDiagnosisKey.SalesPointNone));
        }

        return new CliLayerReport(CliLayerName.SalesPoints, Ok: true) { Detail = $"{points.Count} {(points.Count == 1 ? "informado" : "informados")}" };
    }

    private static string DescribeSalesPoint(CliSalesPointReport point)
    {
        var state = point.Blocked ? "bloqueado" : "habilitado";
        return point.System is null ? $"{point.Number} ({state})" : $"{point.Number} ({state}, {point.System})";
    }

    private static CliLayerReport Failed(CliLayerName name, CliDiagnosis row, string? code = null) =>
        new(name, Ok: false) { Diagnosis = row.Diagnosis, Fix = row.Fix, Code = code };
}
