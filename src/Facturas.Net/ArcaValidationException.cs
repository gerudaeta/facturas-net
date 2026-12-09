namespace Facturas.Net;

/// <summary>
/// Se lanza cuando el input del llamador es inválido o está incompleto. Desde las operaciones de emisión implica que
/// <b>no</b> se envió ninguna solicitud de autorización a ARCA.
/// </summary>
public sealed class ArcaValidationException : ArcaException
{
    /// <summary>Inicializa la excepción.</summary>
    /// <param name="code">Uno de los códigos de <see cref="ArcaValidationCodes"/>.</param>
    /// <param name="message">Mensaje descriptivo.</param>
    /// <param name="field">Campo del input que falló, si corresponde.</param>
    /// <param name="expected">Descripción de lo que se esperaba, si corresponde.</param>
    /// <param name="window">Ventana de fechas aceptada; solo con <see cref="ArcaValidationCodes.DateOutsideWindow"/>.</param>
    /// <param name="innerException">Causa original, si existe.</param>
    public ArcaValidationException(
        string code,
        string message,
        string? field = null,
        string? expected = null,
        (DateOnly From, DateOnly To)? window = null,
        Exception? innerException = null)
        : base(code, message, innerException)
    {
        Field = field;
        Expected = expected;
        Window = window;
    }

    /// <summary>Campo del input que falló, por ejemplo <c>items[0].gross</c>.</summary>
    public string? Field { get; }

    /// <summary>Descripción de lo que se esperaba.</summary>
    public string? Expected { get; }

    /// <summary>Con <see cref="ArcaValidationCodes.DateOutsideWindow"/>, el primer y el último día que ARCA acepta (ambos inclusive).</summary>
    public (DateOnly From, DateOnly To)? Window { get; }
}
