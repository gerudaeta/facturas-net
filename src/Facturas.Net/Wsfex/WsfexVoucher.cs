namespace Facturas.Net;

/// <summary>
/// Contenido fiscal de un <c>Cmp</c> de <c>FEXAuthorize</c>, sin el id del request ni el número (los recibe <see cref="WsfexClient.AuthorizeAsync"/>).
/// Los importes van en centavos; la cantidad, el precio unitario, la bonificación y la cotización son decimales exactos. El cliente solo
/// valida la forma de cada campo: qué campos exige cada tipo de comprobante lo decide el llamador y ARCA.
/// </summary>
public sealed record WsfexVoucher
{
    /// <summary>Tipo de comprobante (<c>Cbte_Tipo</c>): 19 factura E, 20 nota de débito E o 21 nota de crédito E.</summary>
    public required int VoucherType { get; init; }

    /// <summary>Punto de venta (<c>Punto_vta</c>), de 1 a 99.999.</summary>
    public required int SalesPoint { get; init; }

    /// <summary>Fecha del comprobante (<c>Fecha_cbte</c>); si se omite, la fija ARCA.</summary>
    public DateOnly? VoucherDate { get; init; }

    /// <summary>Tipo de exportación (<c>Tipo_expo</c>): 1 bienes, 2 servicios o 4 otros.</summary>
    public required int ExportType { get; init; }

    /// <summary>
    /// Si existe permiso de embarque (<c>Permiso_existente</c>, <c>S</c>/<c>N</c>). Si es <see langword="null"/> el elemento viaja vacío,
    /// como exigen las notas y los servicios.
    /// </summary>
    public bool? PermitExists { get; init; }

    /// <summary>Permisos de embarque (<c>Permisos</c>); una lista vacía se omite.</summary>
    public IReadOnlyList<WsfexPermit>? Permits { get; init; }

    /// <summary>País de destino (<c>Dst_cmp</c>), de <see cref="WsfexClient.GetCountriesAsync"/>, de 1 a 999.</summary>
    public required int Destination { get; init; }

    /// <summary>Nombre del receptor (<c>Cliente</c>).</summary>
    public required string ReceiverName { get; init; }

    /// <summary>CUIT del país del receptor (<c>Cuit_pais_cliente</c>), de 11 dígitos, de <see cref="WsfexClient.GetCountryTaxIdsAsync"/>.</summary>
    public string? ReceiverCountryTaxId { get; init; }

    /// <summary>Domicilio del receptor (<c>Domicilio_cliente</c>).</summary>
    public required string ReceiverAddress { get; init; }

    /// <summary>Identificación tributaria del receptor en el exterior (<c>Id_impositivo</c>).</summary>
    public string? ReceiverTaxId { get; init; }

    /// <summary>Id de moneda de ARCA (<c>Moneda_Id</c>), por ejemplo <c>DOL</c>.</summary>
    public required string CurrencyId { get; init; }

    /// <summary>Cotización (<c>Moneda_ctz</c>): positiva, con hasta 4 enteros y 6 decimales. ARCA puede completarla si <see cref="SameCurrencyForeignCancellation"/> es verdadero.</summary>
    public decimal? ExchangeRate { get; init; }

    /// <summary>Si se cancela en la misma moneda extranjera (<c>CanMisMonExt</c>); solo facturas en moneda extranjera.</summary>
    public bool? SameCurrencyForeignCancellation { get; init; }

    /// <summary>Observaciones comerciales (<c>Obs_comerciales</c>).</summary>
    public string? CommercialObservations { get; init; }

    /// <summary>Importe total en centavos (<c>Imp_total</c>).</summary>
    public required long TotalAmount { get; init; }

    /// <summary>Observaciones (<c>Obs</c>).</summary>
    public string? Observations { get; init; }

    /// <summary>Comprobantes asociados (<c>Cmps_asoc</c>); una lista vacía se omite.</summary>
    public IReadOnlyList<WsfexAssociatedVoucher>? AssociatedVouchers { get; init; }

    /// <summary>Forma de pago (<c>Forma_pago</c>); la regla 1620 de ARCA la exige en las facturas.</summary>
    public string? PaymentTerms { get; init; }

    /// <summary>Incoterms (<c>Incoterms</c>).</summary>
    public string? Incoterms { get; init; }

    /// <summary>Detalle de los incoterms (<c>Incoterms_Ds</c>).</summary>
    public string? IncotermsDetail { get; init; }

    /// <summary>Idioma del comprobante (<c>Idioma_cbte</c>): 1 español, 2 inglés o 3 portugués.</summary>
    public required int Language { get; init; }

    /// <summary>Líneas del comprobante (<c>Items</c>); debe haber al menos una.</summary>
    public required IReadOnlyList<WsfexItem> Items { get; init; }

    /// <summary>Fecha de pago (<c>Fecha_pago</c>); la regla 1672 de ARCA la exige en las facturas de servicios y otros.</summary>
    public DateOnly? PaymentDate { get; init; }

    /// <summary>Actividades (<c>Actividades</c>); una lista vacía se omite.</summary>
    public IReadOnlyList<WsfexActivity>? Activities { get; init; }
}
