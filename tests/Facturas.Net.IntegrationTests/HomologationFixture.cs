using Facturas.Net.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Facturas.Net.IntegrationTests;

/// <summary>
/// Puerta de entrada de los tests contra homologación: solo corren con <c>ARCA_INTEGRATION=1</c>, las credenciales presentes y
/// <c>ARCA_ENVIRONMENT=test</c>. Nunca contra producción.
/// </summary>
internal static class HomologationFixture
{
    // Solo de los tests: el punto de venta de homologación no es parte de la configuración del SDK.
    internal const string SalesPointVariable = "ARCA_SALES_POINT";
    // Solo de los tests: el punto de venta de exportación (WSFEX) es distinto del de WSFE.
    internal const string ExportSalesPointVariable = "ARCA_EXPORT_SALES_POINT";
    private const string IntegrationVariable = "ARCA_INTEGRATION";
    private const string Enabled = "1";
    private const string TestEnvironment = "test";

    /// <summary>Una sola caché para toda la corrida: WSAA rechaza un segundo login del mismo certificado y servicio por unos minutos.</summary>
    internal static readonly InMemoryTokenCache TokenCache = new();

    internal static ServiceProvider Require()
    {
        Assert.SkipUnless(Get(IntegrationVariable) == Enabled, $"Set {IntegrationVariable}=1 to run.");
        foreach (var name in new[] { ArcaEnvironmentVariables.TaxId, ArcaEnvironmentVariables.CertificatePem, ArcaEnvironmentVariables.PrivateKeyPem })
        {
            Assert.SkipUnless(!string.IsNullOrWhiteSpace(Get(name)), $"Set {name} to run against homologacion.");
        }

        Assert.SkipUnless(
            string.Equals(Get(ArcaEnvironmentVariables.Environment), TestEnvironment, StringComparison.OrdinalIgnoreCase),
            $"Set {ArcaEnvironmentVariables.Environment}={TestEnvironment}: these tests never run against production.");

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddEnvironmentVariables().Build());
        services.AddSingleton<IIdempotencyStore, InMemoryIdempotencyStore>();
        services.AddSingleton<ITokenCache>(TokenCache);
        services.AddArcaClient();
        return services.BuildServiceProvider();
    }

    internal static int RequireSalesPoint()
    {
        Assert.SkipUnless(int.TryParse(Get(SalesPointVariable), out _), $"Set {SalesPointVariable} (a homologacion sales point) to run.");
        return int.Parse(Get(SalesPointVariable)!, System.Globalization.CultureInfo.InvariantCulture);
    }

    internal static int RequireExportSalesPoint()
    {
        Assert.SkipUnless(int.TryParse(Get(ExportSalesPointVariable), out _), $"Set {ExportSalesPointVariable} (a homologacion export sales point) to run.");
        return int.Parse(Get(ExportSalesPointVariable)!, System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string? Get(string name) => Environment.GetEnvironmentVariable(name);
}
