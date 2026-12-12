using AwesomeAssertions;
using Facturas.Net.Internal;
using Facturas.Net.Tests.Support;

namespace Facturas.Net.Tests.Wsfex;

/// <summary>Registro del servicio: endpoints, perfil SOAP, id de WSAA y códigos de autenticación.</summary>
public class WsfexServiceTests
{
    [Theory]
    [InlineData(ArcaEnvironment.Production, "https://servicios1.afip.gov.ar/wsfexv1/service.asmx")]
    [InlineData(ArcaEnvironment.Test, "https://wswhomo.afip.gov.ar/wsfexv1/service.asmx")]
    public void Endpoints_AreTheOnesOfTheService(ArcaEnvironment environment, string expected) =>
        ArcaEndpoints.GetUrl(ArcaService.Wsfex, environment).Should().Be(new Uri(expected));

    [Fact]
    public void Profile_IsSoap11WithTheActionBaseOfTheService()
    {
        var profile = ArcaServiceProfiles.Get(ArcaService.Wsfex);

        profile.Version.Should().Be(SoapVersion.Soap11);
        profile.Namespace.Should().Be("http://ar.gov.afip.dif.fexv1/");
        profile.ActionBase.Should().Be("http://ar.gov.afip.dif.fexv1/");
    }

    [Fact]
    public void WsaaServiceId_IsWsfex() => LoginTicketRequest.ServiceId(ArcaService.Wsfex).Should().Be("wsfex");

    [Theory]
    [InlineData("1000", ArcaAuthenticationReason.InvalidToken)]
    [InlineData("1001", ArcaAuthenticationReason.MissingRelationship)]
    [InlineData(" 1001 ", ArcaAuthenticationReason.MissingRelationship)]
    public void AuthenticationCodes_AreClassified(string code, ArcaAuthenticationReason reason)
    {
        var error = ArcaAuthentication.ClassifyCandidate(ArcaService.Wsfex, "FEXGetLast_ID", code, "unrelated text", cause: null);

        error.Should().NotBeNull();
        error!.Reason.Should().Be(reason);
        error.Service.Should().Be(ArcaService.Wsfex);
        error.ProviderCode.Should().Be(code.Trim());
    }

    [Fact]
    public void AuthenticationCodes_StayScopedToTheirService()
    {
        ArcaAuthentication.ClassifyCandidate(ArcaService.Wsfe, "FECAESolicitar", "1000", "unrelated", cause: null).Should().BeNull();
        ArcaAuthentication.ClassifyCandidate(ArcaService.Wsmtxca, "op", "1001", "unrelated", cause: null).Should().BeNull();
        ArcaAuthentication.ClassifyCandidate(ArcaService.Wsfex, "FEXAuthorize", "600", "unrelated", cause: null).Should().BeNull();
        ArcaAuthentication.ClassifyCandidate(ArcaService.Wsfex, "FEXAuthorize", "601", "unrelated", cause: null).Should().BeNull();
    }

    [Fact]
    public void ArcaClient_ExposesWsfexAlways()
    {
        var options = new ArcaOptions
        {
            TaxId = "20123456786",
            Environment = ArcaEnvironment.Test,
            CertificatePem = new Support.TestCertificate().CertificatePem,
            PrivateKeyPem = new Support.TestCertificate().PrivateKeyPem,
        };

        new ArcaClient(new FakeHttpClientFactory(), options).Wsfex.Should().NotBeNull();
    }
}
