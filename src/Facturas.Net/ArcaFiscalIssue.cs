namespace Facturas.Net;

/// <summary>Error, observación o evento informado por un servicio fiscal de ARCA.</summary>
/// <param name="Code">Código numérico de ARCA.</param>
/// <param name="Message">Mensaje de ARCA (vacío si no vino).</param>
public sealed record ArcaFiscalIssue(int Code, string Message);
