namespace Facturas.Net;

/// <summary>Dónde informó ARCA un <see cref="ArcaFiscalIssue"/>.</summary>
public enum ArcaIssueSource
{
    /// <summary>Un error (<c>Errors</c>).</summary>
    Error,

    /// <summary>Una observación del comprobante (<c>Observaciones</c>).</summary>
    Observation,
}

/// <summary>Qué significa un <see cref="ArcaFiscalIssue"/> para la clasificación de una emisión.</summary>
public enum ArcaIssueCategory
{
    /// <summary>Un motivo de negocio: ARCA rechazó el comprobante.</summary>
    Business,

    /// <summary>Un error de infraestructura de ARCA: no prueba aprobación ni rechazo.</summary>
    Infrastructure,

    /// <summary>Una observación de un comprobante no rechazado.</summary>
    Observation,

    /// <summary>Sin clasificar: así llega desde la lectura de la respuesta.</summary>
    Unknown,
}

/// <summary>Nivel de la respuesta de una autorización en el que está el resultado que se evaluó.</summary>
public enum ArcaFiscalResultLevel
{
    /// <summary>La cabecera (<c>FeCabResp</c>).</summary>
    Header,

    /// <summary>El detalle del comprobante (<c>FECAEDetResponse</c>).</summary>
    Detail,

    /// <summary>La operación completa: el único nivel de WSMTXCA (<c>autorizarComprobante</c>).</summary>
    Operation,
}

/// <summary>Error, observación o evento informado por un servicio fiscal de ARCA.</summary>
/// <param name="Code">Código numérico de ARCA. Vale 0 cuando ARCA no envió un código numérico.</param>
/// <param name="Message">Mensaje de ARCA (vacío si no vino).</param>
public sealed record ArcaFiscalIssue(int Code, string Message)
{
    /// <summary>Origen. Solo lo completa la clasificación de una emisión; al leer una respuesta vale <see cref="ArcaIssueSource.Error"/>.</summary>
    public ArcaIssueSource Source { get; init; } = ArcaIssueSource.Error;

    /// <summary>Categoría. Solo la completa la clasificación de una emisión; al leer una respuesta vale <see cref="ArcaIssueCategory.Unknown"/>.</summary>
    public ArcaIssueCategory Category { get; init; } = ArcaIssueCategory.Unknown;

    /// <summary>Nivel de la respuesta al que pertenece, si la clasificación lo determinó.</summary>
    public ArcaFiscalResultLevel? ResultLevel { get; init; }
}
