using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using AwesomeAssertions;
using Facturas.Net.Internal;
using Facturas.Net.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace Facturas.Net.Tests.Wsaa;

public class LoginTicketTests
{
    private const string Sha1Oid = "1.3.14.3.2.26";
    private const string SigningTimeOid = "1.2.840.113549.1.9.5";

    private static string Template(string uniqueId, string generation, string expiration, string service) =>
        Fixtures.Read("Wsaa/tra.template.xml")
            .Replace("${uniqueId}", uniqueId)
            .Replace("${generationTime}", generation)
            .Replace("${expirationTime}", expiration)
            .Replace("${service}", service);

    [Fact]
    public void Build_WithMilliseconds_MatchesTemplate()
    {
        var now = new DateTimeOffset(2026, 3, 4, 12, 34, 56, 789, TimeSpan.Zero);

        var tra = LoginTicketRequest.Build(ArcaService.Wsfe, now);

        tra.Should().Be(Template(
            now.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture),
            "2026-03-04T12:29:56.789Z",
            "2026-03-04T12:39:56.789Z",
            "wsfe"));
    }

    [Fact]
    public void Build_WholeSecond_CollapsesZeroMilliseconds()
    {
        var now = new DateTimeOffset(2026, 3, 4, 12, 34, 56, TimeSpan.FromHours(-3));

        var tra = LoginTicketRequest.Build(ArcaService.PadronA5, now);

        tra.Should().Be(Template(
            now.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture),
            "2026-03-04T15:29:56Z",
            "2026-03-04T15:39:56Z",
            "ws_sr_constancia_inscripcion"));
    }

    [Theory]
    [InlineData(ArcaService.Wsfe, "wsfe")]
    [InlineData(ArcaService.Wsmtxca, "wsmtxca")]
    [InlineData(ArcaService.PadronA5, "ws_sr_constancia_inscripcion")]
    [InlineData(ArcaService.PadronA13, "ws_sr_padron_a13")]
    [InlineData(ArcaService.PadronA4, "ws_sr_padron_a4")]
    [InlineData(ArcaService.PadronA10, "ws_sr_padron_a10")]
    [InlineData(ArcaService.PadronA100, "ws_sr_padron_a100")]
    public void ServiceId_MapsServices(ArcaService service, string expected)
    {
        LoginTicketRequest.ServiceId(service).Should().Be(expected);
    }

    [Fact]
    public void ServiceId_Wsaa_Throws()
    {
        var act = () => LoginTicketRequest.ServiceId(ArcaService.Wsaa);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Sign_ProducesEmbeddedSha1CmsWithSigningTimeAndSignerCertificateOnly()
    {
        using var certificate = new TestCertificate();
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 3, 4, 12, 34, 56, TimeSpan.Zero));
        var tra = LoginTicketRequest.Build(ArcaService.Wsfe, time.GetUtcNow());

        var base64 = LoginTicketSigner.Sign(tra, certificate.CertificatePem, certificate.PrivateKeyPem, time.GetUtcNow());

        base64.Should().NotContain("\n").And.NotContain("\r");
        var cms = new SignedCms();
        cms.Decode(Convert.FromBase64String(base64));
        cms.Detached.Should().BeFalse();
        cms.ContentInfo.Content.Should().Equal(Encoding.UTF8.GetBytes(tra));
        cms.CheckSignature(verifySignatureOnly: true);
        cms.SignerInfos.Count.Should().Be(1);
        var signer = cms.SignerInfos[0];
        signer.DigestAlgorithm.Value.Should().Be(Sha1Oid);
        var signingTime = signer.SignedAttributes.Cast<CryptographicAttributeObject>()
            .Single(a => a.Oid.Value == SigningTimeOid).Values[0];
        new Pkcs9SigningTime(signingTime.RawData).SigningTime.Should().Be(time.GetUtcNow().UtcDateTime);
        cms.Certificates.Count.Should().Be(1);
        cms.Certificates[0].Thumbprint.Should().Be(certificate.Thumbprint);
    }

    [Fact]
    public void Sign_InvalidKeyMaterial_ThrowsConfigurationErrorWithoutLeakingInput()
    {
        const string garbage = "-----BEGIN CERTIFICATE-----\nAAAA\n-----END CERTIFICATE-----";

        var act = () => LoginTicketSigner.Sign("<x/>", garbage, "-----BEGIN PRIVATE KEY-----\nBBBB\n-----END PRIVATE KEY-----", DateTimeOffset.UnixEpoch);

        act.Should().Throw<ArcaConfigurationException>().Which.Message.Should().NotContain("AAAA");
    }
}
