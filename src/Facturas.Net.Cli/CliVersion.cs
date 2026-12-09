using System.Reflection;

namespace Facturas.Net.Cli;

/// <summary>La versión publicada de la CLI, leída del ensamblado.</summary>
internal static class CliVersion
{
    private const string Fallback = "0.0.0";

    /// <summary>Versión informativa del ensamblado, sin los metadatos de build (<c>+commit</c>).</summary>
    public static string Read()
    {
        var informational = typeof(CliVersion).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (string.IsNullOrWhiteSpace(informational))
        {
            return Fallback;
        }

        var plus = informational.IndexOf('+', StringComparison.Ordinal);
        return plus < 0 ? informational : informational[..plus];
    }
}
