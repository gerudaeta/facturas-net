namespace Facturas.Net;

/// <summary>Línea de detalle de un comprobante WSMTXCA (<c>item</c>). Los importes van en centavos; el precio unitario es la única excepción.</summary>
public sealed record WsmtxcaItem
{
    /// <summary>Cantidad de unidades del código de barras (<c>unidadesMtx</c>).</summary>
    public int? MatrixUnits { get; init; }

    /// <summary>Código de barras o código genérico (<c>codigoMtx</c>, por ejemplo <c>7790001001054</c>).</summary>
    public string? MatrixCode { get; init; }

    /// <summary>Código interno del producto (<c>codigo</c>).</summary>
    public string? Code { get; init; }

    /// <summary>Descripción (<c>descripcion</c>).</summary>
    public required string Description { get; init; }

    /// <summary>Cantidad (<c>cantidad</c>).</summary>
    public required decimal Quantity { get; init; }

    /// <summary>Código de unidad de medida de ARCA (<c>codigoUnidadMedida</c>).</summary>
    public required int Unit { get; init; }

    /// <summary>Precio unitario en unidades mayores, con hasta 6 decimales (<c>precioUnitario</c>); se escribe con exactamente 6.</summary>
    public required decimal UnitPrice { get; init; }

    /// <summary>Bonificación de la línea, en centavos (<c>importeBonificacion</c>).</summary>
    public long Discount { get; init; }

    /// <summary>Id de condición de IVA de la línea (<c>codigoCondicionIVA</c>; igual al id de alícuota de WSFE).</summary>
    public required int VatConditionId { get; init; }

    /// <summary>IVA de la línea en centavos (<c>importeIVA</c>); solo en clase A, se omite si es <see langword="null"/>.</summary>
    public long? VatAmount { get; init; }

    /// <summary>Importe de la línea en centavos (<c>importeItem</c>).</summary>
    public required long Amount { get; init; }
}

/// <summary>Dato adicional (<c>datoAdicional</c>): por ejemplo, <c>t=21</c> con CBU y alias de una FCE, o <c>t=27</c> con la modalidad.</summary>
/// <param name="Type">Tipo (<c>t</c>).</param>
/// <param name="Value1">Primer valor (<c>c1</c>).</param>
/// <param name="Value2">Segundo valor (<c>c2</c>); se omite si es <see langword="null"/>.</param>
public sealed record WsmtxcaAdditionalData(int Type, string Value1, string? Value2 = null);

/// <summary>
/// Comprobante que se envía en <c>autorizarComprobante</c> (<c>comprobanteCAERequest</c>). Los importes van en centavos (<see cref="long"/>) y se
/// escriben en unidades mayores, sin ceros finales (por ejemplo <c>100</c>, <c>21.01</c>), como el SDK original. El SDK no calcula ni valida
/// montos en este nivel. El campo reservado <c>authRequest</c> del original no puede colarse: la autenticación nunca forma parte de este tipo.
/// </summary>
/// <remarks>Reutiliza los tipos de WSFE para asociados, período, compradores, tributos, subtotales de IVA y actividades.</remarks>
public sealed record WsmtxcaVoucher
{
    /// <summary>Tipo de comprobante (<c>codigoTipoComprobante</c>).</summary>
    public required int VoucherType { get; init; }

    /// <summary>Punto de venta (<c>numeroPuntoVenta</c>).</summary>
    public required int SalesPoint { get; init; }

    /// <summary>Número de comprobante (<c>numeroComprobante</c>); se omite si es <see langword="null"/>.</summary>
    public long? VoucherNumber { get; init; }

    /// <summary>Fecha del comprobante (<c>fechaEmision</c>, <c>AAAA-MM-DD</c>).</summary>
    public required DateOnly VoucherDate { get; init; }

    /// <summary>Tipo de documento del receptor; con 99 (no identificado) no se envían ni el tipo ni el número.</summary>
    public required int DocumentType { get; init; }

    /// <summary>Número de documento del receptor.</summary>
    public required long DocumentNumber { get; init; }

    /// <summary>Condición frente al IVA del receptor (<c>condicionIVAReceptor</c>).</summary>
    public required int ReceiverVatConditionId { get; init; }

    /// <summary>Importe gravado en centavos (<c>importeGravado</c>).</summary>
    public required long TaxableAmount { get; init; }

    /// <summary>Importe no gravado en centavos (<c>importeNoGravado</c>).</summary>
    public required long NonTaxableAmount { get; init; }

    /// <summary>Importe exento en centavos (<c>importeExento</c>).</summary>
    public required long ExemptAmount { get; init; }

    /// <summary>Importe de otros tributos en centavos (<c>importeOtrosTributos</c>); solo se envía junto con <see cref="Taxes"/>.</summary>
    public long TaxAmount { get; init; }

    /// <summary>Importe total en centavos (<c>importeTotal</c>).</summary>
    public required long TotalAmount { get; init; }

    /// <summary>Id de moneda de ARCA (<c>codigoMoneda</c>).</summary>
    public required string CurrencyId { get; init; }

    /// <summary>Cotización (<c>cotizacionMoneda</c>); se omite si es <see langword="null"/>.</summary>
    public decimal? ExchangeRate { get; init; }

    /// <summary>Concepto (<c>codigoConcepto</c>).</summary>
    public required int Concept { get; init; }

    /// <summary>Inicio del servicio facturado (<c>fechaServicioDesde</c>).</summary>
    public DateOnly? ServiceStartDate { get; init; }

    /// <summary>Fin del servicio facturado (<c>fechaServicioHasta</c>).</summary>
    public DateOnly? ServiceEndDate { get; init; }

    /// <summary>Vencimiento de pago (<c>fechaVencimientoPago</c>).</summary>
    public DateOnly? PaymentDueDate { get; init; }

    /// <summary>Cancelación en la misma moneda extranjera (<c>cancelaEnMismaMonedaExtranjera</c>, <c>S</c>/<c>N</c>); se omite si es <see langword="null"/>.</summary>
    public bool? SameCurrencyForeignCancellation { get; init; }

    /// <summary>Comprobantes asociados (<c>arrayComprobantesAsociados</c>); se omite si está vacío.</summary>
    public IReadOnlyList<WsfeAssociatedVoucher>? AssociatedVouchers { get; init; }

    /// <summary>Período asociado (<c>periodoComprobantesAsociados</c>).</summary>
    public WsfePeriod? AssociatedPeriod { get; init; }

    /// <summary>Compradores (<c>arrayCompradores</c>); se omite si está vacío.</summary>
    public IReadOnlyList<WsfeBuyer>? Buyers { get; init; }

    /// <summary>Otros tributos (<c>arrayOtrosTributos</c>); se omite si está vacío. <see cref="WsfeTax.Rate"/> no se envía.</summary>
    public IReadOnlyList<WsfeTax>? Taxes { get; init; }

    /// <summary>Líneas del comprobante (<c>arrayItems</c>); al menos una.</summary>
    public required IReadOnlyList<WsmtxcaItem> Items { get; init; }

    /// <summary>Subtotales de IVA por alícuota (<c>arraySubtotalesIVA</c>); se omite si está vacío. <see cref="WsfeVatRate.BaseAmount"/> no se envía.</summary>
    public IReadOnlyList<WsfeVatRate>? VatSubtotals { get; init; }

    /// <summary>Datos adicionales (<c>arrayDatosAdicionales</c>); se omite si está vacío.</summary>
    public IReadOnlyList<WsmtxcaAdditionalData>? AdditionalData { get; init; }

    /// <summary>Actividades (<c>arrayActividades</c>); se omite si está vacío.</summary>
    public IReadOnlyList<WsfeActivity>? Activities { get; init; }
}
