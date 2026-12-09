namespace Facturas.Net;

/// <summary>Cómo interpreta el SDK el importe de un <see cref="LineItem"/>.</summary>
public enum LineItemKind
{
    /// <summary>El importe es neto de IVA; el IVA se suma.</summary>
    Net = 1,

    /// <summary>El importe ya incluye IVA; el IVA se descuenta.</summary>
    Gross = 2,

    /// <summary>Importe simple, sin IVA discriminado; es lo que usan los emisores que no son responsables inscriptos.</summary>
    Plain = 3,
}

/// <summary>
/// Ítem de un comprobante, en centavos. Se crea con <see cref="NetWithVat"/>, <see cref="GrossWithVat"/> o <see cref="Plain"/>.
/// El detalle de línea (<see cref="Description"/>, <see cref="Quantity"/>, <see cref="Unit"/>, <see cref="UnitPrice"/> y siguientes) se agrega con
/// <c>with</c>; WSMTXCA lo exige en todas las líneas y WSFE lo ignora.
/// </summary>
public sealed record LineItem
{
    private LineItem(LineItemKind kind, long amount, VatRate? vat)
    {
        Kind = kind;
        Amount = amount;
        Vat = vat;
    }

    /// <summary>Cómo se interpreta <see cref="Amount"/>.</summary>
    public LineItemKind Kind { get; }

    /// <summary>Importe en centavos.</summary>
    public long Amount { get; }

    /// <summary>Alícuota; es <see langword="null"/> solo en un ítem <see cref="LineItemKind.Plain"/>.</summary>
    public VatRate? Vat { get; }

    /// <summary>Descripción de la línea; obligatoria en WSMTXCA.</summary>
    public string? Description { get; init; }

    /// <summary>Cantidad, mayor que cero; obligatoria en WSMTXCA.</summary>
    public decimal? Quantity { get; init; }

    /// <summary>Código de unidad de medida de ARCA (no negativo); obligatorio en WSMTXCA.</summary>
    public int? Unit { get; init; }

    /// <summary>Precio unitario en unidades mayores, con hasta 6 decimales (la única excepción a "dinero en centavos"); obligatorio en WSMTXCA.</summary>
    public decimal? UnitPrice { get; init; }

    /// <summary>Bonificación de la línea, en centavos; si es <see langword="null"/> se toma 0.</summary>
    public long? Discount { get; init; }

    /// <summary>Código propio del producto, de hasta 50 caracteres.</summary>
    public string? Code { get; init; }

    /// <summary>GTIN del producto o uno de <see cref="WsmtxcaGenericCodes"/>; obligatorio en WSMTXCA salvo con unidad 97 o 99, y siempre junto con <see cref="MatrixUnits"/>.</summary>
    public string? MatrixCode { get; init; }

    /// <summary>Unidades enteras de <see cref="MatrixCode"/>, de 1 a 999999.</summary>
    public int? MatrixUnits { get; init; }

    /// <summary>Ítem con importe neto de IVA, para responsables inscriptos (clases A y B).</summary>
    /// <param name="net">Neto en centavos.</param>
    /// <param name="vat">Alícuota o condición de exento / no gravado.</param>
    public static LineItem NetWithVat(long net, VatRate vat) => new(LineItemKind.Net, net, vat);

    /// <summary>Ítem con importe final que incluye el IVA, para responsables inscriptos (clases A y B).</summary>
    /// <param name="gross">Importe con IVA incluido, en centavos.</param>
    /// <param name="vat">Alícuota o condición de exento / no gravado.</param>
    public static LineItem GrossWithVat(long gross, VatRate vat) => new(LineItemKind.Gross, gross, vat);

    /// <summary>Ítem con importe simple, para emisores que no discriminan IVA (clase C).</summary>
    /// <param name="amount">Importe en centavos.</param>
    public static LineItem Plain(long amount) => new(LineItemKind.Plain, amount, null);
}
