namespace Facturas.Net;

/// <summary>Nombres de las variables de entorno que lee <see cref="ArcaOptions.FromEnvironment"/>.</summary>
public static class ArcaEnvironmentVariables
{
    /// <summary>CUIT del emisor.</summary>
    public const string TaxId = "ARCA_TAX_ID";

    /// <summary>Entorno: <c>test</c> o <c>production</c>.</summary>
    public const string Environment = "ARCA_ENVIRONMENT";

    /// <summary>Certificado X.509 en formato PEM.</summary>
    public const string CertificatePem = "ARCA_CERTIFICATE_PEM";

    /// <summary>Clave privada sin cifrar en formato PEM.</summary>
    public const string PrivateKeyPem = "ARCA_PRIVATE_KEY_PEM";
}
