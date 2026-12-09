using System.Text.RegularExpressions;

namespace Facturas.Net.Cli;

/// <summary>
/// Validación de CUIT de la CLI, para nombrar un número mal escrito como "mal" y no como "faltante".
/// El SDK es más laxo: solo pide once dígitos y es ARCA quien decide si el CUIT existe.
/// </summary>
internal static partial class TaxIdRules
{
    /// <summary>Qué hacer con un CUIT rechazado: una línea, igual en todos lados.</summary>
    public const string Fix = "Son 11 dígitos y el último es el verificador; podés escribirlo con guiones.";

    private const int TaxIdLength = 11;
    private const int Modulus = 11;

    /// <summary>Los pesos que ARCA aplica a los primeros diez dígitos, en orden.</summary>
    private static readonly int[] _checkDigitWeights = [5, 4, 3, 2, 7, 6, 5, 4, 3, 2];

    [GeneratedRegex(@"[\s.\-]")]
    private static partial Regex Separators();

    [GeneratedRegex("^[0-9]*$")]
    private static partial Regex OnlyDigits();

    /// <summary>Saca los separadores que la gente escribe: <c>20-12345678-6</c> y <c>20 12345678 6</c>.</summary>
    public static string Normalize(string raw) => Separators().Replace(raw.Trim(), "");

    /// <summary>Por qué este CUIT no sirve, o <c>null</c> si está bien formado.</summary>
    public static string? DescribeProblem(string raw)
    {
        var digits = Normalize(raw);
        if (!OnlyDigits().IsMatch(digits))
        {
            return $"CUIT inválido: {raw.Trim()} tiene caracteres que no son dígitos.";
        }

        if (digits.Length != TaxIdLength)
        {
            var plural = digits.Length == 1 ? "dígito" : "dígitos";
            return $"CUIT inválido: {digits} tiene {digits.Length} {plural} y necesita {TaxIdLength}.";
        }

        return HasValidCheckDigit(digits) ? null : $"CUIT inválido: {digits} no pasa el dígito verificador.";
    }

    /// <summary>True si el CUIT está bien formado. No dice nada sobre si existe en ARCA.</summary>
    public static bool IsValid(string raw) => DescribeProblem(raw) is null;

    /// <summary>
    /// Módulo 11: los primeros diez dígitos ponderados y el verificador es <c>11 - (suma % 11)</c>; resto 0 da 0.
    /// Resto 1 pediría un 10, que no es un dígito: ARCA emite esos números con el prefijo 23, así que ningún CUIT real lo tiene.
    /// </summary>
    private static bool HasValidCheckDigit(string digits)
    {
        var sum = 0;
        for (var i = 0; i < _checkDigitWeights.Length; i++)
        {
            sum += _checkDigitWeights[i] * (digits[i] - '0');
        }

        var remainder = sum % Modulus;
        if (remainder == 1)
        {
            return false;
        }

        var expected = remainder == 0 ? 0 : Modulus - remainder;
        return expected == digits[TaxIdLength - 1] - '0';
    }
}
