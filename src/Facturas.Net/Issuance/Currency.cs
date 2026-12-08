namespace Facturas.Net;

/// <summary>Moneda de un comprobante, identificada por su id de ARCA (por ejemplo <c>PES</c> o <c>DOL</c>).</summary>
public sealed record Currency
{
    /// <summary>Id de ARCA del peso argentino.</summary>
    public const string PesoId = "PES";

    /// <summary>Id de ARCA del dólar estadounidense.</summary>
    public const string DollarId = "DOL";

    private const int IdLength = 3;

    private Currency(string id) => Id = id;

    /// <summary>Peso argentino (ARS, id <c>PES</c>).</summary>
    public static Currency Ars { get; } = new(PesoId);

    /// <summary>Dólar estadounidense (USD, id <c>DOL</c>). Exige cotización.</summary>
    public static Currency Usd { get; } = new(DollarId);

    /// <summary>Id de la moneda en ARCA.</summary>
    public string Id { get; }

    /// <summary>Indica si es el peso, cuya cotización es siempre 1.</summary>
    public bool IsPeso => Id == PesoId;

    /// <summary>Crea una moneda a partir de su id de ARCA, que exige cotización explícita salvo para el peso.</summary>
    /// <param name="id">Id de tres caracteres <c>A-Z</c> o <c>0-9</c>.</param>
    /// <exception cref="ArcaValidationException">El id no tiene el formato de ARCA.</exception>
    public static Currency FromId(string id)
    {
        if (id is not { Length: IdLength } || !id.All(c => c is (>= 'A' and <= 'Z') or (>= '0' and <= '9')))
        {
            throw new ArcaValidationException(
                ArcaValidationCodes.InvalidValue,
                "currency.id must be a three-character ARCA currency code.",
                "currency.id",
                "a three-character ARCA currency code");
        }

        return new Currency(id);
    }
}
