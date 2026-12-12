using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Facturas.Net.IntegrationTests;

/// <summary><c>FEDummy</c> no necesita autenticación: prueba el transporte real y el TLS por defecto de .NET contra ambos entornos.</summary>
public class WsfeServerStatusTests
{
    [Theory]
    [InlineData(ArcaEnvironment.Test)]
    [InlineData(ArcaEnvironment.Production)]
    public async Task GetServerStatusAsync_AgainstRealEndpoint_ParsesThreeStatusFields(ArcaEnvironment environment)
    {
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable("ARCA_INTEGRATION") == "1",
            "Set ARCA_INTEGRATION=1 to run.");

        // FEDummy no envía credenciales: las opciones solo tienen que ser válidas, no reales.
        var options = new ArcaOptions
        {
            TaxId = "20000000001",
            Environment = environment,
            CertificatePem = "-----BEGIN CERTIFICATE-----",
            PrivateKeyPem = "-----BEGIN PRIVATE KEY-----",
        };
        var http = new ServiceCollection().AddHttpClient().BuildServiceProvider().GetRequiredService<IHttpClientFactory>();
        var wsaa = new WsaaClient(http, options, new InMemoryTokenCache(), TimeProvider.System, NullLogger<WsaaClient>.Instance);
        var client = new WsfeClient(http, options, wsaa, TimeProvider.System, NullLogger<WsfeClient>.Instance);

        var status = await client.GetServerStatusAsync(TestContext.Current.CancellationToken);

        Assert.False(string.IsNullOrWhiteSpace(status.AppServer));
        Assert.False(string.IsNullOrWhiteSpace(status.DbServer));
        Assert.False(string.IsNullOrWhiteSpace(status.AuthServer));
    }
}
