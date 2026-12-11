namespace Facturas.Net;

/// <summary>Tipo de exportación (<c>Tipo_expo</c>) de un comprobante E.</summary>
public enum ExportType
{
    /// <summary>Exportación definitiva de bienes.</summary>
    Goods = 1,

    /// <summary>Prestación de servicios.</summary>
    Services = 2,

    /// <summary>Otros: exportaciones que no son bienes ni servicios.</summary>
    Other = 4,
}

/// <summary>Idioma del comprobante impreso (<c>Idioma_cbte</c>).</summary>
public enum ExportLanguage
{
    /// <summary>Español.</summary>
    Spanish = 1,

    /// <summary>Inglés.</summary>
    English = 2,

    /// <summary>Portugués.</summary>
    Portuguese = 3,
}

/// <summary>
/// Qué se exporta. Es una jerarquía cerrada: <see cref="ExportOfGoods"/> lleva incoterms y permisos y no admite fecha de pago;
/// <see cref="ExportOfServices"/> y <see cref="ExportOfOther"/> exigen fecha de pago y no admiten incoterms ni permisos.
/// </summary>
public abstract record ExportScope
{
    private protected ExportScope()
    {
    }
}

/// <summary>Exportación de bienes.</summary>
public sealed record ExportOfGoods : ExportScope
{
    /// <summary>Incoterm de tres letras mayúsculas de <see cref="WsfexClient.GetIncotermsAsync"/>, por ejemplo <c>FOB</c>.</summary>
    public required string Incoterms { get; init; }

    /// <summary>Detalle del incoterm, de hasta 20 caracteres.</summary>
    public string? IncotermsDetail { get; init; }

    /// <summary>
    /// Permisos de embarque ya emitidos, cada uno con su destino. Si es <see langword="null"/> ARCA registra que el permiso está pendiente;
    /// una lista vacía se rechaza.
    /// </summary>
    public IReadOnlyList<WsfexPermit>? Permits { get; init; }
}

/// <summary>Exportación de servicios.</summary>
public sealed record ExportOfServices : ExportScope
{
    /// <summary>Fecha en que paga el receptor; no puede ser anterior a la del comprobante.</summary>
    public required DateOnly PaymentDate { get; init; }
}

/// <summary>Otra exportación, que no es de bienes ni de servicios.</summary>
public sealed record ExportOfOther : ExportScope
{
    /// <summary>Fecha en que paga el receptor; no puede ser anterior a la del comprobante.</summary>
    public required DateOnly PaymentDate { get; init; }
}
