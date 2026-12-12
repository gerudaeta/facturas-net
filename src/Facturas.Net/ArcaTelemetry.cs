namespace Facturas.Net;

/// <summary>
/// Trazas y métricas del SDK, basadas solo en <c>System.Diagnostics</c> (sin dependencias de OpenTelemetry). Para recolectarlas hay que
/// registrar el nombre en el SDK de OpenTelemetry con <c>AddSource(ArcaTelemetry.SourceName)</c> y <c>AddMeter(ArcaTelemetry.SourceName)</c>.
/// <para>
/// Spans: <c>"{servicio} {operación}"</c> por cada llamada SOAP (tipo cliente; tags <c>arca.service</c>, <c>arca.operation</c> y <c>server.address</c>,
/// solo el host) y <c>"ArcaClient {método}"</c> por cada operación fiscal pública de <see cref="ArcaClient"/> (emitir, notas y recuperar; tags
/// <c>arca.operation</c> y <c>arca.result</c>, con valores <c>authorized</c>, <c>rejected</c>, <c>indeterminate</c> o <c>conflict</c>).
/// Si la llamada lanza, el span queda en error y lleva <c>error.type</c> con el nombre completo de la excepción.
/// </para>
/// <para>
/// Métricas: <c>arca.soap.duration</c> (histograma, segundos; tags <c>arca.service</c> y <c>arca.operation</c>, más <c>error.type</c> si falla) y
/// <c>arca.issue.results</c> (contador; tags <c>arca.operation</c> y <c>arca.result</c> o <c>error.type</c>).
/// </para>
/// <para>Ningún tag contiene CUIT, CAE, números de comprobante, tokens, signs ni URLs completas.</para>
/// </summary>
public static class ArcaTelemetry
{
    /// <summary>Nombre del <c>ActivitySource</c> y del <c>Meter</c> del SDK.</summary>
    public const string SourceName = "Facturas.Net";
}
