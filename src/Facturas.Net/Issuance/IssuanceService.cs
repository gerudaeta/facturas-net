namespace Facturas.Net;

/// <summary>
/// Servicio de ARCA por el que se emite o se consulta. WSMTXCA nunca se elige solo: hay que pedirlo con <see cref="IssueOptions.Service"/>
/// o <see cref="LookupOptions.Service"/>.
/// </summary>
public enum IssuanceService
{
    /// <summary>WSFEv1: factura electrónica sin detalle de ítems (el valor por defecto).</summary>
    Wsfe = 0,

    /// <summary>WSMTXCA: factura electrónica con detalle de ítems; solo clases A y B.</summary>
    Wsmtxca = 1,
}
