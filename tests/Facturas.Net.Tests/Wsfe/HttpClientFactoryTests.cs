using AwesomeAssertions;
using Facturas.Net.Tests.Support;

namespace Facturas.Net.Tests.Wsfe;

public class HttpClientFactoryTests
{
    private const string Status =
        $"<soap12:Envelope xmlns:soap12=\"http://www.w3.org/2003/05/soap-envelope\"><soap12:Body><FEDummyResponse xmlns=\"{WsfeHarness.Namespace}\"><FEDummyResult><AppServer>OK</AppServer><DbServer>OK</DbServer><AuthServer>OK</AuthServer></FEDummyResult></FEDummyResponse></soap12:Body></soap12:Envelope>";

    [Fact]
    public async Task EachSoapCall_AsksTheFactoryForANewClientNamedAfterTheSdk()
    {
        var harness = new WsfeHarness().EnqueueXml(Status).EnqueueXml(Status);

        await harness.Client.GetServerStatusAsync(TestContext.Current.CancellationToken);
        await harness.Client.GetServerStatusAsync(TestContext.Current.CancellationToken);

        // FEDummy no autentica: un POST por llamada, y un cliente nuevo por POST con el nombre del SDK.
        harness.HttpFactory.RequestedNames.Should().HaveCount(2).And.AllBe(ArcaClient.HttpClientName);
    }
}
