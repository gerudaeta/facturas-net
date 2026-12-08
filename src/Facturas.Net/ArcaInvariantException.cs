namespace Facturas.Net;

/// <summary>
/// Se lanza cuando el propio SDK produce un comprobante que no supera su validación: es un defecto del SDK, no del input del llamador.
/// </summary>
public sealed class ArcaInvariantException : ArcaException
{
    /// <summary>Código estable de esta excepción, el mismo <c>ARCA_ISSUE_INVARIANT</c> del SDK original.</summary>
    public const string ErrorCode = "ARCA_ISSUE_INVARIANT";

    /// <summary>Inicializa la excepción.</summary>
    /// <param name="message">Mensaje descriptivo.</param>
    /// <param name="innerException">Causa original, si existe.</param>
    public ArcaInvariantException(string message, Exception? innerException = null)
        : base(ErrorCode, message, innerException)
    {
    }
}
