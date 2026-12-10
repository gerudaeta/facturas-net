using System.Text.Json.Serialization;

namespace Facturas.Net;

/// <summary>Permiso de embarque de un comprobante de exportación.</summary>
/// <param name="Id">Id del permiso (<c>Id_permiso</c>).</param>
/// <param name="Destination">Código de país de destino de la mercadería (<c>Dst_merc</c>).</param>
public sealed record WsfexPermit(string Id, int Destination);

/// <summary>Comprobante asociado a uno de exportación (<c>Cmp_asoc</c>).</summary>
/// <param name="VoucherType">Tipo de comprobante.</param>
/// <param name="SalesPoint">Punto de venta.</param>
/// <param name="Number">Número de comprobante.</param>
/// <param name="IssuerTaxId">CUIT del emisor del comprobante asociado; <see langword="null"/> si ARCA informó 0 o no lo informó.</param>
public sealed record WsfexAssociatedVoucher(int VoucherType, int SalesPoint, long Number, [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? IssuerTaxId);

/// <summary>Actividad económica de un comprobante de exportación.</summary>
/// <param name="Id">Código de actividad de 6 dígitos (con su cero inicial), como lo devuelve <see cref="WsfexClient.GetActivitiesAsync"/>.</param>
public sealed record WsfexActivity(string Id);

/// <summary>
/// Línea (<c>Item</c>) de un comprobante de exportación. El importe de la línea va en centavos y puede ser negativo (unidad 97 admite cualquier signo
/// y la 99 exige total negativo). La cantidad, el precio unitario y la bonificación son decimales exactos de hasta 12 enteros y 6 decimales.
/// </summary>
public sealed record WsfexItem
{
    /// <summary>Código del producto (<c>Pro_codigo</c>), si lo hay.</summary>
    public string? Code { get; init; }

    /// <summary>Descripción (<c>Pro_ds</c>).</summary>
    public required string Description { get; init; }

    /// <summary>Cantidad (<c>Pro_qty</c>), si vino.</summary>
    public decimal? Quantity { get; init; }

    /// <summary>Código de unidad de medida (<c>Pro_umed</c>) de <see cref="WsfexClient.GetUnitsAsync"/>.</summary>
    public required int Unit { get; init; }

    /// <summary>Precio unitario en unidades mayores, con hasta 6 decimales (<c>Pro_precio_uni</c>), si vino.</summary>
    public decimal? UnitPrice { get; init; }

    /// <summary>Bonificación en unidades mayores, con hasta 6 decimales (<c>Pro_bonificacion</c>), si vino.</summary>
    public decimal? Discount { get; init; }

    /// <summary>Importe de la línea, en centavos (<c>Pro_total_item</c>).</summary>
    public required long Amount { get; init; }
}

/// <summary>
/// Comprobante de exportación consultado con <c>FEXGetCMP</c>, con las unidades de ARCA: importes en centavos, fechas como <see cref="DateOnly"/> y
/// cotización decimal. Un campo opcional ausente o mal formado queda en <see langword="null"/>; los detalles (permisos, asociados, actividades)
/// quedan en <see langword="null"/> si ARCA no informó filas o alguna es incompleta.
/// </summary>
public sealed record WsfexVoucherInfo
{
    /// <summary>Id del request con el que se autorizó (<c>Id</c>).</summary>
    public long? Id { get; init; }

    /// <summary>Tipo de comprobante (<c>Cbte_tipo</c>): 19, 20 o 21.</summary>
    public required int VoucherType { get; init; }

    /// <summary>Punto de venta (<c>Punto_vta</c>).</summary>
    public required int SalesPoint { get; init; }

    /// <summary>Número de comprobante (<c>Cbte_nro</c>).</summary>
    public required long Number { get; init; }

    /// <summary>Fecha del comprobante (<c>Fecha_cbte</c>).</summary>
    public DateOnly? VoucherDate { get; init; }

    /// <summary>Tipo de exportación (<c>Tipo_expo</c>): 1 bienes, 2 servicios, 4 otros.</summary>
    public int? ExportType { get; init; }

    /// <summary>Si existe permiso de embarque (<c>Permiso_existente</c> igual a <c>S</c>); <see langword="null"/> si ARCA no lo informó.</summary>
    public bool? PermitExists { get; init; }

    /// <summary>Permisos de embarque (<c>Permisos</c>).</summary>
    public IReadOnlyList<WsfexPermit>? Permits { get; init; }

    /// <summary>País de destino del comprobante (<c>Dst_cmp</c>).</summary>
    public required int Destination { get; init; }

    /// <summary>Nombre del receptor (<c>Cliente</c>); vacío si ARCA no lo informó.</summary>
    public required string ReceiverName { get; init; }

    /// <summary>CUIT del país del receptor (<c>Cuit_pais_cliente</c>); <see langword="null"/> si ARCA informó 0 o no lo informó.</summary>
    public string? ReceiverCountryTaxId { get; init; }

    /// <summary>Domicilio del receptor (<c>Domicilio_cliente</c>); vacío si ARCA no lo informó.</summary>
    public required string ReceiverAddress { get; init; }

    /// <summary>Identificación tributaria del receptor en el exterior (<c>Id_impositivo</c>).</summary>
    public string? ReceiverTaxId { get; init; }

    /// <summary>Id de moneda de ARCA (<c>Moneda_Id</c>); vacío si ARCA no lo informó.</summary>
    public required string CurrencyId { get; init; }

    /// <summary>Cotización (<c>Moneda_ctz</c>), decimal exacto.</summary>
    public decimal? ExchangeRate { get; init; }

    /// <summary>Si se cancela en la misma moneda extranjera (<c>CanMisMonExt</c>).</summary>
    public bool? SameCurrencyForeignCancellation { get; init; }

    /// <summary>Observaciones comerciales (<c>Obs_comerciales</c>).</summary>
    public string? CommercialObservations { get; init; }

    /// <summary>Importe total en centavos (<c>Imp_total</c>).</summary>
    public required long TotalAmount { get; init; }

    /// <summary>Observaciones del comprobante tal como se enviaron (<c>Obs</c>); los motivos de ARCA están en <see cref="ObservationReasons"/>.</summary>
    public string? Observations { get; init; }

    /// <summary>Comprobantes asociados (<c>Cmps_asoc</c>).</summary>
    public IReadOnlyList<WsfexAssociatedVoucher>? AssociatedVouchers { get; init; }

    /// <summary>Forma de pago (<c>Forma_pago</c>).</summary>
    public string? PaymentTerms { get; init; }

    /// <summary>Incoterms (<c>Incoterms</c>).</summary>
    public string? Incoterms { get; init; }

    /// <summary>Detalle de los incoterms (<c>Incoterms_Ds</c>); <see langword="null"/> si ARCA informó <c>0</c>, que es lo que guarda cuando no se envió.</summary>
    public string? IncotermsDetail { get; init; }

    /// <summary>Idioma del comprobante (<c>Idioma_cbte</c>): 1 español, 2 inglés, 3 portugués.</summary>
    public int? Language { get; init; }

    /// <summary>Líneas del comprobante (<c>Items</c>).</summary>
    public required IReadOnlyList<WsfexItem> Items { get; init; }

    /// <summary>Fecha de pago (<c>Fecha_pago</c>).</summary>
    public DateOnly? PaymentDate { get; init; }

    /// <summary>Actividades (<c>Actividades</c>).</summary>
    public IReadOnlyList<WsfexActivity>? Activities { get; init; }

    /// <summary>Resultado informado por ARCA (<c>Resultado</c>, en mayúsculas), si vino.</summary>
    public string? Result { get; init; }

    /// <summary>CAE (<c>Cae</c>), si vino.</summary>
    public string? Cae { get; init; }

    /// <summary>Vencimiento del CAE (<c>Fch_venc_Cae</c>).</summary>
    public DateOnly? CaeExpiry { get; init; }

    /// <summary>Fecha en que ARCA autorizó el comprobante (<c>Fecha_cbte_cae</c>).</summary>
    public DateOnly? AuthorizedAt { get; init; }

    /// <summary>
    /// Motivos informados por ARCA (<c>Motivos_Obs</c>): una observación por cada código numérico, o una sola con el texto si no es una lista de códigos
    /// (en ese caso <see cref="ArcaFiscalIssue.Code"/> vale 0). Vacía si no hay.
    /// </summary>
    public IReadOnlyList<ArcaFiscalIssue> ObservationReasons { get; init; } = [];
}
