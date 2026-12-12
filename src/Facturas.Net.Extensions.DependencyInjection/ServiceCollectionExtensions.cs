using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Facturas.Net.Extensions.DependencyInjection;

/// <summary>Registro de <see cref="ArcaClient"/> en un contenedor de <c>Microsoft.Extensions.DependencyInjection</c>.</summary>
public static class ServiceCollectionExtensions
{
    /// <summary>Nombre del <see cref="HttpClient"/> con el que <see cref="ArcaClient"/> llama a ARCA.</summary>
    public const string HttpClientName = ArcaClient.HttpClientName;

    /// <summary>
    /// Registra <see cref="ArcaClient"/> y sus opciones. Las opciones salen de las claves <c>ARCA_*</c> de <see cref="IConfiguration"/>
    /// (<see cref="ArcaEnvironmentVariables"/>, sin binder por reflexión, compatible con AOT) y después de <paramref name="configure"/>, y se validan
    /// con <see cref="ArcaOptions.Validate()"/> al iniciar el host (<c>ValidateOnStart</c>): una configuración inválida lanza
    /// <see cref="ArcaConfigurationException"/> al arrancar y no en la primera factura.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Vida útil:</b> <see cref="ArcaClient"/> es <b>singleton</b>. La coalescencia de logins de WSAA (varios llamadores concurrentes comparten un
    /// único pedido de ticket) vive en la instancia del cliente, así que una instancia por scope o transitoria multiplicaría los logins y ARCA
    /// rechaza un ticket nuevo mientras el anterior sigue vigente. El cliente no retiene un <see cref="HttpClient"/>: pide uno a la
    /// <see cref="IHttpClientFactory"/> en cada request, así que la rotación de handlers de la fábrica renueva las conexiones aunque el cliente sea singleton.
    /// </para>
    /// <para>
    /// <b>Sin reintentos:</b> no se agrega ningún handler de reintentos ni de resiliencia. Todo SOAP es POST y las escrituras
    /// (<c>FECAESolicitar</c>, <c>autorizarComprobante</c>) nunca deben reenviarse solas; el SDK ya reintenta una vez las lecturas ante un ticket rechazado.
    /// </para>
    /// <para>
    /// <b>Por defecto:</b> <see cref="TimeProvider.System"/> y <see cref="InMemoryTokenCache"/> se registran con <c>TryAdd</c>, así que un registro previo
    /// del usuario gana. Un <see cref="IIdempotencyStore"/> registrado por el usuario se usa; si no hay, no se emite con clave de idempotencia.
    /// </para>
    /// </remarks>
    /// <param name="services">Colección de servicios.</param>
    /// <param name="configure">Ajustes que se aplican después de leer la configuración; opcional.</param>
    /// <returns>El constructor del <see cref="HttpClient"/> nombrado <see cref="HttpClientName"/>, para ajustar el handler primario, el proxy o agregar handlers.</returns>
    public static IHttpClientBuilder AddArcaClient(this IServiceCollection services, Action<ArcaOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddLogging();
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<ITokenCache, InMemoryTokenCache>();

        services.AddOptions<ArcaOptions>()
            .Configure<IServiceProvider>((options, provider) =>
            {
                var configuration = provider.GetService<IConfiguration>();
                if (configuration is not null)
                {
                    Apply(ArcaOptions.FromVariables(key => configuration[key]), options);
                }

                configure?.Invoke(options);
            })
            .Validate(options =>
            {
                options.Validate();
                return true;
            })
            .ValidateOnStart();

        services.TryAddSingleton(provider => new ArcaClient(
            provider.GetRequiredService<IHttpClientFactory>(),
            provider.GetRequiredService<IOptions<ArcaOptions>>().Value,
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<ILoggerFactory>(),
            provider.GetRequiredService<ITokenCache>(),
            provider.GetService<IIdempotencyStore>()));

        // El timeout de cada request lo fija el SDK (ArcaOptions.Timeout).
        return services.AddHttpClient(HttpClientName);
    }

    // Solo pisa lo que la configuración define: un valor vacío no debe borrar lo que ya configuró otro Configure<ArcaOptions>.
    private static void Apply(ArcaOptions source, ArcaOptions target)
    {
        if (!string.IsNullOrEmpty(source.TaxId))
        {
            target.TaxId = source.TaxId;
        }

        if (source.Environment is { } environment)
        {
            target.Environment = environment;
        }

        if (!string.IsNullOrEmpty(source.CertificatePem))
        {
            target.CertificatePem = source.CertificatePem;
        }

        if (!string.IsNullOrEmpty(source.PrivateKeyPem))
        {
            target.PrivateKeyPem = source.PrivateKeyPem;
        }
    }
}
