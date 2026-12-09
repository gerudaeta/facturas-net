using System.Globalization;
using System.Text.RegularExpressions;

namespace Facturas.Net.Cli;

/// <summary>
/// El <c>PtoVta</c> de WSFE es un entero de 1 a 99999. Lo que un número apenas empieza —<c>3foo</c>, <c>3.5</c>, <c>1e2</c>—
/// es un error de tipeo, no un punto de venta: parsearlo trabajaría sobre uno distinto del que escribió la persona.
/// </summary>
internal static partial class SalesPoint
{
    private const int Min = 1;
    private const int Max = 99_999;

    [GeneratedRegex("^[0-9]+$")]
    private static partial Regex Digits();

    /// <summary>El punto de venta que nombra el texto, o <c>null</c> si no nombra ninguno.</summary>
    public static int? Parse(string value)
    {
        if (!Digits().IsMatch(value) || !int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed))
        {
            return null;
        }

        return parsed is >= Min and <= Max ? parsed : null;
    }

    /// <summary>Por qué ese texto no es un punto de venta, con las palabras de la CLI.</summary>
    public static string DescribeProblem(string value)
    {
        var reason = Digits().IsMatch(value)
            ? $"Tiene que estar entre {Min} y {Max}"
            : "Tiene que ser un número entero";
        return $"Punto de venta inválido: {value}. {reason}, por ejemplo --sales-point 3.";
    }
}
