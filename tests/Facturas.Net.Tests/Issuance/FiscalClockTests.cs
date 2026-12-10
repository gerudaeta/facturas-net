using AwesomeAssertions;
using Facturas.Net.Internal;
using Microsoft.Extensions.Time.Testing;

namespace Facturas.Net.Tests.Issuance;

public class FiscalClockTests
{
    private static TimeZoneInfo Missing(string id) => throw new TimeZoneNotFoundException(id);

    private static TimeZoneInfo Invalid(string id) => throw new InvalidTimeZoneException(id);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ResolveZone_WithoutTimeZoneData_FallsBackToAFixedMinusThree(bool notFound)
    {
        var zone = FiscalClock.ResolveZone(notFound ? Missing : Invalid);

        zone.GetUtcOffset(new DateTimeOffset(2026, 1, 15, 12, 0, 0, TimeSpan.Zero)).Should().Be(TimeSpan.FromHours(-3));
        zone.GetUtcOffset(new DateTimeOffset(2026, 7, 15, 12, 0, 0, TimeSpan.Zero)).Should().Be(TimeSpan.FromHours(-3));
    }

    [Theory]
    [InlineData("2026-03-05T02:59:59Z", "2026-03-04")]
    [InlineData("2026-03-05T03:00:00Z", "2026-03-05")]
    public void Today_WithTheFallbackZone_ChangesDayAt0300Utc(string now, string expected)
    {
        var zone = FiscalClock.ResolveZone(Missing);
        var clock = new FakeTimeProvider(DateTimeOffset.Parse(now, System.Globalization.CultureInfo.InvariantCulture));

        FiscalClock.Today(clock, zone).Should().Be(DateOnly.Parse(expected, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void ResolveZone_WithALookupThatSucceeds_ReturnsThatSameZone()
    {
        var known = TimeZoneInfo.CreateCustomTimeZone("known", TimeSpan.FromHours(-5), "known", "known");

        FiscalClock.ResolveZone(_ => known).Should().BeSameAs(known);
    }

    [Fact]
    public void ResolveZone_WithTheRealLookup_IsMinusThreeAtAFixedInstant()
    {
        var zone = FiscalClock.ResolveZone(TimeZoneInfo.FindSystemTimeZoneById);

        zone.GetUtcOffset(new DateTimeOffset(2026, 3, 4, 12, 0, 0, TimeSpan.Zero)).Should().Be(TimeSpan.FromHours(-3));
    }
}
