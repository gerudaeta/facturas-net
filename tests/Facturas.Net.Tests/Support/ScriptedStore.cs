namespace Facturas.Net.Tests.Support;

/// <summary>Operación del store que un <see cref="ScriptedStore"/> puede hacer fallar.</summary>
internal enum StoreOp
{
    Get,
    Set,
    Add,
}

/// <summary>
/// Store que delega en otro y cuenta lecturas por clave. Permite hacer fallar una operación una sola vez, antes de delegar (la escritura se pierde)
/// o después (la escritura queda hecha y el proceso "muere"), para simular una conexión caída o un crash.
/// </summary>
internal sealed class ScriptedStore(IIdempotencyStore inner) : IIdempotencyStore
{
    private readonly object _gate = new();
    private readonly List<Rule> _rules = [];
    private readonly Dictionary<string, int> _reads = [];

    /// <summary>Cantidad de lecturas de la clave.</summary>
    public int Reads(string key)
    {
        lock (_gate)
        {
            return _reads.GetValueOrDefault(key);
        }
    }

    /// <summary>Reinicia el contador de lecturas.</summary>
    public void ResetReads()
    {
        lock (_gate)
        {
            _reads.Clear();
        }
    }

    /// <summary>La próxima operación que coincida (tras saltear <paramref name="skip"/>) falla sin llegar al store.</summary>
    public void FailOnce(StoreOp op, Func<string, bool> match, int skip = 0, Exception? failure = null)
    {
        lock (_gate)
        {
            _rules.Add(new Rule(op, match, skip, After: false) { Failure = failure });
        }
    }

    /// <summary>La próxima operación que coincida se aplica al store y después falla, como un proceso que muere a mitad de camino.</summary>
    public void FailAfterOnce(StoreOp op, Func<string, bool> match)
    {
        lock (_gate)
        {
            _rules.Add(new Rule(op, match, 0, After: true));
        }
    }

    public async Task<string?> GetAsync(string key, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            _reads[key] = _reads.GetValueOrDefault(key) + 1;
        }

        Before(StoreOp.Get, key, out var after);
        var value = await inner.GetAsync(key, cancellationToken);
        after();
        return value;
    }

    public async Task SetAsync(string key, string value, CancellationToken cancellationToken = default)
    {
        Before(StoreOp.Set, key, out var after);
        await inner.SetAsync(key, value, cancellationToken);
        after();
    }

    public async Task<bool> AddAsync(string key, string value, CancellationToken cancellationToken = default)
    {
        Before(StoreOp.Add, key, out var after);
        var added = await inner.AddAsync(key, value, cancellationToken);
        after();
        return added;
    }

    public Task DeleteAsync(string key, CancellationToken cancellationToken = default) => inner.DeleteAsync(key, cancellationToken);

    public Task<T> WithLockAsync<T>(string key, Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken = default) =>
        inner.WithLockAsync(key, action, cancellationToken);

    private void Before(StoreOp op, string key, out Action after)
    {
        Rule? fired = null;
        lock (_gate)
        {
            foreach (var rule in _rules)
            {
                if (rule.Op != op || !rule.Match(key))
                {
                    continue;
                }

                if (rule.Skipped < rule.Skip)
                {
                    rule.Skipped++;
                    continue;
                }

                fired = rule;
                break;
            }

            if (fired is not null)
            {
                _rules.Remove(fired);
            }
        }

        if (fired is { After: false })
        {
            throw fired.Failure ?? new InvalidOperationException("connection lost");
        }

        after = fired is { After: true } ? () => throw new InvalidOperationException("process lost") : () => { };
    }

    private sealed record Rule(StoreOp Op, Func<string, bool> Match, int Skip, bool After)
    {
        public int Skipped { get; set; }

        public Exception? Failure { get; init; }
    }
}
