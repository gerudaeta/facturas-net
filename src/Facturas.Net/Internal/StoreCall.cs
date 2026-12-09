namespace Facturas.Net.Internal;

/// <summary>
/// Toda falla del store se informa como <see cref="ArcaConfigurationException"/> (<c>storeCall</c> del SDK original): una falla del store
/// nunca produce un resultado fiscal. La cancelación y <see cref="ArcaLockTimeoutException"/> pasan sin envolver.
/// </summary>
internal static class StoreCall
{
    private const string FailureMessage = "ARCA store operation failed.";

    /// <summary>Ejecuta una operación del store que devuelve un valor.</summary>
    internal static async Task<T> RunAsync<T>(Func<Task<T>> operation)
    {
        try
        {
            return await operation().ConfigureAwait(false);
        }
        catch (Exception ex) when (IsStoreFailure(ex))
        {
            throw new ArcaConfigurationException(FailureMessage, ex);
        }
    }

    /// <summary>Ejecuta una operación del store sin valor.</summary>
    internal static async Task RunAsync(Func<Task> operation)
    {
        try
        {
            await operation().ConfigureAwait(false);
        }
        catch (Exception ex) when (IsStoreFailure(ex))
        {
            throw new ArcaConfigurationException(FailureMessage, ex);
        }
    }

    /// <summary>
    /// Toma el lock de <paramref name="key"/> y ejecuta <paramref name="action"/>. Solo se envuelven las fallas de la propia adquisición:
    /// lo que lanza la acción (el trabajo de emisión) llega al llamador tal cual.
    /// </summary>
    internal static async Task<T> LockAsync<T>(IIdempotencyStore store, string key, Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken)
    {
        Exception? actionFailure = null;
        try
        {
            return await store.WithLockAsync(
                key,
                async token =>
                {
                    try
                    {
                        return await action(token).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        actionFailure = ex;
                        throw;
                    }
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (!ReferenceEquals(ex, actionFailure) && IsStoreFailure(ex))
        {
            throw new ArcaConfigurationException(FailureMessage, ex);
        }
    }

    private static bool IsStoreFailure(Exception ex) => ex is not (OperationCanceledException or ArcaLockTimeoutException);
}
