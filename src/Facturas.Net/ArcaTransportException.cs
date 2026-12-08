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
    public ArcaTransportException(
        string message,
        Exception? innerException = null,
        int? statusCode = null,
        string? contentType = null,
        int? responseBodyLength = null,
        string? responseBodyPreview = null)
        : base("ARCA_TRANSPORT_ERROR", message, innerException)
    {
        StatusCode = statusCode;
        ContentType = contentType;
        ResponseBodyLength = responseBodyLength;
        ResponseBodyPreview = responseBodyPreview is null ? null : ArcaRedaction.Redact(responseBodyPreview);
    }

    /// <summary>Código de estado HTTP, si hubo respuesta.</summary>
    public int? StatusCode { get; }

    /// <summary>Content-Type de la respuesta, si hubo.</summary>
    public string? ContentType { get; }

    /// <summary>Largo del cuerpo de la respuesta, si hubo.</summary>
    public int? ResponseBodyLength { get; }

    /// <summary>Vista previa redactada del cuerpo de la respuesta (máximo 4096 caracteres).</summary>
    public string? ResponseBodyPreview { get; }
}
