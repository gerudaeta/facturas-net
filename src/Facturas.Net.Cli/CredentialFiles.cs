namespace Facturas.Net.Cli;

/// <summary>Un par completo y los nombres de archivo convencionales de su entorno.</summary>
/// <param name="Environment">Entorno del par.</param>
/// <param name="CertificateFile">Nombre del certificado.</param>
/// <param name="KeyFile">Nombre de la clave.</param>
/// <param name="CertificatePem">Certificado, recortado.</param>
/// <param name="PrivateKeyPem">Clave, recortada.</param>
internal sealed record DiscoveredCredentials(ArcaEnvironment Environment, string CertificateFile, string KeyFile, string CertificatePem, string PrivateKeyPem);

/// <summary>Qué mitad de un par falta: el arreglo de cada una es distinto.</summary>
internal enum MissingHalf
{
    Certificate,
    Key,
}

/// <summary>
/// Lo que tiene el directorio. <see cref="Ambiguous"/> es que están los dos entornos y solo la persona sabe cuál quería;
/// <see cref="Incomplete"/> es media pareja, que es como se ve un directorio entre <c>init</c> y la respuesta de ARCA.
/// </summary>
internal abstract record CredentialDiscovery
{
    private CredentialDiscovery()
    {
    }

    /// <summary>No hay nada.</summary>
    public sealed record None : CredentialDiscovery;

    /// <summary>Hay un par completo.</summary>
    /// <param name="Credentials">El par.</param>
    public sealed record Found(DiscoveredCredentials Credentials) : CredentialDiscovery;

    /// <summary>Hay pares de más de un entorno.</summary>
    /// <param name="Files">Los archivos que compiten.</param>
    public sealed record Ambiguous(IReadOnlyList<string> Files) : CredentialDiscovery;

    /// <summary>Hay la mitad de un par.</summary>
    /// <param name="Present">El archivo que está.</param>
    /// <param name="Missing">El que no está.</param>
    /// <param name="MissingKind">Qué mitad falta.</param>
    public sealed record Incomplete(string Present, string Missing, MissingHalf MissingKind) : CredentialDiscovery;
}

/// <summary>
/// Los archivos de credenciales que escribe <c>init</c>, donde la persona está parada. Es una comodidad de la CLI y nada más:
/// el SDK nunca mira el disco.
/// </summary>
internal static class CredentialFiles
{
    private const string TestName = "test";
    private const string ProductionName = "production";

    /// <summary>Homologación primero: es donde todos empiezan.</summary>
    public static IReadOnlyList<ArcaEnvironment> DiscoveryOrder { get; } = [ArcaEnvironment.Test, ArcaEnvironment.Production];

    /// <summary>El entorno que nombra una respuesta escrita, o <c>null</c> si no nombra ninguno.</summary>
    public static ArcaEnvironment? ToEnvironment(string value) => value switch
    {
        TestName => ArcaEnvironment.Test,
        ProductionName => ArcaEnvironment.Production,
        _ => null,
    };

    /// <summary>El nombre del entorno en los archivos y en los mensajes: <c>test</c> o <c>production</c>.</summary>
    public static string Name(ArcaEnvironment environment) => environment switch
    {
        ArcaEnvironment.Test => TestName,
        ArcaEnvironment.Production => ProductionName,
        _ => throw new ArgumentOutOfRangeException(nameof(environment)),
    };

    /// <summary>La clave privada que escribe <c>init</c> para ese entorno.</summary>
    public static string PrivateKey(ArcaEnvironment environment) => $"arca-{Name(environment)}.key";

    /// <summary>El pedido de certificado que escribe <c>init</c> para ese entorno.</summary>
    public static string Csr(ArcaEnvironment environment) => $"arca-{Name(environment)}.csr";

    /// <summary>El certificado que <c>init</c> dice que se guarde para ese entorno.</summary>
    public static string Certificate(ArcaEnvironment environment) => $"arca-{Name(environment)}.crt";

    /// <summary>Resuelve un <c>--dir</c> contra el directorio de trabajo; uno absoluto queda como está.</summary>
    public static string ResolveDirectory(CliIo io, string? dir) => Path.GetFullPath(string.IsNullOrEmpty(dir) ? "." : dir, io.Cwd);

    /// <summary>
    /// Busca <c>arca-&lt;entorno&gt;.crt</c> y <c>.key</c> en un directorio. Con un entorno ya elegido, solo mira ese par.
    /// Un PEM que ya se tiene completa un par y gana sobre su archivo.
    /// </summary>
    /// <exception cref="IOException">Si un archivo existe y no se puede leer.</exception>
    public static CredentialDiscovery Discover(string directory, ArcaEnvironment? environment = null, string? certificatePem = null, string? privateKeyPem = null)
    {
        var suppliedCertificate = !string.IsNullOrEmpty(certificatePem);
        var suppliedKey = !string.IsNullOrEmpty(privateKeyPem);
        var candidates = (environment is { } chosen ? [chosen] : DiscoveryOrder).Select(candidate =>
        {
            var certificateFile = Certificate(candidate);
            var keyFile = PrivateKey(candidate);
            return (Environment: candidate, CertificateFile: certificateFile, KeyFile: keyFile,
                HasCertificate: File.Exists(Path.Combine(directory, certificateFile)),
                HasKey: File.Exists(Path.Combine(directory, keyFile)));
        }).ToList();

        var complete = candidates.Where(c => (c.HasCertificate || suppliedCertificate) && (c.HasKey || suppliedKey)).ToList();
        if (complete.Count > 1)
        {
            return new CredentialDiscovery.Ambiguous([.. complete.Select(c => suppliedCertificate ? c.KeyFile : c.CertificateFile)]);
        }

        if (complete.Count == 1)
        {
            var pair = complete[0];
            return new CredentialDiscovery.Found(new DiscoveredCredentials(
                pair.Environment,
                pair.CertificateFile,
                pair.KeyFile,
                suppliedCertificate ? certificatePem! : Read(directory, pair.CertificateFile),
                suppliedKey ? privateKeyPem! : Read(directory, pair.KeyFile)));
        }

        foreach (var half in candidates.Where(c => c.HasCertificate || c.HasKey))
        {
            return half.HasCertificate
                ? new CredentialDiscovery.Incomplete(half.CertificateFile, half.KeyFile, MissingHalf.Key)
                : new CredentialDiscovery.Incomplete(half.KeyFile, half.CertificateFile, MissingHalf.Certificate);
        }

        return new CredentialDiscovery.None();
    }

    private static string Read(string directory, string file) => File.ReadAllText(Path.Combine(directory, file)).Trim();
}
