using System.Text.RegularExpressions;

namespace Facturas.Net.Internal;

/// <summary>Redacción de datos sensibles (<c>Token</c> y <c>Sign</c>) antes de exponer texto en errores y logs.</summary>
internal static partial class ArcaRedaction
{
    /// <summary>Largo máximo de cualquier vista previa de un cuerpo de respuesta.</summary>
    internal const int MaxPreviewLength = 4096;

    private const string Redacted = "[REDACTED]";

    /// <summary>Reemplaza el contenido de los elementos <c>Token</c> y <c>Sign</c> y trunca el resultado.</summary>
    /// <param name="value">Texto original.</param>
    /// <param name="maxLength">Largo máximo; nunca supera <see cref="MaxPreviewLength"/>.</param>
    /// <returns>El texto redactado y acotado.</returns>
    internal static string Redact(string value, int maxLength = MaxPreviewLength)
    {
        var result = PairedElement().Replace(value, static m => $"<{m.Groups[1].Value}>{Redacted}</{m.Groups[1].Value}>");
        result = SelfClosingElement().Replace(result, static m => $"<{m.Groups[1].Value}>{Redacted}</{m.Groups[1].Value}>");
        result = UnterminatedElement().Replace(result, static m => $"<{m.Groups[1].Value}>{Redacted}");
        var limit = Math.Clamp(maxLength, 0, MaxPreviewLength);
        return result.Length > limit ? result[..limit] : result;
    }

    [GeneratedRegex(@"<((?:[A-Za-z_][\w.-]*:)?(?:Token|Sign))\b[^>]*>[\s\S]*?</\1\s*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PairedElement();

    [GeneratedRegex(@"<((?:[A-Za-z_][\w.-]*:)?(?:Token|Sign))\b[^>]*/\s*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SelfClosingElement();

    [GeneratedRegex(@"<((?:[A-Za-z_][\w.-]*:)?(?:Token|Sign))\b[^>]*>[^<]*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UnterminatedElement();
}
