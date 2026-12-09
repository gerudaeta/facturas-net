using Facturas.Net.Internal;

namespace Facturas.Net;

/// <summary>Se lanza cuando la respuesta SOAP contiene un <c>Fault</c>. No conserva el detalle del fault.</summary>
public sealed class ArcaSoapFaultException : ArcaException
{
    /// <summary>Inicializa la excepción.</summary>
    /// <param name="message">Mensaje del fault; se redacta.</param>
    /// <param name="faultCode">Código del fault; se redacta.</param>
    public ArcaSoapFaultException(string message, string? faultCode = null)
        : base("ARCA_SOAP_FAULT", ArcaRedaction.Redact(message))
    {
        FaultCode = faultCode is null ? null : ArcaRedaction.Redact(faultCode);
    }

    /// <summary>Código del fault (<c>faultcode</c> en SOAP 1.1), redactado.</summary>
    public string? FaultCode { get; }
}
