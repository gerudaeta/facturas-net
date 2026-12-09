namespace Facturas.Net;

/// <summary>Resultado (<c>Resultado</c>) que ARCA informa para un comprobante o para la cabecera de una solicitud.</summary>
public enum WsfeResult
{
    /// <summary>Aprobado (<c>A</c>).</summary>
    Approved,

    /// <summary>Aprobado con observaciones (<c>O</c>).</summary>
    ApprovedWithObservations,

    /// <summary>Rechazado (<c>R</c>).</summary>
    Rejected,

    /// <summary>ARCA informó un valor que el SDK no reconoce.</summary>
    Unknown,
}
