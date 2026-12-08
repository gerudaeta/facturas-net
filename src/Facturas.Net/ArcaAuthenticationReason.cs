namespace Facturas.Net;

/// <summary>Motivo por el que ARCA rechazó la autenticación.</summary>
public enum ArcaAuthenticationReason
{
    /// <summary>El token o la firma fueron rechazados (o el token venció).</summary>
    InvalidToken,

    /// <summary>El CUIT representado no figura en la relación del ticket.</summary>
    MissingRelationship,

    /// <summary>El certificado o el computador no están autorizados.</summary>
    UnauthorizedComputer,

    /// <summary>El servicio denegó el acceso autenticado.</summary>
    AuthenticationRejected,
}
