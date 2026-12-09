using AwesomeAssertions;
using Facturas.Net.Internal;

namespace Facturas.Net.Tests.Issuance;

public class VoucherDateWindowTests
{
    private static readonly DateOnly _today = new(2026, 9, 26);

    private static void Check(string voucherDate, Concept concept) =>
        VoucherDateWindow.Assert(DateOnly.Parse(voucherDate, System.Globalization.CultureInfo.InvariantCulture), VoucherType.InvoiceB, concept, IssuanceService.Wsfe, _today);

    [Theory]
    [InlineData(Concept.Products, "2026-09-21", "2026-09-30", "2026-09-20", "2026-10-01")]
    [InlineData(Concept.Services, "2026-09-16", "2026-10-06", "2026-09-15", "2026-10-07")]
    [InlineData(Concept.ProductsAndServices, "2026-09-16", "2026-10-06", "2026-09-15", "2026-10-07")]
    public void Window_AcceptsFromItsFirstThroughItsLastDay(Concept concept, string first, string last, string before, string after)
    {
        FluentActions.Invoking(() => Check(first, concept)).Should().NotThrow();
        FluentActions.Invoking(() => Check(last, concept)).Should().NotThrow();
        foreach (var outside in new[] { before, after })
        {
            FluentActions.Invoking(() => Check(outside, concept)).Should().Throw<ArcaValidationException>()
                .Which.Should().Match<ArcaValidationException>(e => e.Code == ArcaValidationCodes.DateOutsideWindow && e.Field == "date");
        }
    }

    [Fact]
    public void Products_DoNotRunIntoTheNextMonthButMayLookBackIntoThePrevious()
    {
        var error = FluentActions.Invoking(() => Check("2026-10-01", Concept.Products)).Should().Throw<ArcaValidationException>().Which;

        error.Message.Should().Be("date must be from 2026-09-21 through 2026-09-30, the window ARCA accepts on 2026-09-26.");
        error.Expected.Should().Be("a date from 2026-09-21 through 2026-09-30");
        error.Window.Should().Be((new DateOnly(2026, 9, 21), new DateOnly(2026, 9, 30)));

        FluentActions.Invoking(() => VoucherDateWindow.Assert(new DateOnly(2026, 8, 27), VoucherType.InvoiceB, Concept.Products, IssuanceService.Wsfe, new DateOnly(2026, 9, 1)))
            .Should().NotThrow();
    }

    [Fact]
    public void For_ReturnsTheSameWindowTheCheckApplies()
    {
        VoucherDateWindow.For(Concept.Products, _today).Should().Be(new VoucherDateWindow(new DateOnly(2026, 9, 21), new DateOnly(2026, 9, 30)));
        VoucherDateWindow.For(Concept.Services, _today).Should().Be(new VoucherDateWindow(new DateOnly(2026, 9, 16), new DateOnly(2026, 10, 6)));
        FluentActions.Invoking(() => VoucherDateWindow.For((Concept)0, _today)).Should().Throw<ArcaValidationException>()
            .Which.Field.Should().Be("concept");
    }
}
