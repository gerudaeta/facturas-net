using System.Text;
using System.Text.RegularExpressions;

namespace Facturas.Net.Internal;

/// <summary>Redacción de datos sensibles (<c>Token</c> y <c>Sign</c>) antes de exponer texto en errores y logs.</summary>
internal static partial class ArcaRedaction
{
    /// <summary>Largo máximo de cualquier vista previa de un cuerpo de respuesta.</summary>
    internal const int MaxPreviewLength = 4096;

    private const string Redacted = "[REDACTED]";

    // El texto que se escanea se acota de antemano: una etiqueta de apertura sin '>' se recorre hasta el final desde cada inicio, y eso crece de forma
    // cuadrática con el cuerpo. El resultado se trunca a MaxPreviewLength de todos modos, y un valor cortado por el tope queda sin cerrar y se redacta igual.
    private const int MaxScannedLength = 4 * MaxPreviewLength;

    /// <summary>Reemplaza el contenido de los elementos <c>Token</c> y <c>Sign</c> y trunca el resultado.</summary>
    /// <param name="value">Texto original.</param>
    /// <param name="maxLength">Largo máximo; nunca supera <see cref="MaxPreviewLength"/>.</param>
    /// <returns>El texto redactado y acotado.</returns>
    internal static string Redact(string value, int maxLength = MaxPreviewLength)
    {
        var bounded = value.Length > MaxScannedLength ? value[..MaxScannedLength] : value;
        var result = RedactPairedElements(bounded);
        result = SelfClosingElement().Replace(result, static m => $"<{m.Groups[1].Value}>{Redacted}</{m.Groups[1].Value}>");
        result = UnterminatedElement().Replace(result, static m => $"<{m.Groups[1].Value}>{Redacted}");
        result = EscapedElement().Replace(result, static m => $"&lt;{m.Groups[1].Value}&gt;{Redacted}");
        var limit = Math.Clamp(maxLength, 0, MaxPreviewLength);
        return result.Length > limit ? result[..limit] : result;
    }

    // Reemplaza cada elemento desde su apertura hasta el primer cierre con su mismo nombre, de izquierda a derecha, aunque el valor contenga marcado.
    // No es un solo patrón (<x>[\s\S]*?</\1>) por dos motivos: recorre el resto del texto por cada apertura sin cierre (16 KB de aperturas sin cerrar
    // tardaban ~130 ms) y el generador no compila una referencia inversa que ignora mayúsculas, así que corría en el intérprete. Acá los cierres se
    // indexan una sola vez por nombre: una apertura sin cierre cuesta una búsqueda.
    private static string RedactPairedElements(string text)
    {
        Dictionary<string, Queue<Match>>? closings = null;
        for (var closing = ClosingTag().Match(text); closing.Success; closing = closing.NextMatch())
        {
            closings ??= [];
            var key = NameKey(closing.Groups[1].Value);
            if (!closings.TryGetValue(key, out var sameName))
            {
                closings[key] = sameName = new Queue<Match>();
            }

            sameName.Enqueue(closing);
        }

        if (closings is null)
        {
            return text;
        }

        var result = new StringBuilder(text.Length);
        var copied = 0;
        var opening = OpeningTag().Match(text);
        while (opening.Success)
        {
            var name = opening.Groups[1].Value;
            var valueStart = opening.Index + opening.Length;
            var closing = FirstClosingFrom(closings, name, valueStart);
            var colon = name.IndexOf(':');
            if (closing is null && colon > 0)
            {
                // "<Token:Sign>" sin "</Token:Sign>" también se lee como el elemento Token: el prefijo solo tiene cierres si es Token o Sign.
                name = name[..colon];
                closing = FirstClosingFrom(closings, name, valueStart);
            }

            if (closing is not null)
            {
                result.Append(text, copied, opening.Index - copied).Append($"<{name}>{Redacted}</{name}>");
                copied = closing.Index + closing.Length;
                opening = OpeningTag().Match(text, copied);
            }
            else
            {
                opening = OpeningTag().Match(text, opening.Index + 1);
            }
        }

        return result.Append(text, copied, text.Length - copied).ToString();
    }

    // Las aperturas se visitan de izquierda a derecha: un cierre que quedó antes de una apertura tampoco sirve para las siguientes y se descarta.
    private static Match? FirstClosingFrom(Dictionary<string, Queue<Match>> closings, string name, int start)
    {
        if (!closings.TryGetValue(NameKey(name), out var sameName))
        {
            return null;
        }

        while (sameName.TryPeek(out var closing))
        {
            if (closing.Index >= start)
            {
                return closing;
            }

            sameName.Dequeue();
        }

        return null;
    }

    // Apertura y cierre llevan el mismo nombre si coinciden carácter a carácter en minúscula invariante.
    private static string NameKey(string name) => name.ToLowerInvariant();

    [GeneratedRegex(@"<((?:[A-Za-z_][\w.-]*:)?(?:Token|Sign))\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OpeningTag();

    [GeneratedRegex(@"</((?:[A-Za-z_][\w.-]*:)?(?:Token|Sign))\s*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ClosingTag();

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
