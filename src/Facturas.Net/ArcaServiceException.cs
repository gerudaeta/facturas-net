using Facturas.Net.Internal;

namespace Facturas.Net;

/// <summary>Se lanza cuando un servicio fiscal de ARCA responde con errores de dominio en una operación de consulta.</summary>
public sealed class ArcaServiceException : ArcaException
{
    /// <summary>Inicializa la excepción.</summary>
    /// <param name="message">Mensaje descriptivo; se redacta.</param>
    /// <param name="serviceCode">Código del primer error informado por ARCA, si hubo.</param>
    /// <param name="service">Servicio que respondió.</param>
    /// <param name="operation">Operación invocada.</param>
    /// <param name="issues">Todos los errores informados por ARCA.</param>
    public ArcaServiceException(
        string message,
        string? serviceCode,
        ArcaService service,
        string operation,
        IReadOnlyList<ArcaFiscalIssue> issues)
        : base("ARCA_SERVICE_ERROR", ArcaRedaction.Redact(message))
    {
        ServiceCode = serviceCode;
        Service = service;
        Operation = operation;
        Issues = issues;
    }

    /// <summary>Código del primer error informado por ARCA.</summary>
    public string? ServiceCode { get; }

    /// <summary>Servicio que respondió.</summary>
    public ArcaService Service { get; }

    /// <summary>Operación invocada.</summary>
    public string Operation { get; }

    /// <summary>Todos los errores informados por ARCA, en orden.</summary>
    public IReadOnlyList<ArcaFiscalIssue> Issues { get; }
}
