using AwesomeAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Facturas.Net.Extensions.DependencyInjection.Tests;

public class AddArcaClientTests
{
    private const string EarlierCertificate = "-----BEGIN CERTIFICATE-----\nBBBB\n-----END CERTIFICATE-----";
    private const string EarlierKey = "-----BEGIN PRIVATE KEY-----\nBBBB\n-----END PRIVATE KEY-----";

    private static Dictionary<string, string?> ValidSettings() => new()
    {
        [ArcaEnvironmentVariables.TaxId] = "20000000001",
        [ArcaEnvironmentVariables.Environment] = "test",
        [ArcaEnvironmentVariables.CertificatePem] = "-----BEGIN CERTIFICATE-----\nAAAA\n-----END CERTIFICATE-----",
        [ArcaEnvironmentVariables.PrivateKeyPem] = "-----BEGIN PRIVATE KEY-----\nAAAA\n-----END PRIVATE KEY-----",
    };

    private static ServiceProvider Build(Dictionary<string, string?>? settings, Action<ArcaOptions>? configure = null, Action<IServiceCollection>? extra = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(settings ?? []).Build());
        extra?.Invoke(services);
        services.AddArcaClient(configure);
        return services.BuildServiceProvider();
    }

    [Fact]
    public void BindsArcaKeysFromConfiguration()
    {
        using var provider = Build(ValidSettings());

        var options = provider.GetRequiredService<IOptions<ArcaOptions>>().Value;

        options.TaxId.Should().Be("20000000001");
        options.Environment.Should().Be(ArcaEnvironment.Test);
        options.CertificatePem.Should().StartWith("-----BEGIN CERTIFICATE-----");
    }

    [Fact]
    public void ActionOverridesConfiguration()
    {
        using var provider = Build(ValidSettings(), o => o.Environment = ArcaEnvironment.Production);

        provider.GetRequiredService<IOptions<ArcaOptions>>().Value.Environment.Should().Be(ArcaEnvironment.Production);
    }

    [Fact]
    public void EarlierConfigureSurvivesWhenConfigurationHasNoArcaKeys()
    {
        using var provider = Build(
            [],
            extra: s => s.Configure<ArcaOptions>(o =>
            {
                o.TaxId = "20999999990";
                o.Environment = ArcaEnvironment.Production;
                o.CertificatePem = EarlierCertificate;
                o.PrivateKeyPem = EarlierKey;
            }));

        var options = provider.GetRequiredService<IOptions<ArcaOptions>>().Value;

        options.TaxId.Should().Be("20999999990");
        options.Environment.Should().Be(ArcaEnvironment.Production);
        options.CertificatePem.Should().Be(EarlierCertificate);
        options.PrivateKeyPem.Should().Be(EarlierKey);
    }

    [Fact]
    public void ArcaKeyPresentInConfigurationOverridesAnEarlierConfigure()
    {
        var settings = new Dictionary<string, string?> { [ArcaEnvironmentVariables.TaxId] = "20000000001" };
        using var provider = Build(
            settings,
            extra: s => s.Configure<ArcaOptions>(o =>
            {
                o.TaxId = "20999999990";
                o.Environment = ArcaEnvironment.Production;
                o.CertificatePem = EarlierCertificate;
                o.PrivateKeyPem = EarlierKey;
            }));

        var options = provider.GetRequiredService<IOptions<ArcaOptions>>().Value;

        options.TaxId.Should().Be("20000000001");
        options.Environment.Should().Be(ArcaEnvironment.Production);
    }

    [Fact]
    public void ConfigureCallbackWinsOverConfigurationAndEarlierConfigure()
    {
        using var provider = Build(
            ValidSettings(),
            o => o.TaxId = "20111111112",
            s => s.Configure<ArcaOptions>(o => o.TaxId = "20999999990"));

        provider.GetRequiredService<IOptions<ArcaOptions>>().Value.TaxId.Should().Be("20111111112");
    }

    [Fact]
    public void ActionCanSupplyWhatConfigurationLacks()
    {
        var settings = ValidSettings();
        settings.Remove(ArcaEnvironmentVariables.Environment);

        using var provider = Build(settings, o => o.Environment = ArcaEnvironment.Test);

        provider.GetRequiredService<ArcaClient>().Should().NotBeNull();
    }

    [Fact]
    public async Task InvalidConfigurationFailsAtStartup()
    {
        var settings = ValidSettings();
        settings[ArcaEnvironmentVariables.TaxId] = "123";
        using var provider = Build(settings);

        Func<Task> act = async () => await provider.GetRequiredService<IAsyncStartupValidator>().ValidateAsync(TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<Exception>().WithMessage("*taxId*");
    }

    [Fact]
    public async Task MissingEnvironmentFailsAtStartup()
    {
        var settings = ValidSettings();
        settings.Remove(ArcaEnvironmentVariables.Environment);
        using var provider = Build(settings);

        Func<Task> act = async () => await provider.GetRequiredService<IAsyncStartupValidator>().ValidateAsync(TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<Exception>();
    }

    [Fact]
    public void ResolvesArcaClient()
    {
        using var provider = Build(ValidSettings());

        var client = provider.GetRequiredService<ArcaClient>();

        client.Wsfe.Should().NotBeNull();
    }

    [Fact]
    public void ArcaClientIsSingleton()
    {
        using var provider = Build(ValidSettings());

        using var scope = provider.CreateScope();
        scope.ServiceProvider.GetRequiredService<ArcaClient>().Should().BeSameAs(provider.GetRequiredService<ArcaClient>());
    }

    [Fact]
    public void HonoursUserRegisteredCacheStoreAndTime()
    {
        var cache = new InMemoryTokenCache();
        var store = new InMemoryIdempotencyStore();
        using var provider = Build(ValidSettings(), extra: s =>
        {
            s.AddSingleton<ITokenCache>(cache);
            s.AddSingleton<IIdempotencyStore>(store);
        });

        provider.GetRequiredService<ITokenCache>().Should().BeSameAs(cache);
        provider.GetRequiredService<IIdempotencyStore>().Should().BeSameAs(store);
        provider.GetRequiredService<ArcaClient>().Should().NotBeNull();
    }

    [Fact]
    public void RegistersDefaults()
    {
        using var provider = Build(ValidSettings());

        provider.GetRequiredService<TimeProvider>().Should().BeSameAs(TimeProvider.System);
        provider.GetRequiredService<ITokenCache>().Should().BeOfType<InMemoryTokenCache>();
        provider.GetService<IIdempotencyStore>().Should().BeNull();
    }

    [Fact]
    public void ReturnsBuilderForThePrimaryHandler()
    {
        var services = new ServiceCollection();
        services.AddArcaClient().Should().BeAssignableTo<IHttpClientBuilder>();
    }
}
