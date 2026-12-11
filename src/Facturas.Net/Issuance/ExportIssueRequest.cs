namespace Facturas.Net;

/// <summary>Receptor en el exterior. ARCA exige <see cref="TaxId"/>, <see cref="CountryTaxId"/> o ambos (regla 1580).</summary>
public sealed record ExportReceiver
{
    /// <summary>País de destino de ARCA, de <see cref="WsfexClient.GetCountriesAsync"/> (203 es Brasil), de 1 a 999.</summary>
    public required int Country { get; init; }

    /// <summary>Nombre del receptor, de hasta 200 caracteres.</summary>
    public required string Name { get; init; }

    /// <summary>Domicilio del receptor, de hasta 300 caracteres.</summary>
    public required string Address { get; init; }

    /// <summary>Identificación tributaria del receptor en su país, de hasta 50 caracteres.</summary>
    public string? TaxId { get; init; }

    /// <summary>CUIT de ARCA para el país del receptor (11 dígitos), de <see cref="WsfexClient.GetCountryTaxIdsAsync"/>.</summary>
    public string? CountryTaxId { get; init; }
}

/// <summary>
/// Línea exportada. Salvo en las unidades 0, 97 y 99, <see cref="Quantity"/> y <see cref="UnitPrice"/> son obligatorios y <see cref="Amount"/> debe
/// ser su producto menos <see cref="Discount"/>. El importe y la bonificación van en centavos; el importe solo es negativo en la unidad 99
/// (bonificación) o en la 97 (anticipo).
/// </summary>
public sealed record ExportItem
{
    /// <summary>Descripción, de hasta 4000 caracteres.</summary>
    public required string Description { get; init; }

    /// <summary>Unidad de medida de ARCA, de <see cref="WsfexClient.GetUnitsAsync"/>, de 0 a 99.</summary>
    public required int Unit { get; init; }

    /// <summary>Importe de la línea en centavos.</summary>
    public required long Amount { get; init; }

    /// <summary>Cantidad, positiva, con hasta 12 enteros y 6 decimales. No lleva en las unidades 0, 97 y 99.</summary>
    public decimal? Quantity { get; init; }

    /// <summary>Precio unitario en unidades mayores (la excepción a "dinero en centavos"), con hasta 12 enteros y 6 decimales. No lleva en las unidades 0, 97 y 99.</summary>
    public decimal? UnitPrice { get; init; }

    /// <summary>Bonificación de la línea, en centavos; si es <see langword="null"/> se toma 0.</summary>
    public long? Discount { get; init; }

    /// <summary>Código propio del producto, de hasta 50 caracteres.</summary>
    public string? Code { get; init; }
}

/// <summary>
/// Pedido de una factura E. ARCA la autoriza por WSFEX, nunca por WSFE. La condición del emisor no cambia la clase, así que no hay
/// <c>Issuer</c>. Todos los importes van en centavos.
/// </summary>
public sealed record ExportIssueRequest
{
    /// <summary>Punto de venta, de 1 a 99998.</summary>
    public required int SalesPoint { get; init; }

    /// <summary>Receptor en el exterior.</summary>
    public required ExportReceiver To { get; init; }

    /// <summary>Qué se exporta: <see cref="ExportOfGoods"/>, <see cref="ExportOfServices"/> o <see cref="ExportOfOther"/>.</summary>
    public required ExportScope Export { get; init; }

    /// <summary>Líneas, de 1 a 9999.</summary>
    public required IReadOnlyList<ExportItem> Items { get; init; }

    /// <summary>Forma de pago (<c>Forma_pago</c>), por ejemplo "Transferencia bancaria"; hasta 50 caracteres.</summary>
    public required string PaymentTerms { get; init; }

    /// <summary>Total revisado en centavos; si se informa debe ser la suma de <see cref="Items"/>.</summary>
    public long? Total { get; init; }

    /// <summary>Fecha del comprobante; por defecto, hoy en <c>America/Argentina/Buenos_Aires</c>.</summary>
    public DateOnly? Date { get; init; }

    /// <summary>Moneda; por defecto pesos.</summary>
    public Currency Currency { get; init; } = Currency.Ars;

    /// <summary>Cotización en pesos por unidad; obligatoria salvo en pesos, donde debe ser 1. ARCA la compara con la suya.</summary>
    public decimal? ExchangeRate { get; init; }

    /// <summary>El receptor paga en la moneda extranjera de la factura (<c>CanMisMonExt</c>); no se admite en pesos.</summary>
    public bool? PaidInForeignCurrency { get; init; }

    /// <summary>Idioma del comprobante impreso; por defecto español.</summary>
    public ExportLanguage Language { get; init; } = ExportLanguage.Spanish;

    /// <summary>Observaciones, de hasta 1000 caracteres.</summary>
    public string? Observations { get; init; }

    /// <summary>Observaciones comerciales, de hasta 4000 caracteres.</summary>
    public string? CommercialObservations { get; init; }
}
