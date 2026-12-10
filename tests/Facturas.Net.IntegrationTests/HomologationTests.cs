using System.Globalization;
using Facturas.Net.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Facturas.Net.IntegrationTests;

/// <summary>Flujo real contra homologación con el cliente armado por <c>AddArcaClient</c> y un store de idempotencia en memoria.</summary>
public class HomologationTests
{
    private const long SmallAmount = 100;

    [Fact]
    public async Task Wsaa_LoginReturnsUsableTicket()
    {
        using var provider = HomologationFixture.Require();
        var options = provider.GetRequiredService<IOptions<ArcaOptions>>().Value;
        var http = provider.GetRequiredService<IHttpClientFactory>().CreateClient(ServiceCollectionExtensions.HttpClientName);
        var wsaa = new WsaaClient(http, options, HomologationFixture.TokenCache, TimeProvider.System, NullLogger<WsaaClient>.Instance);

        var ticket = await wsaa.GetTicketAsync(ArcaService.Wsfe, cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(string.IsNullOrWhiteSpace(ticket.Token));
        Assert.False(string.IsNullOrWhiteSpace(ticket.Sign));
        Assert.True(ticket.ExpiresAt > TimeProvider.System.GetUtcNow());
    }

    [Fact]
    public async Task LastAuthorized_ReturnsANonNegativeNumber()
    {
        using var provider = HomologationFixture.Require();
        var salesPoint = HomologationFixture.RequireSalesPoint();

        var last = await provider.GetRequiredService<ArcaClient>().LastAuthorizedAsync(salesPoint, VoucherType.InvoiceC, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(last >= 0);
    }

    [Fact]
    public async Task IssueInvoiceC_ThenRecoverWithSameKey_ReturnsTheSameVoucher()
    {
        using var provider = HomologationFixture.Require();
        var salesPoint = HomologationFixture.RequireSalesPoint();
        var client = provider.GetRequiredService<ArcaClient>();
        var key = $"it-{Guid.NewGuid():N}";
        var request = new IssueRequest
        {
            Issuer = IssuerCondition.Monotributo,
            SalesPoint = salesPoint,
            To = Receiver.FinalConsumer(),
            Items = [LineItem.Plain(SmallAmount)],
        };

        var issued = await client.IssueAsync(request, new IssueOptions { IdempotencyKey = key }, TestContext.Current.CancellationToken);

        var authorized = Assert.IsType<IssueResult.Authorized>(issued);
        Assert.False(string.IsNullOrWhiteSpace(authorized.Voucher.Cae));

        var recovered = await client.RecoverAsync(key, cancellationToken: TestContext.Current.CancellationToken);

        var again = Assert.IsType<IssueResult.Authorized>(recovered);
        Assert.Equal(authorized.Voucher.Coordinates, again.Voucher.Coordinates);
        Assert.Equal(authorized.Voucher.Cae, again.Voucher.Cae);
    }

    [Fact]
    public async Task Padron_FindsTheIssuersOwnTaxId()
    {
        using var provider = HomologationFixture.Require();
        var options = provider.GetRequiredService<IOptions<ArcaOptions>>().Value;
        var taxId = long.Parse(options.TaxId, CultureInfo.InvariantCulture);

        var taxpayer = await provider.GetRequiredService<ArcaClient>().Padron.GetTaxpayerDetailsAsync(taxId, cancellationToken: TestContext.Current.CancellationToken);

        // El padrón de homologación tiene su propio set de datos: un CUIT real puede no existir ahí ("no existe" => null).
        // Llegar hasta acá ya prueba el login a ws_sr_padron_a13 y el sobre SOAP.
        Assert.SkipWhen(taxpayer is null, $"The homologation padron has no record for {options.TaxId}.");
        Assert.Equal(options.TaxId, taxpayer.TaxId);
    }
}
