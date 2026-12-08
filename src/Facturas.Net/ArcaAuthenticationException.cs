using Facturas.Net.Internal;

namespace Facturas.Net;

/// <summary>Se lanza cuando ARCA rechaza explícitamente las credenciales o el ticket de acceso.</summary>
public sealed class ArcaAuthenticationException : ArcaException
{
    private const int MaxProviderCodeLength = 512;

    /// <summary>Inicializa la excepción.</summary>
    /// <param name="message">Mensaje descriptivo; se redacta y se trunca a 4096 caracteres.</param>
    /// <param name="reason">Motivo del rechazo.</param>
    /// <param name="service">Servicio que rechazó la autenticación.</param>
    /// <param name="operation">Operación invocada.</param>
    /// <param name="providerCode">Código informado por ARCA, si hubo; se redacta y se trunca a 512 caracteres.</param>
    /// <param name="innerException">Causa original, si existe.</param>
    public ArcaAuthenticationException(
        string message,
        ArcaAuthenticationReason reason,
        ArcaService service,
        string operation,
        string? providerCode = null,
        Exception? innerException = null)
        : base("ARCA_AUTHENTICATION_ERROR", ArcaRedaction.Redact(message), innerException)
    {
        Reason = reason;
        Service = service;
        Operation = operation;
        ProviderCode = providerCode is null ? null : ArcaRedaction.Redact(providerCode, MaxProviderCodeLength);
    }

    /// <summary>Motivo del rechazo.</summary>
    public ArcaAuthenticationReason Reason { get; }

    /// <summary>Servicio que rechazó la autenticación.</summary>
    public ArcaService Service { get; }

    /// <summary>Operación invocada.</summary>
    public string Operation { get; }

    /// <summary>Código informado por ARCA (por ejemplo <c>600</c>), redactado y acotado.</summary>
    public string? ProviderCode { get; }
}
