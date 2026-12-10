using System.Globalization;
using System.Security.Cryptography;

namespace Facturas.Net.Cli;

/// <summary>Flags de <c>cert</c>.</summary>
/// <param name="Env">Entorno, cuando están los dos pares.</param>
/// <param name="Dir">Directorio de los archivos.</param>
/// <param name="Force">Sobrescribe el certificado existente.</param>
internal sealed record CertFlags(string? Env = null, string? Dir = null, bool Force = false);

/// <summary>Cómo terminó un pegado. Solo <see cref="Saved"/> escribió un archivo.</summary>
internal enum PasteOutcome
{
    /// <summary>Se guardó el certificado.</summary>
    Saved,

    /// <summary>La persona se echó atrás (Ctrl-C o fin de la entrada), o una entrada sin terminal se acabó sin certificado.</summary>
    Cancelled,

    /// <summary>Tres pegados que no eran un certificado.</summary>
    Exhausted,

    /// <summary>El certificado no corresponde a esta clave o a este CUIT: no se escribió nada.</summary>
    Refused,
}

/// <summary>Lo que hace falta para pedir y guardar un certificado.</summary>
/// <param name="Intro">Qué decir antes del primer prompt; vacío cuando no hay terminal.</param>
/// <param name="CertificatePath">Dónde se guarda.</param>
/// <param name="CertificateName">Nombre del archivo, para los mensajes.</param>
/// <param name="KeyName">Nombre de la clave, para los mensajes.</param>
/// <param name="PrivateKeyPem">La clave contra la que se verifica; no se imprime nunca.</param>
/// <param name="TaxId">El CUIT al que tiene que pertenecer el certificado, cuando la CLI lo sabe.</param>
internal sealed record PasteRequest(string[] Intro, string CertificatePath, string CertificateName, string KeyName, string PrivateKeyPem, string? TaxId = null);

/// <summary>
/// El certificado que devuelve ARCA, tomado por pegado. En homologación no hay descarga —el PEM solo existe en el navegador—,
/// así que la alternativa a esto es abrir un editor para un archivo que todavía no existe.
/// </summary>
internal static class CertCommand
{
    private const string Begin = "-----BEGIN CERTIFICATE-----";
    private const string End = "-----END CERTIFICATE-----";
    private const string PromptMark = "> ";

    /// <summary>Tres pegados antes de dejar de preguntar y decir cómo hacerlo a mano.</summary>
    private const int PasteAttempts = 3;

    private static readonly string[] _notACertificate =
    [
        "Eso no parece un certificado PEM. Tiene que ir de",
        $"{Begin} a {End}.",
    ];

    /// <summary>
    /// Pide el certificado, lo verifica contra la clave que ya está en disco y lo escribe. Se niega sin escribir cuando es de otro
    /// CUIT o de otra clave: ambos significan que el pegado vino de la pestaña equivocada, y un archivo guardado fallaría
    /// después, en WSAA, con un mensaje peor.
    /// </summary>
    public static async Task<PasteOutcome> PasteCertificateAsync(CliIo io, CliWriter writer, PasteRequest request, CancellationToken cancellationToken)
    {
        var interactive = Prompt.IsInteractive(io);
        if (request.Intro.Length > 0)
        {
            writer.Blank();
            foreach (var line in request.Intro)
            {
                writer.Line(line);
            }

            writer.Blank();
        }

        for (var attempt = 1; attempt <= PasteAttempts; attempt++)
        {
            // Secuencial por naturaleza: cada intento responde al anterior.
            var lines = await Prompt.AskBlockAsync(io, interactive ? PromptMark : "", line => line == End, cancellationToken);
            if (lines is null)
            {
                return PasteOutcome.Cancelled;
            }

            var pem = ToCertificatePem(lines);
            var facts = ReadFacts(pem);
            if (facts is null)
            {
                foreach (var line in _notACertificate)
                {
                    await io.Stderr.WriteAsync($"{line}\n".AsMemory(), cancellationToken);
                }

                if (interactive && attempt < PasteAttempts)
                {
                    writer.Blank();
                }

                continue;
            }

            if (Refuse(pem, facts, request) is { } refusal)
            {
                await io.Stderr.WriteAsync($"{refusal}\n".AsMemory(), cancellationToken);
                return PasteOutcome.Refused;
            }

            await File.WriteAllTextAsync(request.CertificatePath, pem, cancellationToken);
            writer.Ok(request.CertificateName, $"certificado guardado, vence {facts.NotAfter.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}");
            return PasteOutcome.Saved;
        }

        return PasteOutcome.Exhausted;
    }

    /// <summary>La línea que imprimen <c>init</c> y <c>cert</c> cuando nadie pegó nada.</summary>
    public static void WriteManualHint(CliWriter writer, string certificateName)
    {
        writer.Blank();
        writer.Line($"Cuando tengas el certificado, guardalo acá como {certificateName},");
        writer.Line("o pegalo con facturas-net cert, y corré:");
        writer.Blank();
        writer.Command("facturas-net check");
    }

    /// <summary>Toma el certificado que corresponde a una clave que <c>init</c> dejó en el directorio.</summary>
    public static async Task<int> RunAsync(CliIo io, CertFlags flags, CliWriter writer, CancellationToken cancellationToken)
    {
        var directory = CredentialFiles.ResolveDirectory(io, flags.Dir);

        var asked = flags.Env?.Trim().ToLowerInvariant();
        var environment = string.IsNullOrEmpty(asked) ? null : CredentialFiles.ToEnvironment(asked);
        if (!string.IsNullOrEmpty(asked) && environment is null)
        {
            await io.Stderr.WriteAsync("Falta el entorno. Pasá --env test o --env production.\n".AsMemory(), cancellationToken);
            return CliExit.Usage;
        }

        var found = FindKeys(directory, environment);
        if (found.Count > 1)
        {
            await io.Stderr.WriteAsync($"Están {string.Join(" y ", found.Select(candidate => CredentialFiles.PrivateKey(candidate)))} en este directorio\n".AsMemory(), cancellationToken);
            await io.Stderr.WriteAsync("y no sé cuál querés. Elegí con --env test o --env production.\n".AsMemory(), cancellationToken);
            return CliExit.Failed;
        }

        if (found.Count == 0)
        {
            var names = (environment is { } only ? [only] : CredentialFiles.DiscoveryOrder)
                .Select(candidate => CredentialFiles.PrivateKey(candidate));
            await io.Stderr.WriteAsync($"No encontré {string.Join(" ni ", names)} en este directorio.\n".AsMemory(), cancellationToken);
            await io.Stderr.WriteAsync("Generá la clave y el CSR con facturas-net init.\n".AsMemory(), cancellationToken);
            return CliExit.Failed;
        }

        var target = found[0];
        var certificateName = CredentialFiles.Certificate(target);
        var keyName = CredentialFiles.PrivateKey(target);
        var certificatePath = Path.Combine(directory, certificateName);
        if (File.Exists(certificatePath) && !flags.Force)
        {
            await io.Stderr.WriteAsync($"Ya existe {certificateName}. Usá --force para sobrescribir.\n".AsMemory(), cancellationToken);
            return CliExit.Failed;
        }

        var outcome = await PasteCertificateAsync(
            io,
            writer,
            new PasteRequest(
                Prompt.IsInteractive(io)
                    ? ["Pegá el certificado que te dio ARCA. Termina solo al ver", $"{End}. Ctrl-C para salir."]
                    : [],
                certificatePath,
                certificateName,
                keyName,
                await File.ReadAllTextAsync(Path.Combine(directory, keyName), cancellationToken),
                ReadCsrTaxId(directory, target)),
            cancellationToken);

        switch (outcome)
        {
            case PasteOutcome.Saved:
                writer.Blank();
                writer.Dim("Después:");
                writer.Blank();
                writer.Command("facturas-net check");
                return CliExit.Ok;
            case PasteOutcome.Cancelled when !Prompt.IsInteractive(io):
                // Sin terminal nadie pudo echarse atrás: la entrada se acabó sin certificado, y un `&&` no debe seguir de largo.
                await io.Stderr.WriteAsync("La entrada terminó sin un certificado: no se guardó ninguno. Volvé a correr facturas-net cert con el certificado por stdin o en una terminal.\n".AsMemory(), cancellationToken);
                return CliExit.Failed;
            case PasteOutcome.Cancelled:
                writer.Blank();
                writer.Line("Cuando lo tengas, volvé a correr facturas-net cert, o");
                writer.Line($"guardalo acá como {certificateName}.");
                return CliExit.Ok;
            case PasteOutcome.Exhausted:
                WriteManualHint(writer, certificateName);
                return CliExit.Failed;
            default:
                return CliExit.Failed;
        }
    }

    /// <summary>Las claves que <c>init</c> dejó en el directorio, en el orden en que las busca <c>check</c>.</summary>
    private static List<ArcaEnvironment> FindKeys(string directory, ArcaEnvironment? environment) =>
        [.. (environment is { } only ? [only] : CredentialFiles.DiscoveryOrder)
            .Where(candidate => File.Exists(Path.Combine(directory, CredentialFiles.PrivateKey(candidate))))];

    /// <summary>El CUIT del CSR junto a la clave, cuando todavía está y se puede leer.</summary>
    private static string? ReadCsrTaxId(string directory, ArcaEnvironment environment)
    {
        var path = Path.Combine(directory, CredentialFiles.Csr(environment));
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            return ArcaCsr.ReadCsrTaxId(File.ReadAllText(path));
        }
        catch (Exception error) when (error is CryptographicException or ArgumentException or IOException)
        {
            return null;
        }
    }

    /// <summary>Las líneas pegadas como archivo PEM: nada antes de BEGIN y un salto de línea al final.</summary>
    private static string ToCertificatePem(List<string> lines)
    {
        var start = lines.IndexOf(Begin);
        var body = start < 0 ? lines : lines[start..];
        return $"{string.Join('\n', body)}\n";
    }

    private static CertificateFacts? ReadFacts(string pem)
    {
        try
        {
            return ArcaCsr.ReadCertificateFacts(pem);
        }
        catch (Exception error) when (error is CryptographicException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Por qué este certificado no se puede guardar junto a esta clave, si no se puede.</summary>
    private static string? Refuse(string pem, CertificateFacts facts, PasteRequest request)
    {
        if (request.TaxId is not null && facts.TaxId is not null && facts.TaxId != request.TaxId)
        {
            return $"El certificado es de otro CUIT: {facts.TaxId}.";
        }

        bool matches;
        try
        {
            matches = ArcaCsr.PrivateKeyMatchesCertificate(pem, request.PrivateKeyPem);
        }
        catch (Exception error) when (error is CryptographicException or ArgumentException)
        {
            return $"No pude leer {request.KeyName} como clave PEM.";
        }

        return matches ? null : $"El certificado no corresponde a {request.KeyName}. ¿Subiste otro CSR?";
    }
}
