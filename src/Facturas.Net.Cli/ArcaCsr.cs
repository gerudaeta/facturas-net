using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;

namespace Facturas.Net.Cli;

/// <summary>El nombre distinguido que ARCA espera en un pedido de certificado.</summary>
/// <param name="TaxId">CUIT de 11 dígitos; va en <c>serialNumber</c> como <c>CUIT &lt;cuit&gt;</c>.</param>
/// <param name="CommonName">Alias del certificado; va en <c>CN</c>.</param>
/// <param name="Organization">Organización; va en <c>O</c>.</param>
internal sealed record ArcaCsrSubject(string TaxId, string CommonName, string Organization);

/// <summary>Una clave privada PKCS#8 sin cifrar y el pedido PKCS#10 que la acompaña.</summary>
internal sealed record ArcaCsrMaterial(string PrivateKeyPem, string CsrPem);

/// <summary>Lo que un certificado dice de sí mismo, sin ninguna credencial a la vista.</summary>
internal sealed record CertificateFacts(DateTimeOffset NotBefore, DateTimeOffset NotAfter, string? TaxId);

/// <summary>Clave RSA, CSR y lectura de certificados para el flujo de habilitación en ARCA. Puro y sin red.</summary>
internal static partial class ArcaCsr
{
    private const int RsaModulusBits = 2048;
    private const string SerialNumberOid = "2.5.4.5";
    private const string Country = "AR";

    [GeneratedRegex(@"^CUIT\s+([0-9]{11})$")]
    private static partial Regex SubjectTaxId();

    /// <summary>
    /// Arma el subject en el orden en que lo escribe el manual de ARCA: C, O, CN, serialNumber.
    /// El orden se fuerza porque el DER lo fija quien lo construye.
    /// </summary>
    public static X500DistinguishedName BuildSubject(ArcaCsrSubject subject)
    {
        // El builder escribe el DER en el orden inverso al de las llamadas (la forma textual es C=...,O=...), así que se agrega al revés.
        var builder = new X500DistinguishedNameBuilder();
        builder.Add(new Oid(SerialNumberOid), $"CUIT {subject.TaxId}");
        builder.AddCommonName(subject.CommonName);
        builder.AddOrganizationName(subject.Organization);
        builder.AddCountryOrRegion(Country);
        return builder.Build();
    }

    /// <summary>Genera una clave RSA 2048 y el CSR para subir a ARCA.</summary>
    public static ArcaCsrMaterial Create(ArcaCsrSubject subject)
    {
        using var rsa = RSA.Create(RsaModulusBits);
        var request = new CertificateRequest(BuildSubject(subject), rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return new ArcaCsrMaterial(
            rsa.ExportPkcs8PrivateKeyPem().ReplaceLineEndings("\n") + "\n",
            request.CreateSigningRequestPem().ReplaceLineEndings("\n") + "\n");
    }

    /// <summary>
    /// Lee la vigencia y el CUIT de un certificado PEM. Lanza ante cualquier cosa que no sea un certificado.
    /// ARCA emite contra el CSR que escribe esta CLI, así que el CUIT vuelve en <c>serialNumber</c> como <c>CUIT &lt;11 dígitos&gt;</c>;
    /// un certificado de otro lado puede no traer nada ahí.
    /// </summary>
    public static CertificateFacts ReadCertificateFacts(string certificatePem)
    {
        using var certificate = X509Certificate2.CreateFromPem(certificatePem);
        return new CertificateFacts(certificate.NotBefore.ToUniversalTime(), certificate.NotAfter.ToUniversalTime(), ReadTaxId(certificate.SubjectName));
    }

    /// <summary>
    /// El CUIT del subject de un pedido de certificado: <c>init</c> lo escribe ahí, así que <c>cert</c> puede saber a qué CUIT
    /// pertenece un directorio sin preguntar. Lanza ante cualquier cosa que no sea un pedido PKCS#10.
    /// </summary>
    public static string? ReadCsrTaxId(string csrPem) =>
        ReadTaxId(CertificateRequest.LoadSigningRequestPem(csrPem, HashAlgorithmName.SHA256).SubjectName);

    /// <summary>
    /// True si la clave privada es la del certificado: mismo módulo RSA y mismo exponente público.
    /// Lanza si algún PEM no se puede leer.
    /// </summary>
    public static bool PrivateKeyMatchesCertificate(string certificatePem, string privateKeyPem)
    {
        using var certificate = X509Certificate2.CreateFromPem(certificatePem);
        using var privateKey = RSA.Create();
        privateKey.ImportFromPem(privateKeyPem);
        using var certificateKey = certificate.GetRSAPublicKey();
        if (certificateKey is null)
        {
            return false;
        }

        var expected = certificateKey.ExportParameters(includePrivateParameters: false);
        var actual = privateKey.ExportParameters(includePrivateParameters: false);
        return expected.Modulus.AsSpan().SequenceEqual(actual.Modulus) && expected.Exponent.AsSpan().SequenceEqual(actual.Exponent);
    }

    private static string? ReadTaxId(X500DistinguishedName subject)
    {
        foreach (var rdn in subject.EnumerateRelativeDistinguishedNames(reversed: false))
        {
            if (rdn.GetSingleElementType().Value != SerialNumberOid)
            {
                continue;
            }

            var match = SubjectTaxId().Match((rdn.GetSingleElementValue() ?? "").Trim());
            return match.Success ? match.Groups[1].Value : null;
        }

        return null;
    }
}
