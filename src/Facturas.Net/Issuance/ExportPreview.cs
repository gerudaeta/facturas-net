namespace Facturas.Net;

/// <summary>Campos fiscales normalizados de un comprobante de exportación.</summary>
/// <param name="ExportType">Tipo de exportación.</param>
/// <param name="Destination">País de destino.</param>
/// <param name="ReceiverName">Nombre del receptor.</param>
/// <param name="ReceiverAddress">Domicilio del receptor.</param>
/// <param name="CurrencyId">Id de moneda de ARCA.</param>
/// <param name="Language">Idioma del comprobante.</param>
public sealed record ExportHeader(
    ExportType ExportType,
    int Destination,
    string ReceiverName,
    string ReceiverAddress,
    string CurrencyId,
    ExportLanguage Language)
{
    /// <summary>Identificación tributaria del receptor en el exterior.</summary>
    public string? ReceiverTaxId { get; init; }

    /// <summary>CUIT de ARCA para el país del receptor.</summary>
    public string? ReceiverCountryTaxId { get; init; }

    /// <summary>Cotización; 1 en pesos.</summary>
    public decimal? ExchangeRate { get; init; }

    /// <summary>El receptor paga en la moneda extranjera del comprobante.</summary>
    public bool? PaidInForeignCurrency { get; init; }

    /// <summary>Incoterm; solo en bienes.</summary>
    public string? Incoterms { get; init; }

    /// <summary>Detalle del incoterm.</summary>
    public string? IncotermsDetail { get; init; }

    /// <summary>Si el comprobante declaró un permiso de embarque emitido; ausente en notas y servicios.</summary>
    public bool? PermitExists { get; init; }

    /// <summary>Forma de pago.</summary>
    public string? PaymentTerms { get; init; }

    /// <summary>Fecha de pago; solo en servicios y otros.</summary>
    public DateOnly? PaymentDate { get; init; }
}

/// <summary>Lo que <see cref="ArcaClient.Preview(ExportIssueRequest)"/> enviaría a WSFEX, calculado sin ninguna llamada.</summary>
/// <param name="VoucherType">Tipo de comprobante derivado.</param>
/// <param name="Date">Fecha del comprobante.</param>
/// <param name="Header">Cabecera fiscal.</param>
/// <param name="Amounts">Total calculado y enviado, en centavos; nunca hay ajuste de IVA.</param>
/// <param name="Request">Comprobante que se enviaría; el id de request y el número se asignan al emitir.</param>
public sealed record ExportPreview(
    VoucherType VoucherType,
    DateOnly Date,
    ExportHeader Header,
    IssueAmounts Amounts,
    WsfexVoucher Request)
{
    /// <summary>El original que ajusta una nota, tal como lo consultó ARCA; <see langword="null"/> en una factura.</summary>
    public IReadOnlyList<ExportVoucherSummary>? Originals { get; init; }

    /// <summary>Clase del comprobante: siempre <c>E</c>.</summary>
    public string VoucherClass => "E";

    /// <summary>Servicio por el que se autorizaría: siempre <see cref="ArcaService.Wsfex"/>.</summary>
    public ArcaService Service => ArcaService.Wsfex;
}
