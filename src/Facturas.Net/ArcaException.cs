namespace Facturas.Net;

/// <summary>Excepción base de todos los errores propios del SDK.</summary>
public abstract class ArcaException : Exception
{
    /// <summary>Inicializa la excepción con un código estable y un mensaje.</summary>
    /// <param name="code">Código de error estable, apto para comparar en código cliente.</param>
    /// <param name="message">Mensaje descriptivo; nunca debe incluir claves ni certificados.</param>
    /// <param name="innerException">Causa original, si existe; nunca debe incluir secretos.</param>
    protected ArcaException(string code, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        Code = code;
    }

    /// <summary>Código de error estable.</summary>
    public string Code { get; }
}
