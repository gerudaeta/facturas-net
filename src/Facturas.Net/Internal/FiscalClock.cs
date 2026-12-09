namespace Facturas.Net.Internal;

/// <summary>Fecha fiscal: el día calendario en <c>America/Argentina/Buenos_Aires</c>, a partir del <see cref="TimeProvider"/> inyectado.</summary>
internal static class FiscalClock
{
    private const string FiscalTimeZoneId = "America/Argentina/Buenos_Aires";

    private static readonly TimeZoneInfo _zone = TimeZoneInfo.FindSystemTimeZoneById(FiscalTimeZoneId);

    /// <summary>Hoy en la zona fiscal.</summary>
    internal static DateOnly Today(TimeProvider timeProvider) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(timeProvider.GetUtcNow(), _zone).DateTime);
}
