using Microsoft.Extensions.DependencyInjection;

namespace Facturas.Net.IntegrationTests;

/// <summary>Flujo de exportación (WSFEX) contra homologación. Solo corre con <c>ARCA_INTEGRATION=1</c>; la emisión además exige <c>ARCA_EXPORT_SALES_POINT</c>.</summary>
public class WsfexHomologationTests
{
    private const int BrazilCountry = 203;
    private const int UnitsUnit = 7;
    private const long UnitPriceMajor = 1;
    private const long AmountCents = 100;

    [Fact]
    public async Task Wsfex_GetLastRequestId_Answers()
    {
        using var provider = HomologationFixture.Require();

        var last = await provider.GetRequiredService<ArcaClient>().Wsfex.GetLastRequestIdAsync(cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(last >= 0);
    }

    [Fact]
    public async Task Wsfex_GetSalesPoints_Answers()
    {
        using var provider = HomologationFixture.Require();

        // Llegar hasta acá también confirma el handshake TLS y la ruta del servicio WSFEX.
        var salesPoints = await provider.GetRequiredService<ArcaClient>().Wsfex.GetSalesPointsAsync(cancellationToken: TestContext.Current.CancellationToken);

        Assert.NotNull(salesPoints);
    }

    [Fact]
    public async Task IssueExportServices_ThenRecoverWithSameKey_ThenLookup_FindTheSameVoucher()
    {
        using var provider = HomologationFixture.Require();
        var salesPoint = HomologationFixture.RequireExportSalesPoint();
        var client = provider.GetRequiredService<ArcaClient>();
        var cancellationToken = TestContext.Current.CancellationToken;
        var key = $"it-export-{Guid.NewGuid():N}";

        var fiscalZone = TimeZoneInfo.FindSystemTimeZoneById("America/Argentina/Buenos_Aires");
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(TimeProvider.System.GetUtcNow(), fiscalZone).Date);
        var rate = await client.Wsfex.GetExchangeRateAsync("DOL", cancellationToken: cancellationToken);
        var request = new ExportIssueRequest
        {
            SalesPoint = salesPoint,
            To = new ExportReceiver { Country = BrazilCountry, Name = "Integration receiver", Address = "Integration address", TaxId = "INTEGRATION-1" },
            Export = new ExportOfServices { PaymentDate = today.AddDays(30) },
            Items = [new ExportItem { Description = "Integration service", Unit = UnitsUnit, Quantity = 1m, UnitPrice = UnitPriceMajor, Amount = AmountCents }],
            PaymentTerms = "Transferencia bancaria",
            Currency = Currency.Usd,
            ExchangeRate = rate.Rate,
        };

        var issued = await client.IssueAsync(request, new IssueOptions { IdempotencyKey = key }, cancellationToken);

        var authorized = Assert.IsType<ExportIssueResult.Authorized>(issued);
        Assert.False(string.IsNullOrWhiteSpace(authorized.Voucher.Cae));

        var recovered = await client.RecoverExportAsync(key, cancellationToken: cancellationToken);

        var again = Assert.IsType<ExportIssueResult.Authorized>(recovered);
        Assert.Equal(authorized.Voucher.Coordinates, again.Voucher.Coordinates);
        Assert.Equal(authorized.Voucher.Cae, again.Voucher.Cae);

        var found = await client.LookupExportAsync(authorized.Voucher.Coordinates, cancellationToken: cancellationToken);

        Assert.NotNull(found);
        Assert.Equal(authorized.Voucher.Coordinates.Number, found.Number);
        Assert.Equal(authorized.Voucher.Cae, found.Cae);
    }
}
