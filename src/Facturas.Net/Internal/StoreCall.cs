using Microsoft.Extensions.Logging;

namespace Facturas.Net.Internal;

/// <summary>
/// Toda falla del store se informa como <see cref="ArcaConfigurationException"/> (<c>storeCall</c> del SDK original): una falla del store
/// nunca produce un resultado fiscal. La cancelación y <see cref="ArcaLockTimeoutException"/> pasan sin envolver. Excepción deliberada
/// (<see cref="LockAsync{T}"/>): una vez que la acción bajo lock terminó, lo que lance el store después no reemplaza su resultado.
/// </summary>
internal static partial class StoreCall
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
    /// lo que lanza la acción (el trabajo de emisión) llega al llamador tal cual, y la cancelación y <see cref="ArcaLockTimeoutException"/> antes de que
    /// la acción termine pasan sin envolver. Si la acción ya terminó, cualquier cosa que lance el store después (falla, cancelación o timeout) se registra
    /// y se devuelve su resultado: descartarlo ocultaría un resultado fiscal ya producido (desvío deliberado del original).
    /// </summary>
    internal static async Task<T> LockAsync<T>(IIdempotencyStore store, string key, Func<CancellationToken, Task<T>> action, ILogger logger, CancellationToken cancellationToken)
    {
        Exception? actionFailure = null;
        var completed = false;
        T? result = default;
        try
        {
            return await store.WithLockAsync(
                key,
                async token =>
                {
                    try
                    {
                        var value = await action(token).ConfigureAwait(false);
                        result = value;
                        completed = true;
                        return value;
                    }
                    catch (Exception ex)
                    {
                        actionFailure = ex;
                        throw;
                    }
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (completed)
        {
            // La acción ya terminó: nada de lo que lance el store después (falla, cancelación o timeout del lock) reemplaza su resultado.
            LogReleaseFailed(logger, ex);
            return result!;
        }
        catch (Exception ex) when (!ReferenceEquals(ex, actionFailure) && IsStoreFailure(ex))
        {
            throw new ArcaConfigurationException(FailureMessage, ex);
        }
    }

    [LoggerMessage(EventId = 40, Level = LogLevel.Warning, Message = "ARCA store failed after the locked operation completed; its result is returned")]
    private static partial void LogReleaseFailed(ILogger logger, Exception exception);

    private static bool IsStoreFailure(Exception ex) => ex is not (OperationCanceledException or ArcaLockTimeoutException);
}
