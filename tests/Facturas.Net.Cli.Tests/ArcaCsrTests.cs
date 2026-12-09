using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using AwesomeAssertions;

namespace Facturas.Net.Cli.Tests;

public class ArcaCsrTests
{
    private static readonly ArcaCsrSubject _subject = new("20123456786", "facturas", "Prueba SRL");
    private static readonly ArcaCsrMaterial _material = ArcaCsr.Create(_subject);

    [Fact]
    public void Writes_the_private_key_as_an_unencrypted_pkcs8_pem()
    {
        _material.PrivateKeyPem.Should().StartWith("-----BEGIN PRIVATE KEY-----");
        _material.PrivateKeyPem.Should().NotContain("ENCRYPTED");
    }

    [Fact]
    public void Generates_an_rsa_2048_key()
    {
        using var rsa = RSA.Create();
        rsa.ImportFromPem(_material.PrivateKeyPem);

        rsa.KeySize.Should().Be(2048);
    }

    [Fact]
    public void Writes_a_pkcs10_request_with_the_subject_in_arca_order()
    {
        _material.CsrPem.Should().StartWith("-----BEGIN CERTIFICATE REQUEST-----");

        var request = CertificateRequest.LoadSigningRequestPem(_material.CsrPem, HashAlgorithmName.SHA256);
        var fields = request.SubjectName
            .EnumerateRelativeDistinguishedNames(reversed: false)
            .Select(rdn => (rdn.GetSingleElementType().Value, rdn.GetSingleElementValue()))
            .ToArray();

        fields.Should().Equal(
            ("2.5.4.6", "AR"),
            ("2.5.4.10", "Prueba SRL"),
            ("2.5.4.3", "facturas"),
            ("2.5.4.5", "CUIT 20123456786"));
    }

    [Fact]
    public void Signs_the_request_with_the_generated_key()
    {
        var request = CertificateRequest.LoadSigningRequestPem(_material.CsrPem, HashAlgorithmName.SHA256);
        using var rsa = RSA.Create();
        rsa.ImportFromPem(_material.PrivateKeyPem);

        request.PublicKey.GetRSAPublicKey()!.ExportRSAPublicKey().Should().Equal(rsa.ExportRSAPublicKey());
    }

    [Fact]
    public void Never_repeats_a_key_across_runs() =>
        ArcaCsr.Create(_subject).PrivateKeyPem.Should().NotBe(_material.PrivateKeyPem);

    [Fact]
    public void Accepts_the_key_the_certificate_was_issued_for()
    {
        var pem = TestIo.NewKeyPem();

        ArcaCsr.PrivateKeyMatchesCertificate(TestIo.CertificateFor(pem), pem).Should().BeTrue();
    }

    [Fact]
    public void Rejects_a_key_from_another_certificate() =>
        ArcaCsr.PrivateKeyMatchesCertificate(TestIo.CertificateFor(TestIo.NewKeyPem()), TestIo.NewKeyPem()).Should().BeFalse();

    [Fact]
    public void Throws_when_a_pem_does_not_parse()
    {
        var act = () => ArcaCsr.PrivateKeyMatchesCertificate("nope", "nope");

        act.Should().Throw<Exception>();
    }

    [Fact]
    public void Reads_the_validity_window_and_the_cuit_of_a_certificate()
    {
        var facts = ArcaCsr.ReadCertificateFacts(TestIo.CertificateFor(TestIo.NewKeyPem()));

        facts.NotAfter.Should().Be(new DateTimeOffset(2027, 9, 7, 0, 0, 0, TimeSpan.Zero));
        facts.TaxId.Should().Be("20123456786");
    }

    [Fact]
    public void Says_nothing_when_the_subject_has_no_serial_number()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=facturas", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));

        ArcaCsr.ReadCertificateFacts(certificate.ExportCertificatePem()).TaxId.Should().BeNull();
    }

    [Fact]
    public void Says_nothing_when_the_serial_number_is_not_a_cuit()
    {
        using var rsa = RSA.Create(2048);
        var name = new X500DistinguishedNameBuilder();
        name.AddCommonName("facturas");
        name.Add(new Oid("2.5.4.5"), "12345");
        var request = new CertificateRequest(name.Build(), rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));

        ArcaCsr.ReadCertificateFacts(certificate.ExportCertificatePem()).TaxId.Should().BeNull();
    }

    [Fact]
    public void Reads_the_cuit_out_of_the_request_init_wrote() =>
        ArcaCsr.ReadCsrTaxId(_material.CsrPem).Should().Be("20123456786");

    [Fact]
    public void Csr_without_a_cuit_gives_null()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=facturas", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);

        ArcaCsr.ReadCsrTaxId(request.CreateSigningRequestPem()).Should().BeNull();
    }

    [Fact]
    public void Throws_on_something_that_is_not_a_request()
    {
        var act = () => ArcaCsr.ReadCsrTaxId("no soy un CSR");

        act.Should().Throw<Exception>();
    }
}
