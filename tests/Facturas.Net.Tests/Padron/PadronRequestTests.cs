using System.Xml.Linq;
using AwesomeAssertions;
using Facturas.Net.Tests.Support;

namespace Facturas.Net.Tests.Padron;

public class PadronRequestTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Fixture(string name) => Fixtures.Read($"Padron/{name}");

    [Fact]
    public async Task GetPersonaV2_SendsPrefixedOperationWithUnqualifiedChildren()
    {
        var harness = new PadronHarness().EnqueueTree("getPersona_v2", PadronHarness.A5Namespace, Fixture("get-persona-v2-juridica.response.tree.json"));

        await harness.Client.GetTaxpayerDetailsAsync(20123456786, cancellationToken: Ct);

        var request = harness.PadronRequests.Should().ContainSingle().Subject;
        request.Uri.Should().Be(ArcaEndpoints.GetUrl(ArcaService.PadronA5, ArcaEnvironment.Test));
        request.Headers["SOAPAction"].Should().Be("\"\"");
        request.ContentHeaders["Content-Type"].Should().Be("text/xml; charset=\"utf-8\"");
        harness.LoginCount.Should().Be(1);
        await Verify(XDocument.Parse(request.Body)).UseDirectory("Snapshots").UseFileName("PadronRequest.getPersona_v2");
    }

    [Fact]
    public async Task GetIdPersonaListByDocumento_SendsDocumentAsText()
    {
        var harness = new PadronHarness().EnqueueTree("getIdPersonaListByDocumento", PadronHarness.A13Namespace, Fixture("get-id-persona-list-by-documento.response.tree.json"));

        await harness.Client.GetTaxIdByDocumentAsync(12345678, cancellationToken: Ct);

        var request = harness.PadronRequests.Should().ContainSingle().Subject;
        request.Uri.Should().Be(ArcaEndpoints.GetUrl(ArcaService.PadronA13, ArcaEnvironment.Test));
        await Verify(XDocument.Parse(request.Body)).UseDirectory("Snapshots").UseFileName("PadronRequest.getIdPersonaListByDocumento");
    }

    [Fact]
    public async Task Requests_ChildrenInOrderWithConfiguredCuitAsRepresented()
    {
        var harness = new PadronHarness().EnqueueTree("getPersona_v2", PadronHarness.A5Namespace, Fixture("get-persona-v2-juridica.response.tree.json"));

        await harness.Client.GetTaxpayerDetailsAsync(20123456786, cancellationToken: Ct);

        var children = harness.PadronOperation().Elements().ToList();
        children.Select(e => e.Name.LocalName).Should().Equal("token", "sign", "cuitRepresentada", "idPersona");
        children.Select(e => e.Name.NamespaceName).Should().OnlyContain(ns => ns == "");
        children.Select(e => e.Value).Should().Equal("token", "sign", "20304050607", "20123456786");
    }

    [Fact]
    public void ServiceProfiles_DescribePadron()
    {
        var a5 = ArcaServiceProfiles.Get(ArcaService.PadronA5);
        a5.Version.Should().Be(SoapVersion.Soap11);
        a5.Namespace.Should().Be(PadronHarness.A5Namespace);
        a5.ActionBase.Should().BeNull();

        var a13 = ArcaServiceProfiles.Get(ArcaService.PadronA13);
        a13.Version.Should().Be(SoapVersion.Soap11);
        a13.Namespace.Should().Be(PadronHarness.A13Namespace);
        a13.ActionBase.Should().BeNull();
    }

    [Theory]
    [InlineData(ArcaService.PadronA4, PadronHarness.A4Namespace)]
    [InlineData(ArcaService.PadronA10, PadronHarness.A10Namespace)]
    [InlineData(ArcaService.PadronA100, PadronHarness.A100Namespace)]
    public void ServiceProfiles_DescribeTheNewPadronServices(ArcaService service, string ns)
    {
        var profile = ArcaServiceProfiles.Get(service);

        profile.Version.Should().Be(SoapVersion.Soap11);
        profile.Namespace.Should().Be(ns);
        profile.ActionBase.Should().BeNull();
    }
}
