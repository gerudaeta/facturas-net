namespace Facturas.Net.Tests.Support;

/// <summary>Store que delega en otro, pero sirve una sola vez un valor viejo para una clave: la lectura de una reserva antes de que un reintento la mueva bajo el lock.</summary>
internal sealed class StaleOnceStore(IIdempotencyStore inner) : IIdempotencyStore
{
    private readonly object _gate = new();
    private readonly Dictionary<string, string> _stale = [];

    /// <summary>La próxima lectura de <paramref name="key"/> devuelve <paramref name="value"/>; las siguientes, lo que haya en el store.</summary>
    public void ServeOnce(string key, string value)
    {
        lock (_gate)
        {
            _stale[key] = value;
        }
    }

    public Task<string?> GetAsync(string key, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (_stale.Remove(key, out var value))
            {
                return Task.FromResult<string?>(value);
            }
        }

        return inner.GetAsync(key, cancellationToken);
    }

    public Task SetAsync(string key, string value, CancellationToken cancellationToken = default) => inner.SetAsync(key, value, cancellationToken);

    public Task<bool> AddAsync(string key, string value, CancellationToken cancellationToken = default) => inner.AddAsync(key, value, cancellationToken);

    public Task DeleteAsync(string key, CancellationToken cancellationToken = default) => inner.DeleteAsync(key, cancellationToken);

    public Task<T> WithLockAsync<T>(string key, Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken = default) =>
        inner.WithLockAsync(key, action, cancellationToken);
}
