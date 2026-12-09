using Facturas.Net.Internal;

namespace Facturas.Net;

/// <summary>Se lanza cuando falla el transporte HTTP hacia ARCA (red, timeout o HTTP no exitoso sin XML).</summary>
public sealed class ArcaTransportException : ArcaException
{
    /// <summary>Inicializa la excepción.</summary>
    /// <param name="message">Mensaje descriptivo.</param>
    /// <param name="innerException">Causa original, si existe.</param>
    /// <param name="statusCode">Código HTTP de la respuesta, si hubo.</param>
    /// <param name="contentType">Content-Type de la respuesta, si hubo.</param>
    /// <param name="responseBodyLength">Largo del cuerpo de la respuesta, si hubo.</param>
    /// <param name="responseBodyPreview">Vista previa del cuerpo; se redacta y se trunca a 4096 caracteres.</param>
    /// <param name="requestMayHaveBeenSent">Ver <see cref="RequestMayHaveBeenSent"/>; por defecto <see langword="true"/> (el caso incierto).</param>
    public ArcaTransportException(
        string message,
        Exception? innerException = null,
        int? statusCode = null,
        string? contentType = null,
        int? responseBodyLength = null,
        string? responseBodyPreview = null,
        bool requestMayHaveBeenSent = true)
        : base("ARCA_TRANSPORT_ERROR", message, innerException)
    {
        RequestMayHaveBeenSent = requestMayHaveBeenSent;
        StatusCode = statusCode;
        ContentType = contentType;
        ResponseBodyLength = responseBodyLength;
        ResponseBodyPreview = responseBodyPreview is null ? null : ArcaRedaction.Redact(responseBodyPreview);
    }

    /// <summary>
    /// Indica si ARCA puede haber recibido el request. Es <see langword="false"/> solo cuando hay certeza de que no salió:
    /// falló la resolución de DNS, la conexión fue rechazada o el handshake TLS falló (<see cref="HttpRequestError.NameResolutionError"/>,
    /// <see cref="HttpRequestError.ConnectionError"/>, <see cref="HttpRequestError.SecureConnectionError"/>).
    /// La cancelación del llamador no llega acá: lanza <see cref="OperationCanceledException"/>. Es <see langword="true"/> en todo lo demás (timeout,
    /// conexión cortada a mitad del request, respuesta truncada, HTTP no exitoso sin XML o causa desconocida).
    /// </summary>
    public bool RequestMayHaveBeenSent { get; }

    /// <summary>Código de estado HTTP, si hubo respuesta.</summary>
    public int? StatusCode { get; }

    /// <summary>Content-Type de la respuesta, si hubo.</summary>
    public string? ContentType { get; }

    /// <summary>Largo del cuerpo de la respuesta, si hubo.</summary>
    public int? ResponseBodyLength { get; }

    /// <summary>Vista previa redactada del cuerpo de la respuesta (máximo 4096 caracteres).</summary>
    public string? ResponseBodyPreview { get; }
}
