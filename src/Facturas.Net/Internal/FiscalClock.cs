namespace Facturas.Net.Internal;

/// <summary>Fecha fiscal: el día calendario en <c>America/Argentina/Buenos_Aires</c>, a partir del <see cref="TimeProvider"/> inyectado.</summary>
internal static class FiscalClock
{
    private const string FiscalTimeZoneId = "America/Argentina/Buenos_Aires";
    private const string FallbackTimeZoneId = "UTC-03:00";

    private static readonly TimeZoneInfo _zone = ResolveZone(TimeZoneInfo.FindSystemTimeZoneById);

    /// <summary>Hoy en la zona fiscal.</summary>
    internal static DateOnly Today(TimeProvider timeProvider) => Today(timeProvider, _zone);

    /// <summary>Hoy en la zona indicada.</summary>
    internal static DateOnly Today(TimeProvider timeProvider, TimeZoneInfo zone) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(timeProvider.GetUtcNow(), zone).DateTime);

    /// <summary>
    /// Resuelve la zona fiscal con <paramref name="lookup"/>. Si el host no tiene la base de zonas horarias, usa UTC-3 fijo:
    /// Argentina no aplica horario de verano desde 2009.
    /// </summary>
    internal static TimeZoneInfo ResolveZone(Func<string, TimeZoneInfo> lookup)
    {
        try
        {
            return lookup(FiscalTimeZoneId);
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return TimeZoneInfo.CreateCustomTimeZone(FallbackTimeZoneId, TimeSpan.FromHours(-3), FallbackTimeZoneId, FallbackTimeZoneId);
        }
    }
}
