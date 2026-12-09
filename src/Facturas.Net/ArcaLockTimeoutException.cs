namespace Facturas.Net;

/// <summary>Motivo por el que no se obtuvo un lock del store de idempotencia.</summary>
public enum ArcaLockTimeoutReason
{
    /// <summary>El lock siguió tomado por otro titular durante todo el tiempo de espera.</summary>
    Held,
}

/// <summary>
/// Se lanza cuando el lock del store de idempotencia siguió tomado más allá del tiempo de espera: no se hizo ningún trabajo ni se reservó nada.
/// Que el llamador cancele la espera no lanza esta excepción sino <see cref="OperationCanceledException"/>.
/// </summary>
public sealed class ArcaLockTimeoutException : ArcaException
{
    /// <summary>Inicializa la excepción.</summary>
    /// <param name="message">Mensaje descriptivo; nunca debe nombrar la clave del lock, que contiene el CUIT del contribuyente.</param>
    /// <param name="reason">Motivo.</param>
    /// <param name="innerException">Causa original, si existe.</param>
    public ArcaLockTimeoutException(string message, ArcaLockTimeoutReason reason = ArcaLockTimeoutReason.Held, Exception? innerException = null)
        : base("ARCA_LOCK_TIMEOUT", message, innerException)
    {
        Reason = reason;
    }

    /// <summary>Motivo.</summary>
    public ArcaLockTimeoutReason Reason { get; }
}
