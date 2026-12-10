using System.Text.RegularExpressions;

namespace Facturas.Net.Internal;

/// <summary>Redacción de datos sensibles (<c>Token</c> y <c>Sign</c>) antes de exponer texto en errores y logs.</summary>
internal static partial class ArcaRedaction
{
    /// <summary>Largo máximo de cualquier vista previa de un cuerpo de respuesta.</summary>
    internal const int MaxPreviewLength = 4096;

    private const string Redacted = "[REDACTED]";

    // Los patrones literales retroceden de forma cuadrática ante muchos elementos sin cerrar (128 KB tardan ~8 s): el texto que se escanea se acota
    // de antemano. El resultado se trunca a MaxPreviewLength de todos modos, y un valor cortado por el tope queda sin cerrar y se redacta igual.
    private const int MaxScannedLength = 4 * MaxPreviewLength;

    /// <summary>Reemplaza el contenido de los elementos <c>Token</c> y <c>Sign</c> y trunca el resultado.</summary>
    /// <param name="value">Texto original.</param>
    /// <param name="maxLength">Largo máximo; nunca supera <see cref="MaxPreviewLength"/>.</param>
    /// <returns>El texto redactado y acotado.</returns>
    internal static string Redact(string value, int maxLength = MaxPreviewLength)
    {
        var bounded = value.Length > MaxScannedLength ? value[..MaxScannedLength] : value;
        var result = PairedElement().Replace(bounded, static m => $"<{m.Groups[1].Value}>{Redacted}</{m.Groups[1].Value}>");
        result = SelfClosingElement().Replace(result, static m => $"<{m.Groups[1].Value}>{Redacted}</{m.Groups[1].Value}>");
        result = UnterminatedElement().Replace(result, static m => $"<{m.Groups[1].Value}>{Redacted}");
        result = EscapedElement().Replace(result, static m => $"&lt;{m.Groups[1].Value}&gt;{Redacted}");
        var limit = Math.Clamp(maxLength, 0, MaxPreviewLength);
        return result.Length > limit ? result[..limit] : result;
    }

    [GeneratedRegex(@"<((?:[A-Za-z_][\w.-]*:)?(?:Token|Sign))\b[^>]*>[\s\S]*?</\1\s*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PairedElement();

    [GeneratedRegex(@"<((?:[A-Za-z_][\w.-]*:)?(?:Token|Sign))\b[^>]*/\s*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SelfClosingElement();

    // WSAA devuelve el ticket escapado dentro de loginCmsReturn (&lt;token&gt;...&lt;/token&gt;); ese texto también llega a las vistas previas.
    // Un solo patrón sin retroceso: la etiqueta de apertura y el valor hasta el próximo &lt; (o el fin) se consumen en bucles atómicos, así que
    // cada posición de inicio recorre como mucho hasta el próximo &lt;. La etiqueta de cierre, si existe, queda intacta.
    [GeneratedRegex(@"&lt;((?:[A-Za-z_][\w.-]*:)?(?:Token|Sign))\b(?>(?:(?!&[lg]t;)[\s\S])*)&gt;(?>(?:(?!&lt;)[\s\S])*)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex EscapedElement();

    [GeneratedRegex(@"<((?:[A-Za-z_][\w.-]*:)?(?:Token|Sign))\b[^>]*>[^<]*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UnterminatedElement();
}
