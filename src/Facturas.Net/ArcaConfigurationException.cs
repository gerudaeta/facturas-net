namespace Facturas.Net;

/// <summary>Se lanza cuando la configuración del SDK es inválida o está incompleta.</summary>
public sealed class ArcaConfigurationException : ArcaException
{
    /// <summary>Inicializa la excepción con un mensaje.</summary>
    /// <param name="message">Mensaje descriptivo; nunca incluye el contenido de claves ni certificados.</param>
    /// <param name="innerException">Causa original, si existe.</param>
    public ArcaConfigurationException(string message, Exception? innerException = null)
        : base("ARCA_CONFIGURATION_ERROR", message, innerException)
    {
    }
}
