using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Facturas.Net.Tests.Support;

/// <summary>Certificado autofirmado generado en el test; nunca se usa material real.</summary>
internal sealed class TestCertificate : IDisposable
{
    private readonly X509Certificate2 _certificate;

    public TestCertificate()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=facturas-net-test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        _certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
        CertificatePem = _certificate.ExportCertificatePem();
        PrivateKeyPem = rsa.ExportPkcs8PrivateKeyPem();
    }

    public string CertificatePem { get; }

    public string PrivateKeyPem { get; }

    public string Thumbprint => _certificate.Thumbprint;

    public void Dispose() => _certificate.Dispose();
}
