using System.Globalization;

namespace Facturas.Net.Internal;

/// <summary>
/// Aritmética exacta de dinero para ARCA: centavos <see cref="long"/> y <see cref="decimal"/>, nunca <see cref="double"/>.
/// Los productos intermedios usan <see cref="Int128"/> (el equivalente a los <c>bigint</c> del SDK original).
/// </summary>
internal static class ArcaDecimal
{
    /// <summary>Máximo de un importe de ARCA: 13 enteros y 2 decimales, en centavos.</summary>
    internal const long MaxAmount = 999_999_999_999_999L;

    private const long MaxExchangeRateScaled = 9_999_999_999L; // MonCotiz: 4 enteros y 6 decimales
    private const long MaxPercentageHundredths = 99_999L; // Tributo.Alic: 3 enteros y 2 decimales
    private const int ExchangeRateDecimals = 6;
    private const int ExchangeRateIntegerDigits = 4;
    private const decimal CentsPerUnit = 100m;
    private const decimal ExchangeRateScale = 1_000_000m;
    private const int BasisPointsDenominator = 10_000;

    /// <summary>Centavos a unidad mayor, con exactamente 2 decimales de escala.</summary>
    internal static decimal CentsToMajor(long cents) => cents / CentsPerUnit;

    /// <summary>Unidad mayor a centavos, exacto: rechaza negativos, más de 2 decimales y el exceso del límite de ARCA.</summary>
    internal static long MajorToCents(decimal value, string field)
    {
        const string expected = "a finite non-negative amount with at most 2 decimal places";
        if (value < 0)
        {
            throw ValidationErrors.InvalidAmount($"{field} must be {expected}.", field, expected);
        }

        if (value > decimal.MaxValue / CentsPerUnit)
        {
            throw LimitExceeded(field, expected);
        }

        var scaled = value * CentsPerUnit;
        if (scaled != decimal.Truncate(scaled))
        {
            throw new ArcaValidationException(
                ArcaValidationCodes.AmountPrecision, $"{field} has more precision than its ARCA field allows.", field, expected);
        }

        return scaled > MaxAmount ? throw LimitExceeded(field, expected) : (long)scaled;
    }

    /// <summary>Valida un importe en centavos: no negativo y dentro del límite de ARCA.</summary>
    internal static long AssertAmount(long cents, string field)
    {
        if (cents < 0)
        {
            throw ValidationErrors.InvalidAmount(
                $"{field} must be a non-negative safe integer in currency minor units.",
                field,
                "a non-negative safe integer in currency minor units");
        }

        return cents > MaxAmount ? throw AmountLimit(field) : cents;
    }

    /// <summary>Convierte un resultado intermedio a centavos, o falla si excede el límite de ARCA.</summary>
    internal static long FitAmount(Int128 cents, string field) =>
        cents < 0 || cents > MaxAmount ? throw AmountLimit(field) : (long)cents;

    /// <summary>Valida una alícuota de tributo (<c>Alic</c>): no negativa, hasta 2 decimales y 3 enteros.</summary>
    internal static decimal NormalizePercentage(decimal value, string field)
    {
        const string expected = "a finite non-negative percentage with at most 2 decimal places";
        if (value < 0)
        {
            throw ValidationErrors.InvalidAmount($"{field} must be {expected}.", field, expected);
        }

        if (value > decimal.MaxValue / CentsPerUnit)
        {
            throw LimitExceeded(field, expected);
        }

        var scaled = value * CentsPerUnit;
        if (scaled != decimal.Truncate(scaled))
        {
            throw new ArcaValidationException(
                ArcaValidationCodes.AmountPrecision, $"{field} has more precision than its ARCA field allows.", field, expected);
        }

        return scaled > MaxPercentageHundredths ? throw LimitExceeded(field, expected) : value;
    }

    /// <summary>Valida una cotización: positiva, hasta 4 enteros y 6 decimales.</summary>
    internal static decimal NormalizeExchangeRate(decimal value, string field)
    {
        if (value <= 0 || value > MaxExchangeRateScaled / ExchangeRateScale)
        {
            throw InvalidExchangeRate(field);
        }

        var scaled = value * ExchangeRateScale;
        return scaled == decimal.Truncate(scaled) ? value : throw InvalidExchangeRate(field);
    }

    /// <summary>Interpreta una cotización textual estricta (<c>^(0|[1-9]\d{0,3})(\.\d{1,6})?$</c>, positiva).</summary>
    internal static decimal ParseExchangeRate(string? text, string field)
    {
        if (string.IsNullOrEmpty(text))
        {
            throw InvalidExchangeRate(field);
        }

        var dot = text.IndexOf('.');
        var integerPart = dot < 0 ? text : text[..dot];
        var fractionPart = dot < 0 ? string.Empty : text[(dot + 1)..];
        var wellFormed =
            integerPart.Length is >= 1 and <= ExchangeRateIntegerDigits
            && integerPart.All(char.IsAsciiDigit)
            && (integerPart.Length == 1 || integerPart[0] != '0')
            && (dot < 0 || fractionPart.Length is >= 1 and <= ExchangeRateDecimals)
            && fractionPart.All(char.IsAsciiDigit);
        if (!wellFormed)
        {
            throw InvalidExchangeRate(field);
        }

        var value = decimal.Parse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
        return NormalizeExchangeRate(value, field);
    }

    /// <summary>Cotización en su forma canónica (sin ceros finales).</summary>
    internal static string FormatExchangeRate(decimal value) => value.ToString(WsfeRequestBuilder.RateFormat, CultureInfo.InvariantCulture);

    /// <summary>Puntos básicos (1 % = 100) de una alícuota con porcentaje; <see cref="VatRate.Exempt"/>, <see cref="VatRate.Untaxed"/> y los valores no definidos no tienen.</summary>
    internal static bool TryGetBasisPoints(VatRate rate, out int basisPoints)
    {
        basisPoints = rate switch
        {
            VatRate.Zero => 0,
            VatRate.TwoAndHalf => 250,
            VatRate.Five => 500,
            VatRate.TenAndHalf => 1050,
            VatRate.TwentyOne => 2100,
            VatRate.TwentySeven => 2700,
            _ => -1,
        };
        return basisPoints >= 0;
    }

    /// <summary>IVA de una base imponible en centavos, redondeado half-even.</summary>
    internal static long CalculateVat(long taxableCents, VatRate rate, string field)
    {
        if (!TryGetBasisPoints(rate, out var basisPoints))
        {
            throw new ArcaValidationException(
                ArcaValidationCodes.InvalidValue,
                $"{field} is not a supported VAT rate.",
                field,
                "one of 0, 2.5, 5, 10.5, 21, or 27");
        }

        return (long)RoundHalfEven((Int128)taxableCents * basisPoints, BasisPointsDenominator);
    }

    /// <summary>
    /// Divide dos enteros y redondea al entero más cercano; un empate exacto va al vecino par ("Round Half Even" del manual de WSFE).
    /// </summary>
    internal static Int128 RoundHalfEven(Int128 numerator, Int128 denominator)
    {
        if (numerator < 0 || denominator <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(numerator), "RoundHalfEven requires a non-negative numerator and a positive denominator.");
        }

        var quotient = numerator / denominator;
        var doubledRemainder = numerator % denominator * 2;
        if (doubledRemainder > denominator)
        {
            return quotient + 1;
        }

        if (doubledRemainder < denominator)
        {
            return quotient;
        }

        return quotient % 2 == 0 ? quotient : quotient + 1;
    }

    /// <summary>
    /// Tolerancia de ARCA: diferencia absoluta de hasta <c>max(1, allowance)</c> centavos o, si no, de hasta 0,01 % del valor esperado.
    /// </summary>
    internal static bool IsWithinTolerance(long actual, long expected, long absoluteCentAllowance = 1)
    {
        var difference = Int128.Abs((Int128)actual - expected);
        if (difference <= Math.Max(1, absoluteCentAllowance))
        {
            return true;
        }

        var comparisonBase = Int128.Abs(expected);
        return comparisonBase > 0 && difference * BasisPointsDenominator <= comparisonBase;
    }

    private static ArcaValidationException AmountLimit(string field) =>
        ValidationErrors.InvalidAmount(
            $"{field} exceeds the WSFE amount limit.", field, "at most 13 integer digits and 2 decimal places");

    private static ArcaValidationException LimitExceeded(string field, string expected) =>
        ValidationErrors.InvalidAmount($"{field} exceeds the ARCA field limit.", field, expected);

    private static ArcaValidationException InvalidExchangeRate(string field) =>
        new(
            ArcaValidationCodes.InvalidExchangeRate,
            $"{field} must be a positive decimal with at most 4 integer and 6 fractional digits.",
            field,
            "a positive decimal with up to 4 integer and 6 fractional digits");
}
