using AwesomeAssertions;

namespace Facturas.Net.Tests;

public class ArcaEndpointsTests
{
    [Theory]
    [InlineData(ArcaService.Wsaa, ArcaEnvironment.Production, "https://wsaa.afip.gov.ar/ws/services/LoginCms")]
    [InlineData(ArcaService.Wsaa, ArcaEnvironment.Test, "https://wsaahomo.afip.gov.ar/ws/services/LoginCms")]
    [InlineData(ArcaService.Wsfe, ArcaEnvironment.Production, "https://servicios1.afip.gov.ar/wsfev1/service.asmx")]
    [InlineData(ArcaService.Wsfe, ArcaEnvironment.Test, "https://wswhomo.afip.gov.ar/wsfev1/service.asmx")]
    [InlineData(ArcaService.Wsmtxca, ArcaEnvironment.Production, "https://serviciosjava.afip.gov.ar/wsmtxca/services/MTXCAService")]
    [InlineData(ArcaService.Wsmtxca, ArcaEnvironment.Test, "https://fwshomo.afip.gov.ar/wsmtxca/services/MTXCAService")]
    [InlineData(ArcaService.PadronA5, ArcaEnvironment.Production, "https://aws.afip.gov.ar/sr-padron/webservices/personaServiceA5")]
    [InlineData(ArcaService.PadronA5, ArcaEnvironment.Test, "https://awshomo.afip.gov.ar/sr-padron/webservices/personaServiceA5")]
    [InlineData(ArcaService.PadronA13, ArcaEnvironment.Production, "https://aws.afip.gov.ar/sr-padron/webservices/personaServiceA13")]
    [InlineData(ArcaService.PadronA13, ArcaEnvironment.Test, "https://awshomo.afip.gov.ar/sr-padron/webservices/personaServiceA13")]
    [InlineData(ArcaService.PadronA4, ArcaEnvironment.Production, "https://aws.afip.gov.ar/sr-padron/webservices/personaServiceA4")]
    [InlineData(ArcaService.PadronA4, ArcaEnvironment.Test, "https://awshomo.afip.gov.ar/sr-padron/webservices/personaServiceA4")]
    [InlineData(ArcaService.PadronA10, ArcaEnvironment.Production, "https://aws.afip.gov.ar/sr-padron/webservices/personaServiceA10")]
    [InlineData(ArcaService.PadronA10, ArcaEnvironment.Test, "https://awshomo.afip.gov.ar/sr-padron/webservices/personaServiceA10")]
    [InlineData(ArcaService.PadronA100, ArcaEnvironment.Production, "https://aws.afip.gov.ar/sr-parametros/webservices/parameterServiceA100")]
    [InlineData(ArcaService.PadronA100, ArcaEnvironment.Test, "https://awshomo.afip.gov.ar/sr-parametros/webservices/parameterServiceA100")]
    public void GetUrl_ReturnsExpectedUrl(ArcaService service, ArcaEnvironment environment, string expected)
    {
        ArcaEndpoints.GetUrl(service, environment).Should().Be(new Uri(expected));
    }

    [Fact]
    public void GetUrl_UnknownValues_Throw()
    {
        var service = () => ArcaEndpoints.GetUrl((ArcaService)99, ArcaEnvironment.Test);
        var environment = () => ArcaEndpoints.GetUrl(ArcaService.Wsaa, (ArcaEnvironment)99);

        service.Should().Throw<ArgumentOutOfRangeException>();
        environment.Should().Throw<ArgumentOutOfRangeException>();
    }
}
