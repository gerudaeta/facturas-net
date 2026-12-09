using System.Text;
using System.Text.RegularExpressions;

namespace Facturas.Net.Cli;

/// <summary>Flags de <c>init</c>.</summary>
/// <param name="Cuit">CUIT, con o sin guiones.</param>
/// <param name="Env">Entorno de destino.</param>
/// <param name="Name">Common name del CSR.</param>
/// <param name="Org">Organización del CSR.</param>
/// <param name="Dir">Dónde escribir los archivos.</param>
/// <param name="Force">Sobrescribe los archivos existentes.</param>
/// <param name="NoClipboard">No copia el CSR al portapapeles: se imprime.</param>
/// <param name="NoPaste">Se salta el pedido del certificado al final.</param>
internal sealed record InitFlags(
    string? Cuit = null,
    string? Env = null,
    string? Name = null,
    string? Org = null,
    string? Dir = null,
    bool Force = false,
    bool NoClipboard = false,
    bool NoPaste = false);

/// <summary>Genera la clave y el CSR, e imprime los pasos exactos en ARCA.</summary>
internal static partial class InitCommand
{
    /// <summary>Tres intentos en el prompt antes de rendirse y decir por qué.</summary>
    private const int TaxIdAttempts = 3;
    private const string DefaultCommonName = "facturas";
    private const string MissingTaxId = "Falta el CUIT. Pasá --cuit 20123456786 o ejecutá init en una terminal.";
    private const string MissingEnvironment = "Falta el entorno. Pasá --env test o --env production.";
    private const UnixFileMode KeyFileMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private static readonly string[] _gitignorePatterns = ["arca-*.key", "arca-*.crt"];

    [GeneratedRegex("[^A-Za-z0-9]")]
    private static partial Regex NonAlphanumeric();

    /// <summary>Corre <c>init</c> y devuelve el código de salida.</summary>
    public static async Task<int> RunAsync(CliIo io, InitFlags flags, CliWriter writer, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (await ResolveInputAsync(io, flags, cancellationToken) is not { } resolved)
        {
            return CliExit.Usage;
        }

        var (taxId, environment) = resolved;
        var directory = CredentialFiles.ResolveDirectory(io, flags.Dir);
        var commonName = string.IsNullOrWhiteSpace(flags.Name) ? DefaultCommonName : flags.Name.Trim();

        // Los campos de alias de ARCA aceptan solo letras y dígitos: el alias es el common name sin el resto, más el entorno.
        var alias = $"{NonAlphanumeric().Replace(commonName, "")}{(environment == ArcaEnvironment.Test ? "Test" : "Production")}";
        var keyName = CredentialFiles.PrivateKey(environment);
        var csrName = CredentialFiles.Csr(environment);
        var certificateName = CredentialFiles.Certificate(environment);
        var keyPath = Path.Combine(directory, keyName);
        var csrPath = Path.Combine(directory, csrName);

        // Inconsistencia del original, replicada: solo se miran .key y .csr; el .crt se sobrescribe sin --force.
        var existing = new[] { keyPath, csrPath }.Where(File.Exists).ToArray();
        if (existing.Length > 0 && !flags.Force)
        {
            await io.Stderr.WriteAsync($"Ya existe {string.Join(" y ", existing)}. Usá --force para sobrescribir.\n".AsMemory(), cancellationToken);
            return CliExit.Failed;
        }

        var material = ArcaCsr.Create(new ArcaCsrSubject(
            taxId,
            commonName,
            string.IsNullOrWhiteSpace(flags.Org) ? taxId : flags.Org.Trim()));
        Directory.CreateDirectory(directory);
        await WritePrivateKeyAsync(keyPath, material.PrivateKeyPem, cancellationToken);
        await File.WriteAllTextAsync(csrPath, material.CsrPem, cancellationToken);

        // Solo homologación pega el CSR en un formulario: en producción se sube el archivo, no hay nada que poner en el portapapeles.
        var clipboard = environment == ArcaEnvironment.Test
            && !flags.NoClipboard
            && await io.CopyToClipboard(material.CsrPem, cancellationToken);

        writer.Ok(keyName, "clave privada RSA 2048, permisos 0600");
        writer.Ok(csrName, $"CSR para ARCA, CN={commonName}");
        if (clipboard)
        {
            writer.Ok("portapapeles", $"{csrName} copiado, pegalo en el paso 3");
        }

        var ignored = await AppendToGitignoreAsync(directory, cancellationToken);
        if (ignored.Count > 0)
        {
            writer.Ok(".gitignore", $"agregué {string.Join(" y ", ignored)}");
        }

        var paste = !flags.NoPaste && Prompt.IsInteractive(io);
        WritePlan(writer, environment, new ArcaPlanContext(alias, taxId, csrName, certificateName, clipboard, material.CsrPem, paste));

        var code = paste
            ? await AskForCertificateAsync(
                io,
                writer,
                new PasteRequest(
                    [
                        "Cuando tengas el certificado (paso 4), pegalo acá. Termina solo al ver",
                        "-----END CERTIFICATE-----. Ctrl-C para hacerlo después con",
                        "facturas-net cert.",
                    ],
                    Path.Combine(directory, certificateName),
                    certificateName,
                    keyName,
                    material.PrivateKeyPem,
                    taxId),
                cancellationToken)
            : ManualCertificate(writer, certificateName);

        writer.Blank();
        writer.Dim("Para tu app las variables son ARCA_TAX_ID, ARCA_ENVIRONMENT,");
        writer.Dim("ARCA_CERTIFICATE_PEM y ARCA_PRIVATE_KEY_PEM.");
        return code;
    }

    /// <summary>
    /// El certificado, ahí mismo, mientras la pestaña del navegador con él sigue abierta. Un archivo guardado que la CLI nunca ve
    /// es el paso donde el onboarding solía terminar.
    /// </summary>
    private static async Task<int> AskForCertificateAsync(CliIo io, CliWriter writer, PasteRequest request, CancellationToken cancellationToken)
    {
        var outcome = await CertCommand.PasteCertificateAsync(io, writer, request, cancellationToken);
        switch (outcome)
        {
            case PasteOutcome.Saved:
                writer.Blank();
                writer.Line("Falta el paso 5 (la autorización a wsfe). Cuando esté:");
                writer.Blank();
                writer.Command("facturas-net check");
                return CliExit.Ok;
            case PasteOutcome.Refused:
                return CliExit.Failed;
            default:
                CertCommand.WriteManualHint(writer, request.CertificateName);
                return outcome == PasteOutcome.Cancelled ? CliExit.Ok : CliExit.Failed;
        }
    }

    /// <summary>Sin terminal, o con <c>--no-paste</c>, la entrega a mano sigue siendo cierta.</summary>
    private static int ManualCertificate(CliWriter writer, string certificateName)
    {
        CertCommand.WriteManualHint(writer, certificateName);
        return CliExit.Ok;
    }

    private static async Task<(string TaxId, ArcaEnvironment Environment)?> ResolveInputAsync(CliIo io, InitFlags flags, CancellationToken cancellationToken)
    {
        var interactive = Prompt.IsInteractive(io);
        var (taxId, taxIdError) = await ResolveTaxIdAsync(io, flags, interactive, cancellationToken);
        if (taxId is null)
        {
            await io.Stderr.WriteAsync($"{taxIdError}\n".AsMemory(), cancellationToken);
            return null;
        }

        if (await ResolveEnvironmentAsync(io, flags, interactive, cancellationToken) is not { } environment)
        {
            await io.Stderr.WriteAsync($"{MissingEnvironment}\n".AsMemory(), cancellationToken);
            return null;
        }

        return (taxId, environment);
    }

    /// <summary>
    /// Un CUIT ausente y uno equivocado son problemas distintos, y el mensaje tiene que decir cuál. En una terminal una respuesta
    /// equivocada merece otro intento: el motivo vuelve a la persona y se repite la pregunta.
    /// </summary>
    private static async Task<(string? TaxId, string? Error)> ResolveTaxIdAsync(CliIo io, InitFlags flags, bool interactive, CancellationToken cancellationToken)
    {
        var fromFlag = flags.Cuit?.Trim();
        if (!string.IsNullOrEmpty(fromFlag))
        {
            var problem = TaxIdRules.DescribeProblem(fromFlag);
            return problem is null ? (TaxIdRules.Normalize(fromFlag), null) : (null, problem);
        }

        if (!interactive)
        {
            return (null, MissingTaxId);
        }

        var lastProblem = MissingTaxId;
        for (var attempt = 1; attempt <= TaxIdAttempts; attempt++)
        {
            var answer = await Prompt.AskAsync(io, "CUIT: ", cancellationToken);
            if (answer.Length == 0)
            {
                lastProblem = MissingTaxId;
            }
            else
            {
                var invalid = TaxIdRules.DescribeProblem(answer);
                if (invalid is null)
                {
                    return (TaxIdRules.Normalize(answer), null);
                }

                lastProblem = invalid;
            }

            if (attempt < TaxIdAttempts)
            {
                await io.Stderr.WriteAsync($"{lastProblem}\n".AsMemory(), cancellationToken);
            }
        }

        return (null, lastProblem);
    }

    private static async Task<ArcaEnvironment?> ResolveEnvironmentAsync(CliIo io, InitFlags flags, bool interactive, CancellationToken cancellationToken)
    {
        var fromFlag = flags.Env?.Trim().ToLowerInvariant();
        if (!string.IsNullOrEmpty(fromFlag))
        {
            return CredentialFiles.ToEnvironment(fromFlag);
        }

        if (!interactive)
        {
            return null;
        }

        var answer = await Prompt.AskAsync(io, "Entorno [test/production]: ", cancellationToken);
        return CredentialFiles.ToEnvironment(answer.ToLowerInvariant());
    }

    /// <summary>Escribe la clave con 0600 desde la creación (y la ajusta si ya existía con otros permisos).</summary>
    private static async Task WritePrivateKeyAsync(string path, string pem, CancellationToken cancellationToken)
    {
        var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = KeyFileMode;
        }

        await using (var stream = new FileStream(path, options))
        {
            await stream.WriteAsync(new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(pem), cancellationToken);
        }

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, KeyFileMode);
        }
    }

    /// <summary>Agrega los patrones de credenciales a un <c>.gitignore</c> existente. Idempotente.</summary>
    private static async Task<List<string>> AppendToGitignoreAsync(string directory, CancellationToken cancellationToken)
    {
        var path = Path.Combine(directory, ".gitignore");
        if (!File.Exists(path))
        {
            return [];
        }

        var current = await File.ReadAllTextAsync(path, cancellationToken);
        var lines = current.Split('\n').Select(line => line.Trim()).ToHashSet(StringComparer.Ordinal);
        var missing = _gitignorePatterns.Where(pattern => !lines.Contains(pattern)).ToList();
        if (missing.Count == 0)
        {
            return [];
        }

        var prefix = current.Length > 0 && !current.EndsWith('\n') ? "\n" : "";
        await File.WriteAllTextAsync(path, $"{current}{prefix}{string.Join('\n', missing)}\n", cancellationToken);
        return missing;
    }

    private static void WritePlan(CliWriter writer, ArcaEnvironment environment, ArcaPlanContext context)
    {
        var plan = ArcaSteps.Build(environment, context, writer.Painter);
        writer.Blank();
        writer.Line(plan.Heading);
        writer.Blank();
        foreach (var line in plan.Lines)
        {
            writer.Line(line);
        }
    }
}
