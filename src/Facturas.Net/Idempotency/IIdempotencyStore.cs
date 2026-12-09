namespace Facturas.Net;

/// <summary>
/// Almacén durable de los registros de idempotencia de la emisión. El SDK solo define esta interfaz (y una implementación en memoria,
/// <see cref="InMemoryIdempotencyStore"/>, para tests y ejemplos): cada aplicación aporta la suya sobre su base de datos o caché.
/// </summary>
/// <remarks>
/// <para>Contrato:</para>
/// <list type="bullet">
/// <item><description>Los valores son cadenas opacas (el SDK guarda JSON); el store no las interpreta.</description></item>
/// <item><description>No hay vencimiento (TTL): un registro vive hasta que <see cref="DeleteAsync"/> lo borra. El SDK nunca borra reservas.</description></item>
/// <item><description><see cref="AddAsync"/> debe ser atómico: de N llamadas concurrentes con la misma clave, exactamente una devuelve <see langword="true"/>. Es el único mecanismo que decide quién gana una reserva.</description></item>
/// <item><description><see cref="SetAsync"/> es un upsert (el último escritor gana); no es compare-and-set.</description></item>
/// <item><description><see cref="WithLockAsync{T}"/> debe dar exclusión mutua entre procesos. El lease (que el titular lo pierda si muere y lo renueve mientras trabaja) es responsabilidad de cada implementación.</description></item>
/// <item><description>Cualquier excepción de un método se informa al llamador como <see cref="ArcaConfigurationException"/>: una falla del store nunca produce un resultado fiscal.</description></item>
/// </list>
/// </remarks>
public interface IIdempotencyStore
{
    /// <summary>Lee el valor de una clave.</summary>
    /// <param name="key">Clave.</param>
    /// <param name="cancellationToken">Token de cancelación.</param>
    /// <returns>El valor, o <see langword="null"/> si la clave no existe.</returns>
    Task<string?> GetAsync(string key, CancellationToken cancellationToken = default);

    /// <summary>Escribe el valor de una clave, reemplazando el anterior si lo había.</summary>
    /// <param name="key">Clave.</param>
    /// <param name="value">Valor.</param>
    /// <param name="cancellationToken">Token de cancelación.</param>
    Task SetAsync(string key, string value, CancellationToken cancellationToken = default);

    /// <summary>Crea una clave solo si no existe, de forma atómica.</summary>
    /// <param name="key">Clave.</param>
    /// <param name="value">Valor.</param>
    /// <param name="cancellationToken">Token de cancelación.</param>
    /// <returns><see langword="true"/> si la creó; <see langword="false"/> si ya existía (el valor existente no cambia).</returns>
    Task<bool> AddAsync(string key, string value, CancellationToken cancellationToken = default);

    /// <summary>Borra una clave; no hace nada si no existe.</summary>
    /// <param name="key">Clave.</param>
    /// <param name="cancellationToken">Token de cancelación.</param>
    Task DeleteAsync(string key, CancellationToken cancellationToken = default);

    /// <summary>
    /// Ejecuta <paramref name="action"/> con exclusión mutua entre procesos sobre <paramref name="key"/>. Cancelar <paramref name="cancellationToken"/>
    /// solo corta la espera (lanza <see cref="OperationCanceledException"/> y la acción no corre); una vez tomado el lock, la acción corre hasta el final
    /// y recibe el mismo token. Si el lock sigue tomado más allá del tiempo de espera, lanza <see cref="ArcaLockTimeoutException"/>.
    /// </summary>
    /// <typeparam name="T">Tipo del resultado de la acción.</typeparam>
    /// <param name="key">Clave del lock.</param>
    /// <param name="action">Trabajo a ejecutar bajo el lock.</param>
    /// <param name="cancellationToken">Token de cancelación.</param>
    /// <returns>El resultado de la acción.</returns>
    Task<T> WithLockAsync<T>(string key, Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken = default);
}
