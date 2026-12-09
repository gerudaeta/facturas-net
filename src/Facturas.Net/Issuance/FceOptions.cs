namespace Facturas.Net;

/// <summary>Modalidad de transferencia de una factura de crédito electrónica MiPyME (opcional 27 de ARCA).</summary>
public enum FceTransfer
{
    /// <summary>Agente de depósito colectivo (<c>ADC</c>).</summary>
    Adc,

    /// <summary>Sistema de circulación abierta (<c>SCA</c>).</summary>
    Sca,
}

/// <summary>
/// Datos propios de la factura de crédito electrónica MiPyME (familia <see cref="InvoiceFamily.Fce"/>). El SDK los traduce a los campos opcionales
/// de ARCA (2101, 2102, 27, 22 y 23) después de los <c>OptionalFields</c> del pedido; un mismo id no puede informarse por las dos vías. El SDK
/// no valida que el CBU exista, que el emisor esté habilitado como MiPyME ni el monto mínimo: eso lo valida ARCA al emitir.
/// </summary>
public sealed record FceOptions
{
    /// <summary>CBU de 22 dígitos donde se cobra (opcional 2101); obligatorio en la factura. Es un dato financiero personal: el SDK nunca lo registra en logs.</summary>
    public string? Cbu { get; init; }

    /// <summary>Alias del CBU, de 6 a 20 caracteres entre letras, dígitos, punto y guion (opcional 2102).</summary>
    public string? Alias { get; init; }

    /// <summary>Modalidad de transferencia (opcional 27).</summary>
    public FceTransfer? Transfer { get; init; }

    /// <summary>
    /// Anulación (opcional 22): <see langword="true"/> anula la factura (<c>S</c>), <see langword="false"/> es una nota que no anula (<c>N</c>). Es obligatorio en
    /// las notas FCE, que también pueden informarlo con un <c>OptionalFields</c> de id 22, pero no por las dos vías; en la factura no se informa.
    /// </summary>
    public bool? Annulment { get; init; }

    /// <summary>Referencia de texto libre, no vacía (opcional 23).</summary>
    public string? Reference { get; init; }
}
