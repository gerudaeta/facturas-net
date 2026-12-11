namespace Facturas.Net;

/// <summary>Servicios web de ARCA soportados por el SDK.</summary>
public enum ArcaService
{
    /// <summary>Autenticación y autorización (WSAA).</summary>
    Wsaa,

    /// <summary>Facturación electrónica (WSFEv1).</summary>
    Wsfe,

    /// <summary>Facturación electrónica con detalle de ítems (WSMTXCA).</summary>
    Wsmtxca,

    /// <summary>Facturación electrónica de exportación (WSFEXv1).</summary>
    Wsfex,

    /// <summary>Padrón alcance 5.</summary>
    PadronA5,

    /// <summary>Padrón alcance 13.</summary>
    PadronA13,
}
