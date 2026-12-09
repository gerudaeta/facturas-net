using Facturas.Net.Internal;

namespace Facturas.Net;

/// <summary>Por qué una respuesta de autorización no prueba ni la aprobación ni el rechazo.</summary>
public enum IndeterminateReason
{
    /// <summary>ARCA rechazó la autenticación (600/601 u otro error de acceso).</summary>
    AuthenticationRejected,

    /// <summary>Falló el transporte HTTP.</summary>
    TransportError,

    /// <summary>La respuesta fue un <c>Fault</c> SOAP.</summary>
    SoapFault,

    /// <summary>La respuesta no se pudo interpretar.</summary>
    InvalidResponse,

    /// <summary>La respuesta no alcanza para concluir (resultados ausentes, error de infraestructura de ARCA).</summary>
    IncompleteResponse,

    /// <summary>Los resultados de la cabecera y del detalle, o un CAE, se contradicen.</summary>
    ContradictoryResponse,

    /// <summary>Un error que el SDK no reconoce.</summary>
    UnexpectedError,
}

/// <summary>Evidencia segura de un rechazo de autenticación: nunca incluye tokens ni firmas.</summary>
/// <param name="Reason">Motivo clasificado.</param>
/// <param name="ProviderCode">Código informado por ARCA, si hubo.</param>
public sealed record ArcaAuthenticationEvidence(ArcaAuthenticationReason Reason, string? ProviderCode);

/// <summary>Evidencia estructurada de un envío de <c>FECAESolicitar</c> o <c>autorizarComprobante</c>, sin la respuesta cruda.</summary>
/// <param name="HeaderResult">Resultado de la cabecera, si vino.</param>
/// <param name="DetailResult">Resultado del detalle, si vino.</param>
/// <param name="ResultLevel">Nivel que se evaluó: el detalle si vino, si no la cabecera.</param>
/// <param name="Errors">Errores globales, ya clasificados.</param>
/// <param name="Observations">Observaciones del comprobante, ya clasificadas.</param>
public sealed record AuthorizationEvidence(
    WsfeResult? HeaderResult,
    WsfeResult? DetailResult,
    ArcaFiscalResultLevel? ResultLevel,
    IReadOnlyList<ArcaFiscalIssue> Errors,
    IReadOnlyList<ArcaFiscalIssue> Observations)
{
    /// <summary>Resultado de la operación completa (<c>resultado</c> de WSMTXCA: <c>A</c>, <c>O</c> o <c>R</c>); siempre <see langword="null"/> en WSFE.</summary>
    public WsfeResult? OperationResult { get; init; }

    /// <summary>Errores y observaciones juntos, en ese orden.</summary>
    public IReadOnlyList<ArcaFiscalIssue> Issues => [.. Errors, .. Observations];
}

/// <summary>Un envío cuyo destino ARCA no permitió concluir.</summary>
/// <param name="Reason">Por qué no concluyó.</param>
/// <param name="Evidence">Resultados, errores y observaciones recibidos (vacíos si el envío falló antes de recibir respuesta).</param>
public sealed record IndeterminateAttempt(IndeterminateReason Reason, AuthorizationEvidence Evidence)
{
    /// <summary>Evidencia de autenticación, solo con <see cref="IndeterminateReason.AuthenticationRejected"/>.</summary>
    public ArcaAuthenticationEvidence? Authentication { get; init; }

    /// <summary>Resultado que ARCA informó (el del detalle si vino, si no el de la cabecera).</summary>
    public WsfeResult? Result { get; init; }

    /// <summary>CAE recibido, si hubo.</summary>
    public string? Cae { get; init; }

    /// <summary>Vencimiento del CAE recibido, si hubo.</summary>
    public DateOnly? CaeExpiry { get; init; }

    /// <summary>Número de comprobante recibido y válido, si hubo (solo WSMTXCA lo informa en la autorización).</summary>
    public long? VoucherNumber { get; init; }
}

/// <summary>Datos seguros de una excepción, para informar una falla sin exponer secretos ni cuerpos de respuesta.</summary>
/// <param name="Name">Nombre del tipo de la excepción.</param>
/// <param name="Message">Mensaje, redactado.</param>
public sealed record ArcaErrorMetadata(string Name, string Message)
{
    /// <summary>Código estable de <see cref="ArcaException.Code"/>, si es una excepción del SDK.</summary>
    public string? Code { get; init; }

    /// <summary>Código HTTP, si la falla fue de transporte o de respuesta.</summary>
    public int? StatusCode { get; init; }

    /// <summary>Código informado por ARCA, si lo hubo.</summary>
    public string? ProviderCode { get; init; }

    /// <summary>Extrae los datos seguros de una excepción.</summary>
    /// <param name="error">Excepción.</param>
    public static ArcaErrorMetadata From(Exception error)
    {
        ArgumentNullException.ThrowIfNull(error);
        var metadata = new ArcaErrorMetadata(error.GetType().Name, ArcaRedaction.Redact(error.Message));
        return error switch
        {
            ArcaTransportException transport => metadata with { Code = transport.Code, StatusCode = transport.StatusCode },
            ArcaInvalidSoapResponseException invalid => metadata with { Code = invalid.Code, StatusCode = invalid.StatusCode },
            ArcaSoapFaultException fault => metadata with { Code = fault.Code, ProviderCode = fault.FaultCode },
            ArcaAuthenticationException authentication => metadata with { Code = authentication.Code, ProviderCode = authentication.ProviderCode },
            ArcaServiceException service => metadata with { Code = service.Code, ProviderCode = service.ServiceCode },
            ArcaException arca => metadata with { Code = arca.Code },
            _ => metadata,
        };
    }
}

/// <summary>Qué pasó al consultar el número de un envío indeterminado.</summary>
public abstract record IndeterminateLookup
{
    private protected IndeterminateLookup()
    {
    }

    /// <summary>ARCA no tiene un comprobante en ese número.</summary>
    public sealed record NotFound : IndeterminateLookup;

    /// <summary>Hay un comprobante pero faltan campos para probar que es el enviado.</summary>
    /// <param name="Reason">Qué no se pudo verificar.</param>
    public sealed record Incomplete(string Reason) : IndeterminateLookup;

    /// <summary>La consulta falló.</summary>
    /// <param name="Error">Datos seguros de la falla.</param>
    public sealed record Failed(ArcaErrorMetadata Error) : IndeterminateLookup;

    /// <summary>El llamador canceló: la reserva queda y <c>RecoverAsync</c> la resuelve.</summary>
    public sealed record Aborted : IndeterminateLookup;

    /// <summary>Una reserva sin resolver ocupa la numeración: hay que resolver <paramref name="By"/> y reintentar.</summary>
    /// <param name="By">Clave de idempotencia que bloquea.</param>
    /// <param name="ByTaxId">CUIT del emisor bajo el que se reservó <paramref name="By"/>.</param>
    public sealed record Blocked(string By, string ByTaxId) : IndeterminateLookup;

    /// <summary>La numeración pasó de largo: esta clave ya no puede escribir; hay que usar una nueva.</summary>
    /// <param name="By">Clave que tomó el número.</param>
    /// <param name="ByTaxId">CUIT del emisor bajo el que se reservó <paramref name="By"/>.</param>
    public sealed record Superseded(string By, string ByTaxId) : IndeterminateLookup;
}
