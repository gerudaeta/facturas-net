namespace Facturas.Net;

/// <summary>Cabecera de la respuesta de <c>FECAESolicitar</c> (<c>FeCabResp</c>).</summary>
/// <param name="TaxId">CUIT del emisor.</param>
/// <param name="SalesPoint">Punto de venta.</param>
/// <param name="VoucherType">Tipo de comprobante.</param>
/// <param name="ProcessedAt">Fecha y hora de proceso tal como las informa ARCA (<c>AAAAMMDDhhmmss</c>).</param>
/// <param name="Count">Cantidad de comprobantes procesados.</param>
/// <param name="Result">Resultado global.</param>
/// <param name="Reprocess">Indicador de reproceso (<c>S</c>/<c>N</c>) tal como lo informa ARCA.</param>
public sealed record WsfeAuthorizationHeader(
    long? TaxId,
    int? SalesPoint,
    int? VoucherType,
    string? ProcessedAt,
    int? Count,
    WsfeResult? Result,
    string? Reprocess);

/// <summary>Resultado de un comprobante dentro de la respuesta de <c>FECAESolicitar</c> (<c>FECAEDetResponse</c>).</summary>
/// <param name="Concept">Concepto.</param>
/// <param name="DocumentType">Tipo de documento.</param>
/// <param name="DocumentNumber">Número de documento.</param>
/// <param name="VoucherFrom">Número desde.</param>
/// <param name="VoucherTo">Número hasta.</param>
/// <param name="VoucherDate">Fecha del comprobante; <see langword="null"/> si no vino o no tiene formato <c>AAAAMMDD</c>.</param>
/// <param name="Result">Resultado del comprobante.</param>
/// <param name="Cae">Código de autorización electrónico.</param>
/// <param name="CaeExpiry">Vencimiento del CAE; <see langword="null"/> si no vino o no tiene formato <c>AAAAMMDD</c>.</param>
/// <param name="Observations">Observaciones del comprobante (siempre una lista).</param>
public sealed record WsfeAuthorizationDetail(
    int? Concept,
    int? DocumentType,
    long? DocumentNumber,
    long? VoucherFrom,
    long? VoucherTo,
    DateOnly? VoucherDate,
    WsfeResult? Result,
    string? Cae,
    DateOnly? CaeExpiry,
    IReadOnlyList<ArcaFiscalIssue> Observations);

/// <summary>
/// Respuesta de <c>FECAESolicitar</c> tal como la informa ARCA. No clasifica el resultado: un rechazo o un error de ARCA
/// viaja en los datos y no se lanza; la clasificación de la emisión es responsabilidad de capas superiores.
/// </summary>
/// <param name="Header">Cabecera, si vino.</param>
/// <param name="Details">Todos los <c>FECAEDetResponse</c> recibidos, en orden.</param>
/// <param name="Errors">Errores globales (siempre una lista).</param>
/// <param name="Events">Eventos informativos (siempre una lista).</param>
public sealed record WsfeAuthorizationResponse(
    WsfeAuthorizationHeader? Header,
    IReadOnlyList<WsfeAuthorizationDetail> Details,
    IReadOnlyList<ArcaFiscalIssue> Errors,
    IReadOnlyList<ArcaFiscalIssue> Events);
