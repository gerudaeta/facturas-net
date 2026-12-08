using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace Facturas.Net.Internal;

/// <summary>Firma el TRA como CMS (PKCS#7 SignedData) con contenido embebido, como el SDK original.</summary>
internal static class LoginTicketSigner
{
    // ponytail: SHA-1 igual que el original; pasar a SHA-256 queda pendiente de prueba en homologación (decisión D4).
    private const string DigestAlgorithmOid = "1.3.14.3.2.26";

    /// <summary>Firma el TRA y devuelve el CMS en Base64 sin saltos de línea.</summary>
    /// <param name="loginTicketRequest">XML del TRA.</param>
    /// <param name="certificatePem">Certificado X.509 en PEM.</param>
    /// <param name="privateKeyPem">Clave privada sin cifrar en PEM.</param>
    /// <param name="now">Instante de firma (atributo <c>signingTime</c>).</param>
    /// <returns>El DER del CMS codificado en Base64.</returns>
    /// <exception cref="ArcaConfigurationException">Si el certificado o la clave no se pueden usar para firmar.</exception>
    internal static string Sign(string loginTicketRequest, string certificatePem, string privateKeyPem, DateTimeOffset now)
    {
        try
        {
            using var loaded = X509Certificate2.CreateFromPem(certificatePem, privateKeyPem);
            using var signingCertificate = PersistKeyIfNeeded(loaded);
            var cms = new SignedCms(new ContentInfo(Encoding.UTF8.GetBytes(loginTicketRequest)), detached: false);
            var signer = new CmsSigner(signingCertificate ?? loaded)
            {
                DigestAlgorithm = new Oid(DigestAlgorithmOid),
                IncludeOption = X509IncludeOption.EndCertOnly,
            };
            signer.SignedAttributes.Add(new Pkcs9SigningTime(now.UtcDateTime));
            cms.ComputeSignature(signer, silent: true);
            return Convert.ToBase64String(cms.Encode());
        }
        catch (Exception ex) when (ex is CryptographicException or ArgumentException)
        {
            throw new ArcaConfigurationException("The ARCA certificate or private key could not be used to sign the login ticket request.", ex);
        }
    }

    // En Windows la clave de CreateFromPem es efímera y SignedCms necesita una persistida: se reimporta vía PKCS#12.
    private static X509Certificate2? PersistKeyIfNeeded(X509Certificate2 loaded) =>
        OperatingSystem.IsWindows()
            ? X509CertificateLoader.LoadPkcs12(loaded.Export(X509ContentType.Pfx), null)
            : null;
}
