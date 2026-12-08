using System.Collections.Concurrent;

namespace Facturas.Net;

/// <summary>Caché de tickets en memoria del proceso, segura para uso concurrente. Reiniciar el proceso exige un nuevo login.</summary>
public sealed class InMemoryTokenCache : ITokenCache
{
    private readonly ConcurrentDictionary<string, WsaaTicket> _tickets = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public ValueTask<WsaaTicket?> GetAsync(string key, CancellationToken cancellationToken) =>
        new(_tickets.GetValueOrDefault(key));

    /// <inheritdoc />
    public ValueTask SetAsync(string key, WsaaTicket ticket, CancellationToken cancellationToken)
    {
        _tickets[key] = ticket;
        return ValueTask.CompletedTask;
    }
}
