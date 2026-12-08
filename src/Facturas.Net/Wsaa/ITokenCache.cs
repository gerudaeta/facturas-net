namespace Facturas.Net;

/// <summary>
/// Caché de tickets de WSAA. La implementación por defecto (<see cref="InMemoryTokenCache"/>) vive solo en el proceso;
/// en despliegues con varios procesos o serverless hay que proveer una implementación durable.
/// Si el almacenamiento es persistente, la implementación es responsable de protegerlo (el ticket es un secreto).
/// </summary>
public interface ITokenCache
{
    /// <summary>Lee el ticket guardado para la clave, o <see langword="null"/> si no hay. No valida el vencimiento.</summary>
    /// <param name="key">Clave <c>{entorno}:{servicio}:{sha256 del certificado}</c>.</param>
    /// <param name="cancellationToken">Cancelación de la operación.</param>
    /// <returns>El ticket guardado, si existe.</returns>
    ValueTask<WsaaTicket?> GetAsync(string key, CancellationToken cancellationToken);

    /// <summary>Guarda el ticket para la clave, reemplazando el anterior.</summary>
    /// <param name="key">Clave <c>{entorno}:{servicio}:{sha256 del certificado}</c>.</param>
    /// <param name="ticket">Ticket recién obtenido.</param>
    /// <param name="cancellationToken">Cancelación de la operación.</param>
    /// <returns>Una tarea que completa al guardar.</returns>
    ValueTask SetAsync(string key, WsaaTicket ticket, CancellationToken cancellationToken);
}
