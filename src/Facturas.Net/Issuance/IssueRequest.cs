namespace Facturas.Net;

/// <summary>Documento de identidad explícito del receptor, para tipos distintos de CUIT y DNI (por ejemplo pasaporte, 94).</summary>
/// <param name="Type">Tipo de documento de ARCA, de 0 a 99 (ver <see cref="DocumentType"/>).</param>
/// <param name="Number">Número de documento, de hasta 11 dígitos.</param>
public sealed record ReceiverDocument(int Type, long Number);

/// <summary>
/// Receptor del comprobante: su condición frente al IVA y, si corresponde, su identificación. Como máximo uno entre
/// <see cref="Cuit"/>, <see cref="Dni"/> y <see cref="Document"/>; sin ninguno es consumidor final sin identificar.
/// </summary>
public sealed record Receiver
{
    /// <summary>Condición frente al IVA del receptor.</summary>
    public required ReceiverVatCondition Condition { get; init; }

    /// <summary>CUIT de 11 dígitos.</summary>
    public long? Cuit { get; init; }

    /// <summary>DNI, de 1 a 11 dígitos.</summary>
    public long? Dni { get; init; }

    /// <summary>Documento de otro tipo.</summary>
    public ReceiverDocument? Document { get; init; }

    /// <summary>
    /// Indica que el receptor se creó con una de las fábricas con nombre (<see cref="FinalConsumer()"/>, <see cref="Registered"/>): rige
    /// la regla "las condiciones registradas exigen CUIT". Sin la marca rige la regla numérica: siempre un documento explícito.
    /// </summary>
    [System.Text.Json.Serialization.JsonInclude]
    internal bool IsNamed { get; init; }

    /// <summary>Consumidor final sin identificar (DocTipo 99, DocNro 0).</summary>
    public static Receiver FinalConsumer() => new() { Condition = ReceiverVatCondition.FinalConsumer, IsNamed = true };

    /// <summary>Consumidor final identificado con su CUIT.</summary>
    /// <param name="cuit">CUIT de 11 dígitos.</param>
    public static Receiver FinalConsumerWithCuit(long cuit) => FinalConsumer() with { Cuit = cuit };

    /// <summary>Consumidor final identificado con su DNI.</summary>
    /// <param name="dni">DNI, de 1 a 11 dígitos.</param>
    public static Receiver FinalConsumerWithDni(long dni) => FinalConsumer() with { Dni = dni };

    /// <summary>Receptor inscripto, monotributista, exento o no alcanzado; el CUIT es obligatorio.</summary>
    /// <param name="condition">Condición frente al IVA.</param>
    /// <param name="cuit">CUIT de 11 dígitos.</param>
    public static Receiver Registered(RegisteredCondition condition, long cuit) =>
        new() { Condition = (ReceiverVatCondition)(int)condition, Cuit = cuit, IsNamed = true };
}

/// <summary>Condición frente al IVA de un receptor identificado por CUIT (ver <see cref="Receiver.Registered"/>). El valor numérico es el id de ARCA.</summary>
public enum RegisteredCondition
{
    /// <summary>IVA responsable inscripto.</summary>
    RegisteredTaxpayer = 1,

    /// <summary>IVA exento.</summary>
    Exempt = 4,

    /// <summary>Responsable monotributo.</summary>
    Monotributo = 6,

    /// <summary>IVA no alcanzado.</summary>
    NotSubjectToVat = 15,
}

/// <summary>Período del servicio facturado y vencimiento de pago (concepto servicios).</summary>
/// <param name="From">Inicio del servicio.</param>
/// <param name="To">Fin del servicio; no puede ser anterior a <paramref name="From"/>.</param>
/// <param name="DueDate">Vencimiento de pago; no puede ser anterior a la fecha del comprobante.</param>
public sealed record ServicePeriod(DateOnly From, DateOnly To, DateOnly DueDate);

/// <summary>
/// Pedido de emisión de una factura WSFE. Todos los importes van en centavos. Los datos fiscales se informan con
/// <see cref="Items"/> (el SDK calcula neto, IVA y total) o con <see cref="Amounts"/> (desglose ya revisado), nunca con ambos.
/// </summary>
public sealed record IssueRequest
{
    /// <summary>Condición del emisor; determina la clase del comprobante junto con la del receptor.</summary>
    public required IssuerCondition Issuer { get; init; }

    /// <summary>Punto de venta, de 1 a 99999.</summary>
    public required int SalesPoint { get; init; }

    /// <summary>Receptor del comprobante.</summary>
    public required Receiver To { get; init; }

    /// <summary>Ítems: <see cref="LineItem.NetWithVat"/> o <see cref="LineItem.GrossWithVat"/> para un responsable inscriptos, <see cref="LineItem.Plain"/> para el resto.</summary>
    public IReadOnlyList<LineItem>? Items { get; init; }

    /// <summary>Desglose revisado, en lugar de <see cref="Items"/>.</summary>
    public VoucherAmounts? Amounts { get; init; }

    /// <summary>Familia de tipos de comprobante; por defecto ordinaria.</summary>
    public InvoiceFamily Family { get; init; } = InvoiceFamily.Ordinary;

    /// <summary>
    /// Total afirmado, incluidos tributos. Con <see cref="Items"/> se valida contra el calculado (con la tolerancia de IVA);
    /// con <see cref="Amounts"/> es el total revisado y se envía sin reescribir.
    /// </summary>
    public long? Total { get; init; }

    /// <summary>Fecha del comprobante; por defecto, hoy en <c>America/Argentina/Buenos_Aires</c>.</summary>
    public DateOnly? Date { get; init; }

    /// <summary>Moneda; por defecto pesos.</summary>
    public Currency Currency { get; init; } = Currency.Ars;

    /// <summary>Cotización; obligatoria salvo en pesos, donde debe ser 1. Hasta 4 enteros y 6 decimales.</summary>
    public decimal? ExchangeRate { get; init; }

    /// <summary>Período del servicio; si se informa, el concepto es servicios.</summary>
    public ServicePeriod? Service { get; init; }

    /// <summary>Tributos.</summary>
    public IReadOnlyList<Tribute>? Taxes { get; init; }

    /// <summary>Concepto explícito; reemplaza al derivado.</summary>
    public Concept? Concept { get; init; }

    /// <summary>Vencimiento de pago (<c>FchVtoPago</c>).</summary>
    public DateOnly? DueDate { get; init; }

    /// <summary>Cancelación en la misma moneda extranjera (<c>CanMisMonExt</c>); solo con moneda extranjera.</summary>
    public bool? PaidInForeignCurrency { get; init; }

    /// <summary>Campos opcionales de ARCA.</summary>
    public IReadOnlyList<WsfeOptionalField>? OptionalFields { get; init; }

    /// <summary>Compradores adicionales.</summary>
    public IReadOnlyList<WsfeBuyer>? Buyers { get; init; }

    /// <summary>Actividades declaradas.</summary>
    public IReadOnlyList<WsfeActivity>? Activities { get; init; }

    /// <summary>
    /// Datos de la factura de crédito electrónica MiPyME. Solo con <see cref="InvoiceFamily.Fce"/>: en otra familia el pedido se rechaza (campo <c>fce</c>).
    /// La factura FCE exige además el CBU (<see cref="FceOptions.Cbu"/>) y un vencimiento de pago (<see cref="DueDate"/> o <see cref="ServicePeriod.DueDate"/>), incluso con productos.
    /// </summary>
    public FceOptions? Fce { get; init; }
}
