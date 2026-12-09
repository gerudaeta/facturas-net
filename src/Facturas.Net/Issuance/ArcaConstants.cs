namespace Facturas.Net;

/// <summary>Tipo de comprobante. El valor numérico es el <c>CbteTipo</c> de ARCA.</summary>
public enum VoucherType
{
    /// <summary>Factura A.</summary>
    InvoiceA = 1,

    /// <summary>Nota de débito A.</summary>
    DebitNoteA = 2,

    /// <summary>Nota de crédito A.</summary>
    CreditNoteA = 3,

    /// <summary>Factura B.</summary>
    InvoiceB = 6,

    /// <summary>Nota de débito B.</summary>
    DebitNoteB = 7,

    /// <summary>Nota de crédito B.</summary>
    CreditNoteB = 8,

    /// <summary>Factura C.</summary>
    InvoiceC = 11,

    /// <summary>Nota de débito C.</summary>
    DebitNoteC = 12,

    /// <summary>Nota de crédito C.</summary>
    CreditNoteC = 13,

    /// <summary>Factura E (exportación; solo WSFEX).</summary>
    ExportInvoiceE = 19,

    /// <summary>Nota de débito E (exportación; solo WSFEX).</summary>
    ExportDebitNoteE = 20,

    /// <summary>Nota de crédito E (exportación; solo WSFEX).</summary>
    ExportCreditNoteE = 21,

    /// <summary>Factura A con leyenda de retención (ex clase M, RG 5762).</summary>
    InvoiceARetentionLegend = 51,

    /// <summary>Nota de débito A con leyenda de retención.</summary>
    DebitNoteARetentionLegend = 52,

    /// <summary>Nota de crédito A con leyenda de retención.</summary>
    CreditNoteARetentionLegend = 53,

    /// <summary>Factura de crédito electrónica MiPyME A.</summary>
    FceInvoiceA = 201,

    /// <summary>Nota de débito electrónica MiPyME A.</summary>
    FceDebitNoteA = 202,

    /// <summary>Nota de crédito electrónica MiPyME A.</summary>
    FceCreditNoteA = 203,

    /// <summary>Factura de crédito electrónica MiPyME B.</summary>
    FceInvoiceB = 206,

    /// <summary>Nota de débito electrónica MiPyME B.</summary>
    FceDebitNoteB = 207,

    /// <summary>Nota de crédito electrónica MiPyME B.</summary>
    FceCreditNoteB = 208,

    /// <summary>Factura de crédito electrónica MiPyME C.</summary>
    FceInvoiceC = 211,

    /// <summary>Nota de débito electrónica MiPyME C.</summary>
    FceDebitNoteC = 212,

    /// <summary>Nota de crédito electrónica MiPyME C.</summary>
    FceCreditNoteC = 213,
}

/// <summary>Clase de comprobante.</summary>
public enum VoucherClass
{
    /// <summary>Clase A: discrimina IVA, receptor responsable inscripto o monotributista.</summary>
    A = 1,

    /// <summary>Clase B: IVA contenido en el precio.</summary>
    B = 2,

    /// <summary>Clase C: sin IVA discriminado.</summary>
    C = 3,
}

/// <summary>Familia de tipos de comprobante que el SDK emite.</summary>
public enum InvoiceFamily
{
    /// <summary>Comprobantes ordinarios A, B y C.</summary>
    Ordinary = 0,

    /// <summary>Clase A con leyenda de retención (tipos 51 a 53).</summary>
    RetentionLegend = 1,

    /// <summary>Factura de crédito electrónica MiPyME (tipos 201 a 213).</summary>
    Fce = 2,
}

/// <summary>Tipo de documento del receptor. El valor numérico es el <c>DocTipo</c> de ARCA.</summary>
public enum DocumentType
{
    /// <summary>CUIT.</summary>
    Cuit = 80,

    /// <summary>DNI.</summary>
    Dni = 96,

    /// <summary>Consumidor final sin identificar.</summary>
    FinalConsumer = 99,
}

/// <summary>Condición frente al IVA del receptor. El valor numérico es el <c>CondicionIVAReceptorId</c> de ARCA.</summary>
public enum ReceiverVatCondition
{
    /// <summary>IVA responsable inscripto.</summary>
    RegisteredTaxpayer = 1,

    /// <summary>IVA exento.</summary>
    Exempt = 4,

    /// <summary>Consumidor final.</summary>
    FinalConsumer = 5,

    /// <summary>Responsable monotributo.</summary>
    Monotributo = 6,

    /// <summary>Sujeto no categorizado.</summary>
    UncategorizedSubject = 7,

    /// <summary>Proveedor del exterior.</summary>
    ForeignSupplier = 8,

    /// <summary>Cliente del exterior.</summary>
    ForeignCustomer = 9,

    /// <summary>IVA liberado, Ley 19.640.</summary>
    LiberatedLaw19640 = 10,

    /// <summary>Monotributista social.</summary>
    SocialMonotributo = 13,

    /// <summary>IVA no alcanzado.</summary>
    NotSubjectToVat = 15,

    /// <summary>Monotributo trabajador independiente promovido.</summary>
    PromotedIndependentMonotributo = 16,
}

/// <summary>Condición del emisor (afirmación legal del llamador; nunca se infiere del Padrón). El valor numérico es el id de ARCA.</summary>
public enum IssuerCondition
{
    /// <summary>Responsable inscripto.</summary>
    RegisteredTaxpayer = 1,

    /// <summary>Exento.</summary>
    Exempt = 4,

    /// <summary>Monotributo.</summary>
    Monotributo = 6,

    /// <summary>IVA no alcanzado.</summary>
    NotSubjectToVat = 15,
}

/// <summary>Concepto del comprobante. El valor numérico es el <c>Concepto</c> de ARCA.</summary>
public enum Concept
{
    /// <summary>Productos.</summary>
    Products = 1,

    /// <summary>Servicios.</summary>
    Services = 2,

    /// <summary>Productos y servicios.</summary>
    ProductsAndServices = 3,
}

/// <summary>
/// Alícuota de IVA de un ítem. Los valores con alícuota numérica son el <c>Id</c> de <c>AlicIva</c> de ARCA; <see cref="Exempt"/> y
/// <see cref="Untaxed"/> no tienen id en ARCA (no generan fila de IVA) y usan valores propios. El valor por defecto (0) no es válido.
/// </summary>
public enum VatRate
{
    /// <summary>0 %.</summary>
    Zero = 3,

    /// <summary>10,5 %.</summary>
    TenAndHalf = 4,

    /// <summary>21 %.</summary>
    TwentyOne = 5,

    /// <summary>27 %.</summary>
    TwentySeven = 6,

    /// <summary>5 %.</summary>
    Five = 8,

    /// <summary>2,5 %.</summary>
    TwoAndHalf = 9,

    /// <summary>Exento (<c>ImpOpEx</c>).</summary>
    Exempt = 100,

    /// <summary>No gravado (<c>ImpTotConc</c>).</summary>
    Untaxed = 101,
}

/// <summary>Umbral de identificación del consumidor final (RG 5866/2026, art. 1 inc. f), que el SDK aplica siempre.</summary>
public static class FinalConsumerIdentification
{
    /// <summary>Importe desde el cual el consumidor final debe identificarse, en centavos de peso (ARS 10.000.000).</summary>
    public const long ThresholdCents = 1_000_000_000L;
}

/// <summary>Códigos genéricos de WSMTXCA (RG 2904, anexo VII), para usar como <see cref="LineItem.MatrixCode"/> cuando el producto no tiene GTIN.</summary>
public static class WsmtxcaGenericCodes
{
    /// <summary>Descuentos y bonificaciones comerciales.</summary>
    public const string CommercialDiscounts = "7790001001030";

    /// <summary>Conceptos financieros.</summary>
    public const string FinancialConcepts = "7790001001047";

    /// <summary>Ventas varias.</summary>
    public const string MiscellaneousSales = "7790001001054";

    /// <summary>Bienes de uso.</summary>
    public const string CapitalGoods = "7790001001061";

    /// <summary>Servicios prestados.</summary>
    public const string ServicesProvided = "7790001001078";

    /// <summary>Fletes.</summary>
    public const string Freight = "7790001001085";

    /// <summary>Alquileres.</summary>
    public const string Rentals = "7790001001092";

    /// <summary>Depósito y servicios de logística.</summary>
    public const string StorageAndLogistics = "7790001001115";

    /// <summary>Repuestos y accesorios.</summary>
    public const string SparePartsAndAccessories = "7790001001122";

    /// <summary>Ajustes impositivos.</summary>
    public const string TaxAdjustments = "7790001001139";

    /// <summary>Actividades comerciales no codificadas.</summary>
    public const string UncodedCommercialActivities = "7790001001146";

    /// <summary>Venta de material de rezago.</summary>
    public const string ScrapSales = "7790001001153";

    /// <summary>Anticipos y señas.</summary>
    public const string AdvancesAndDeposits = "7790001001856";

    /// <summary>Cada código genérico con su descripción oficial.</summary>
    public static IReadOnlyDictionary<string, string> Descriptions { get; } = new Dictionary<string, string>
    {
        [CommercialDiscounts] = "Descuentos y bonificaciones comerciales",
        [FinancialConcepts] = "Conceptos financieros",
        [MiscellaneousSales] = "Ventas varias",
        [CapitalGoods] = "Bienes de uso",
        [ServicesProvided] = "Servicios prestados",
        [Freight] = "Fletes",
        [Rentals] = "Alquileres",
        [StorageAndLogistics] = "Depósito y servicios de logística",
        [SparePartsAndAccessories] = "Repuestos y accesorios",
        [TaxAdjustments] = "Ajustes impositivos",
        [UncodedCommercialActivities] = "Actividades comerciales no codificadas",
        [ScrapSales] = "Venta de material de rezago",
        [AdvancesAndDeposits] = "Anticipos y señas",
    };
}
