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
/// El detalle de línea de WSMTXCA (descripción, cantidad, precio) no forma parte de este tipo.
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
