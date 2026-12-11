using System.Collections;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Facturas.Net.Cli;

/// <summary>
/// Todo lo que la CLI toca fuera de sí misma. Se inyecta para que los tests corran sin red, sin terminal y sin portapapeles reales.
/// El entorno sale siempre de acá: nunca se lee <see cref="Environment"/> directamente.
/// </summary>
internal sealed record CliIo
{
    /// <summary>Salida estándar.</summary>
    public required TextWriter Stdout { get; init; }

    /// <summary>Salida de errores.</summary>
    public required TextWriter Stderr { get; init; }

    /// <summary>Entrada estándar.</summary>
    public required TextReader Stdin { get; init; }

    /// <summary>Si stdin es una terminal; sin terminal, todo dato que falte tiene que venir por flag.</summary>
    public bool StdinIsTerminal { get; init; }

    /// <summary>Si stdout es una terminal; decide el color.</summary>
    public bool StdoutIsTerminal { get; init; }

    /// <summary>Si stderr es una terminal; decide el color de la ayuda que sale por ahí.</summary>
    public bool StderrIsTerminal { get; init; }

    /// <summary>Variables de entorno.</summary>
    public required Dictionary<string, string?> Env { get; init; }

    /// <summary>Directorio de trabajo, contra el que se resuelven los <c>--dir</c> relativos.</summary>
    public required string Cwd { get; init; }

    /// <summary>Directorio base de la caché: el ticket de WSAA vive entre corridas en <c>facturas-cli</c> dentro de este directorio. No guarda nada más.</summary>
    public required string CacheDir { get; init; }

    /// <summary>Reloj.</summary>
    public required TimeProvider Time { get; init; }

    /// <summary>Copia texto al portapapeles y dice si llegó. Un <c>false</c> nunca es un error.</summary>
    public required Func<string, CancellationToken, Task<bool>> CopyToClipboard { get; init; }

    /// <summary>Fábrica del cliente de ARCA con la caché de tickets que se le pasa (la usan <c>check</c> e <c>issue</c>).</summary>
    public required Func<ArcaOptions, ITokenCache?, ArcaClient> CreateClient { get; init; }

    /// <summary>Fábrica del cliente de WSAA con la caché de tickets que se le pasa (la usa <c>check</c>).</summary>
    public required Func<ArcaOptions, ITokenCache, WsaaClient> CreateAuth { get; init; }

    // Una sola fábrica para todo el proceso: sin DI de la aplicación, la arma el propio contenedor de Microsoft.Extensions.Http.
    private static readonly Lazy<IHttpClientFactory> _http = new(() =>
        new ServiceCollection().AddHttpClient().BuildServiceProvider().GetRequiredService<IHttpClientFactory>());

    /// <summary>El mundo real: consola, entorno del proceso y el SDK.</summary>
    public static CliIo System()
    {
        Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        var env = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            env[(string)entry.Key] = entry.Value as string;
        }

        return new CliIo
        {
            Stdout = Console.Out,
            Stderr = Console.Error,
            Stdin = Console.In,
            StdinIsTerminal = !Console.IsInputRedirected,
            StdoutIsTerminal = !Console.IsOutputRedirected,
            StderrIsTerminal = !Console.IsErrorRedirected,
            Env = env,
            Cwd = Environment.CurrentDirectory,
            CacheDir = Path.GetTempPath(),
            Time = TimeProvider.System,
            CopyToClipboard = Clipboard.CopyAsync,
            CreateClient = (options, cache) => new ArcaClient(_http.Value, options, TimeProvider.System, tokenCache: cache),
            CreateAuth = (options, cache) => new WsaaClient(_http.Value, options, cache, TimeProvider.System, NullLogger<WsaaClient>.Instance),
        };
    }
}
