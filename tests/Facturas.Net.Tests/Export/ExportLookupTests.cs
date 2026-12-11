using AwesomeAssertions;
using Facturas.Net.Tests.Support;

namespace Facturas.Net.Tests.Export;

/// <summary>Bloques "export consultations" y "export input checks" del original, más los rechazos cruzados entre los lectores domésticos y los de exportación.</summary>
public class ExportLookupTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RoutesTypes19To21ToWsfex()
    {
        using var fixture = new WsfexFixture();
        await fixture.Client.IssueAsync(WsfexFixture.Services(), cancellationToken: Ct);

        var last = await fixture.Client.LastAuthorizedAsync(5, VoucherType.ExportInvoiceE, cancellationToken: Ct);
        var found = await fixture.Client.LookupExportAsync(new VoucherCoordinates(5, VoucherType.ExportInvoiceE, 1), cancellationToken: Ct);
        var missing = await fixture.Client.LookupExportAsync(new VoucherCoordinates(5, VoucherType.ExportInvoiceE, 2), cancellationToken: Ct);

        last.Should().Be(1);
        found.Should().NotBeNull();
        found!.VoucherClass.Should().Be("E");
        (found.Number, found.RequestId, found.TotalAmount, found.Date, found.ExchangeRate).Should().Be((1L, 41L, 150_000L, new DateOnly(2026, 10, 2), 1450.5m));
        (found.Cae, found.CaeExpiry, found.Result, found.SalesPoint, found.VoucherType).Should().Be(("75123456789012", new DateOnly(2026, 10, 12), "A", 5, 19));
        missing.Should().BeNull();
        fixture.Arca.CallCount(FakeWsfex.Query).Should().Be(2);
        fixture.Arca.VerifyOnlyWsfex();
    }

    [Theory]
    [InlineData(VoucherType.ExportInvoiceE)]
    [InlineData(VoucherType.ExportDebitNoteE)]
    [InlineData(VoucherType.ExportCreditNoteE)]
    public async Task LastAuthorized_RoutesEveryExportTypeToWsfex(VoucherType type)
    {
        using var fixture = new WsfexFixture();

        (await fixture.Client.LastAuthorizedAsync(5, type, cancellationToken: Ct)).Should().Be(0);

        fixture.Arca.Calls(FakeWsfex.LastVoucher).Should().ContainSingle()
            .Which.Descendants().Single(e => e.Name.LocalName == "Cbte_Tipo").Value.Should().Be(((int)type).ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task ARepresentedTaxpayerAndAForcedRefresh_ReachTheLookup()
    {
        using var fixture = new WsfexFixture();

        await fixture.Client.LookupExportAsync(new VoucherCoordinates(5, VoucherType.ExportInvoiceE, 1), new LookupOptions { RepresentedTaxId = "20304050607", ForceRefresh = true }, Ct);

        fixture.Arca.Calls(FakeWsfex.Query).Single().Descendants().Single(e => e.Name.LocalName == "Cuit").Value.Should().Be("20304050607");
    }

    [Fact]
    public async Task ValidatesAnExportLookup_BeforeCallingWsfex()
    {
        using var fixture = new WsfexFixture();

        var salesPoint = (await ((Func<Task>)(() => fixture.Client.LookupExportAsync(new VoucherCoordinates(0, VoucherType.ExportInvoiceE, 1), cancellationToken: Ct))).Should().ThrowAsync<ArcaValidationException>()).Which;
        var number = (await ((Func<Task>)(() => fixture.Client.LookupExportAsync(new VoucherCoordinates(5, VoucherType.ExportInvoiceE, 0), cancellationToken: Ct))).Should().ThrowAsync<ArcaValidationException>()).Which;
        var represented = (await ((Func<Task>)(() => fixture.Client.LastAuthorizedAsync(5, VoucherType.ExportInvoiceE, new LookupOptions { RepresentedTaxId = "3" }, Ct))).Should().ThrowAsync<ArcaValidationException>()).Which;
        var sequence = (await ((Func<Task>)(() => fixture.Client.LastAuthorizedAsync(0, VoucherType.ExportInvoiceE, cancellationToken: Ct))).Should().ThrowAsync<ArcaValidationException>()).Which;

        salesPoint.Field.Should().Be("voucher.salesPoint");
        number.Field.Should().Be("voucher.number");
        represented.Field.Should().Be("options.representedTaxId");
        sequence.Field.Should().Be("sequence.salesPoint");
        fixture.Arca.Operations.Should().BeEmpty();
    }

    [Fact]
    public async Task LookupAsync_RefusesAnExportType_AndNamesLookupExportAsync()
    {
        using var fixture = new WsfexFixture();

        var error = (await ((Func<Task>)(() => fixture.Client.LookupAsync(new VoucherCoordinates(5, VoucherType.ExportInvoiceE, 1), cancellationToken: Ct))).Should().ThrowAsync<ArcaValidationException>()).Which;

        error.Message.Should().Contain("LookupExportAsync");
        error.Field.Should().Be("voucher.voucherType");
        fixture.Arca.Operations.Should().BeEmpty();
    }

    [Fact]
    public async Task LookupExportAsync_RefusesADomesticType_AndNamesLookupAsync()
    {
        using var fixture = new WsfexFixture();

        var error = (await ((Func<Task>)(() => fixture.Client.LookupExportAsync(new VoucherCoordinates(5, VoucherType.InvoiceA, 1), cancellationToken: Ct))).Should().ThrowAsync<ArcaValidationException>()).Which;

        error.Message.Should().Contain("LookupAsync");
        error.Field.Should().Be("voucher.voucherType");
        fixture.Arca.Operations.Should().BeEmpty();
    }

    [Fact]
    public async Task ADomesticLastAuthorized_StillGoesToWsfe()
    {
        using var fixture = new IssueFixture();

        (await fixture.Client.LastAuthorizedAsync(IssueFixture.SalesPoint, VoucherType.InvoiceC, cancellationToken: Ct)).Should().Be(76);
    }
}
