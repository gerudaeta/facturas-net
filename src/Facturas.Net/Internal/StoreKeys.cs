using System.Globalization;

namespace Facturas.Net.Internal;

/// <summary>Claves del store de idempotencia (<c>arca:v1:*</c>), con el mismo formato que el SDK original.</summary>
internal static class StoreKeys
{
    private const string Prefix = "arca:v1:";

    /// <summary>Reserva de una clave de idempotencia.</summary>
    internal static string Attempt(ArcaEnvironment environment, string taxId, string key) =>
        $"{Prefix}attempt:{Name(environment)}:{taxId}:{key}";

    /// <summary>Resolución ya registrada (conflicto o desplazamiento) de una clave de idempotencia.</summary>
    internal static string Settled(ArcaEnvironment environment, string taxId, string key) =>
        $"{Prefix}settled:{Name(environment)}:{taxId}:{key}";

    /// <summary>Marcador de la última reserva reclamada sobre una numeración.</summary>
    internal static string Sequence(ArcaEnvironment environment, string ownerTaxId, int salesPoint, int voucherType) =>
        string.Create(CultureInfo.InvariantCulture, $"{Prefix}sequence:{Name(environment)}:{ownerTaxId}:{salesPoint}:{voucherType}");

    /// <summary>Lock de una numeración.</summary>
    internal static string SequenceLock(ArcaEnvironment environment, string ownerTaxId, int salesPoint, int voucherType) =>
        string.Create(CultureInfo.InvariantCulture, $"{Prefix}lock:sequence:{Name(environment)}:{ownerTaxId}:{salesPoint}:{voucherType}");

    private static string Name(ArcaEnvironment environment) => environment.ToString().ToLowerInvariant();
}
