using System.Collections.Concurrent;

namespace Facturas.Net;

/// <summary>
/// Store de idempotencia en memoria y en proceso, seguro para uso concurrente. Sirve para tests y ejemplos: los registros no sobreviven
/// a un reinicio ni se comparten entre procesos, así que no protege una emisión real repartida en varias instancias.
/// </summary>
public sealed class InMemoryIdempotencyStore : IIdempotencyStore
{
    /// <summary>Tiempo máximo que <see cref="WithLockAsync{T}"/> espera un lock tomado antes de lanzar <see cref="ArcaLockTimeoutException"/>.</summary>
    public static readonly TimeSpan LockTimeout = TimeSpan.FromSeconds(120);

    private readonly ConcurrentDictionary<string, string> _values = new(StringComparer.Ordinal);
    private readonly Dictionary<string, LockEntry> _locks = new(StringComparer.Ordinal);
    private readonly TimeProvider _timeProvider;

    /// <summary>Crea un store vacío.</summary>
    /// <param name="timeProvider">Fuente de tiempo del tiempo de espera de los locks; por defecto, el reloj del sistema.</param>
    public InMemoryIdempotencyStore(TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public Task<string?> GetAsync(string key, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_values.TryGetValue(key, out var value) ? value : null);
    }

    /// <inheritdoc />
    public Task SetAsync(string key, string value, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _values[key] = value;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<bool> AddAsync(string key, string value, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_values.TryAdd(key, value));
    }

    /// <inheritdoc />
    public Task DeleteAsync(string key, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _values.TryRemove(key, out _);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task<T> WithLockAsync<T>(string key, Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        cancellationToken.ThrowIfCancellationRequested();
        var entry = Rent(key);
        var acquired = false;
        try
        {
            await WaitAsync(entry.Gate, cancellationToken).ConfigureAwait(false);
            acquired = true;
            // El token se disparó justo cuando se ganó el lock: se devuelve antes de hacer cualquier trabajo.
            cancellationToken.ThrowIfCancellationRequested();
            return await action(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (acquired)
            {
                entry.Gate.Release();
            }

            Return(key, entry);
        }
    }

    private async Task WaitAsync(SemaphoreSlim gate, CancellationToken cancellationToken)
    {
        using var timeout = new CancellationTokenSource(LockTimeout, _timeProvider);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        try
        {
            await gate.WaitAsync(linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Mensaje fijo: la clave del lock lleva el CUIT del contribuyente y no debe filtrarse.
            throw new ArcaLockTimeoutException("ARCA store lock stayed held; no work was attempted.", ArcaLockTimeoutReason.Held);
        }
    }

    private LockEntry Rent(string key)
    {
        lock (_locks)
        {
            if (!_locks.TryGetValue(key, out var entry))
            {
                entry = new LockEntry();
                _locks[key] = entry;
            }

            entry.Users++;
            return entry;
        }
    }

    private void Return(string key, LockEntry entry)
    {
        lock (_locks)
        {
            if (--entry.Users == 0)
            {
                _locks.Remove(key);
                entry.Gate.Dispose();
            }
        }
    }

    private sealed class LockEntry
    {
        internal SemaphoreSlim Gate { get; } = new(1, 1);

        internal int Users { get; set; }
    }
}
