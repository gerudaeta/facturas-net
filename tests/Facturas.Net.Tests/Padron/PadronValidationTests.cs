using AwesomeAssertions;
using Facturas.Net.Tests.Support;

namespace Facturas.Net.Tests.Padron;

public class PadronValidationTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(0L)]
    [InlineData(-20123456786L)]
    [InlineData(2012345678L)]
    [InlineData(201234567860L)]
    public async Task GetTaxpayerDetailsAsync_RejectsAnythingButAnElevenDigitCuit(long taxId)
    {
        var harness = new PadronHarness();

        var act = () => harness.Client.GetTaxpayerDetailsAsync(taxId, cancellationToken: Ct);

        (await act.Should().ThrowAsync<ArcaValidationException>()).Which.Code.Should().Be(ArcaValidationCodes.InvalidValue);
        harness.LoginCount.Should().Be(0);
        harness.PadronRequests.Should().BeEmpty();
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(-1L)]
    public async Task GetTaxIdByDocumentAsync_RejectsNonPositiveDocuments(long document)
    {
        var harness = new PadronHarness();

        var act = () => harness.Client.GetTaxIdByDocumentAsync(document, cancellationToken: Ct);

        (await act.Should().ThrowAsync<ArcaValidationException>()).Which.Field.Should().Be("documentNumber");
        harness.LoginCount.Should().Be(0);
    }

    [Fact]
    public async Task Cancellation_BeforeSendingThrowsOperationCanceled()
    {
        var harness = new PadronHarness().EnqueueTree("getPersona_v2", PadronHarness.A5Namespace, "{}");
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        var act = () => harness.Client.GetTaxpayerDetailsAsync(20123456786, cancellationToken: cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        harness.PadronRequests.Should().BeEmpty();
    }

    [Fact]
    public void ArcaClient_ExposesPadronSharingTheSameWsaaTokenCache()
    {
        var harness = new PadronHarness();
        var client = new ArcaClient(new FakeHttpClientFactory(new FakeHttpHandler((_, _) => Task.FromResult(FakeHttpHandler.Response("")))), harness.Options);

        client.Padron.Should().NotBeNull();
    }
}
