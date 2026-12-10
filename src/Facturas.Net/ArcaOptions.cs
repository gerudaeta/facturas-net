using System.Text.RegularExpressions;

namespace Facturas.Net;

/// <summary>Configuración del cliente de ARCA: identidad fiscal, certificado y entorno.</summary>
public sealed partial class ArcaOptions
{
    private const string TestEnvironmentName = "test";
    private const string ProductionEnvironmentName = "production";
    private const string CertificatePrefix = "-----BEGIN CERTIFICATE-----";
    private const string Pkcs8Prefix = "-----BEGIN PRIVATE KEY-----";
    private const string EncryptedPkcs8Prefix = "-----BEGIN ENCRYPTED PRIVATE KEY-----";
    private const string RsaPrefix = "-----BEGIN RSA PRIVATE KEY-----";
    private const int TaxIdLength = 11;

    // Tope de CancellationTokenSource.CancelAfter (uint.MaxValue - 1 ms, unos 49,7 días): un valor mayor rompería cada request.
    private static readonly TimeSpan _maxTimeout = TimeSpan.FromMilliseconds(uint.MaxValue - 1d);

    /// <summary>CUIT del emisor (11 dígitos, sin guiones).</summary>
    public string TaxId { get; set; } = "";

    /// <summary>Entorno de ARCA. Es obligatorio: no existe un valor por defecto.</summary>
    public ArcaEnvironment? Environment { get; set; }

    /// <summary>Certificado X.509 en formato PEM (texto, no ruta).</summary>
    public string CertificatePem { get; set; } = "";

    /// <summary>Clave privada sin cifrar en formato PEM (PKCS#8 o RSA).</summary>
    public string PrivateKeyPem { get; set; } = "";

    /// <summary>Tiempo máximo de espera de cada request HTTP a ARCA. Debe ser mayor que cero y no superar los 4294967294 milisegundos (unos 49,7 días). Por defecto, 30 segundos.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Valida la configuración y, si es válida, recorta los espacios de CUIT, certificado y clave.</summary>
    /// <exception cref="ArcaConfigurationException">Si falta el entorno, la clave está cifrada o hay campos inválidos.</exception>
    public void Validate()
    {
        if (Environment is null)
        {
            throw EnvironmentRequired();
        }

        Validate(invalidEnvironment: !Enum.IsDefined(Environment.Value));
    }

    /// <summary>
    /// Crea la configuración a partir de las variables de <see cref="ArcaEnvironmentVariables"/> y la valida.
    /// Los valores se recortan y una variable vacía cuenta como ausente.
    /// </summary>
    /// <param name="getVariable">Lector de variables; por defecto las variables de entorno del proceso.</param>
    /// <returns>Las opciones normalizadas y válidas.</returns>
    /// <exception cref="ArcaConfigurationException">Si la configuración es inválida.</exception>
    public static ArcaOptions FromEnvironment(Func<string, string?>? getVariable = null)
    {
        getVariable ??= System.Environment.GetEnvironmentVariable;
        if (string.IsNullOrWhiteSpace(getVariable(ArcaEnvironmentVariables.Environment)))
        {
            throw EnvironmentRequired();
        }

        var options = FromVariables(getVariable);
        options.Validate(invalidEnvironment: options.Environment is null);
        return options;
    }

    /// <summary>
    /// Lee las variables de <see cref="ArcaEnvironmentVariables"/> <b>sin validar</b>, para que quien las combine con otra fuente (por ejemplo, la
    /// extensión de inyección de dependencias) valide una sola vez el resultado con <see cref="Validate()"/>. Los valores se recortan, una variable
    /// vacía cuenta como ausente y un entorno ausente o desconocido queda en <see langword="null"/>.
    /// </summary>
    /// <param name="getVariable">Lector de variables; por defecto las variables de entorno del proceso.</param>
    /// <returns>Las opciones tal como se leyeron.</returns>
    public static ArcaOptions FromVariables(Func<string, string?>? getVariable = null)
    {
        getVariable ??= System.Environment.GetEnvironmentVariable;
        string Read(string name) => getVariable(name)?.Trim() ?? "";

        return new ArcaOptions
        {
            TaxId = Read(ArcaEnvironmentVariables.TaxId),
            Environment = ParseEnvironment(Read(ArcaEnvironmentVariables.Environment)),
            CertificatePem = Read(ArcaEnvironmentVariables.CertificatePem),
            PrivateKeyPem = Read(ArcaEnvironmentVariables.PrivateKeyPem),
        };
    }

    private static ArcaEnvironment? ParseEnvironment(string value)
    {
        if (value.Equals(TestEnvironmentName, StringComparison.OrdinalIgnoreCase))
        {
            return ArcaEnvironment.Test;
        }

        if (value.Equals(ProductionEnvironmentName, StringComparison.OrdinalIgnoreCase))
        {
            return ArcaEnvironment.Production;
        }

        return null;
    }

    private static ArcaConfigurationException EnvironmentRequired() =>
        new($"environment is required: pass environment or set {ArcaEnvironmentVariables.Environment} to \"{TestEnvironmentName}\" or \"{ProductionEnvironmentName}\".");

    private void Validate(bool invalidEnvironment)
    {
        // El binding de configuración o un callback pueden dejar null aunque el tipo no lo admita.
        var privateKey = (PrivateKeyPem ?? "").Trim();
        if (privateKey.StartsWith(EncryptedPkcs8Prefix, StringComparison.Ordinal)
            || (privateKey.StartsWith(RsaPrefix, StringComparison.Ordinal) && EncryptedRsaHeader().IsMatch(privateKey)))
        {
            throw new ArcaConfigurationException(
                "Encrypted private keys are not supported. Provide an unencrypted PKCS#8 or RSA private key PEM.");
        }

        var invalid = new List<string>();
        var taxId = (TaxId ?? "").Trim();
        if (taxId.Length != TaxIdLength || !taxId.All(char.IsAsciiDigit))
        {
            invalid.Add(FieldName(nameof(TaxId), ArcaEnvironmentVariables.TaxId, taxId));
        }

        var certificate = (CertificatePem ?? "").Trim();
        if (!certificate.StartsWith(CertificatePrefix, StringComparison.Ordinal))
        {
            invalid.Add(FieldName(nameof(CertificatePem), ArcaEnvironmentVariables.CertificatePem, certificate));
        }

        if (!privateKey.StartsWith(Pkcs8Prefix, StringComparison.Ordinal)
            && !privateKey.StartsWith(RsaPrefix, StringComparison.Ordinal))
        {
            invalid.Add(FieldName(nameof(PrivateKeyPem), ArcaEnvironmentVariables.PrivateKeyPem, privateKey));
        }

        if (invalidEnvironment)
        {
            invalid.Add(JsonName(nameof(Environment)));
        }

        if (Timeout <= TimeSpan.Zero || Timeout > _maxTimeout)
        {
            invalid.Add(JsonName(nameof(Timeout)));
        }

        if (invalid.Count > 0)
        {
            throw new ArcaConfigurationException(
                $"Missing or invalid ARCA client config fields: {string.Join(", ", invalid)}");
        }

        TaxId = taxId;
        CertificatePem = certificate;
        PrivateKeyPem = privateKey;
    }

    // Mismo formato que el original: "taxId" si es inválido, "taxId (ARCA_TAX_ID)" si falta.
    private static string FieldName(string property, string variable, string value) =>
        value.Length == 0 ? $"{JsonName(property)} ({variable})" : JsonName(property);

    private static string JsonName(string property) => char.ToLowerInvariant(property[0]) + property[1..];

    [GeneratedRegex(@"^Proc-Type:\s*4,\s*ENCRYPTED\s*$", RegexOptions.Multiline)]
    private static partial Regex EncryptedRsaHeader();
}
