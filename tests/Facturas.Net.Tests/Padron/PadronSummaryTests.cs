using AwesomeAssertions;
using Facturas.Net.Tests.Support;

namespace Facturas.Net.Tests.Padron;

/// <summary>
/// Padrón A10 (<c>getPersona</c>). La respuesta de prueba sale del manual v1.2 con los cortes de página reparados; la forma y el orden
/// salen del WSDL oficial, que manda sobre el manual (A10 no tiene <c>actividad</c>, solo la actividad principal).
/// </summary>
public class PadronSummaryTests
{
    private const long TaxId = 20000000516;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static PadronHarness Harness(string soapBody) =>
        new PadronHarness().Enqueue(() => FakeHttpHandler.Response(soapBody, 200, "text/xml"));

    private static string Soap(string personaReturn) =>
        $"""<soap:Envelope xmlns:soap="http://schemas.xmlsoap.org/soap/envelope/"><soap:Body><ns2:getPersonaResponse xmlns:ns2="{PadronHarness.A10Namespace}">{personaReturn}</ns2:getPersonaResponse></soap:Body></soap:Envelope>""";

    [Fact]
    public void TheFixtureSatisfiesTheWsdlSchema()
    {
        var response = System.Xml.Linq.XDocument.Parse(Fixtures.Read("Padron/padron-a10.get-persona.response.xml")).Descendants().Single(e => e.Name.LocalName == "getPersonaResponse");

        PadronXsd.Validate(PadronXsd.A10, response).Should().BeEmpty();
    }

    [Fact]
    public async Task SendsTheOperationFromTheWsdl_ValidAgainstItsSchema()
    {
        var harness = Harness(Fixtures.Read("Padron/padron-a10.get-persona.response.xml"));

        await harness.Client.GetTaxpayerSummaryAsync(TaxId, cancellationToken: Ct);

        var request = harness.PadronRequests.Should().ContainSingle().Subject;
        request.Uri.Should().Be(ArcaEndpoints.GetUrl(ArcaService.PadronA10, ArcaEnvironment.Test));
        request.Headers["SOAPAction"].Should().Be("\"\"");
        var operation = harness.PadronOperation();
        operation.Name.NamespaceName.Should().Be(PadronHarness.A10Namespace);
        operation.Name.LocalName.Should().Be("getPersona");
        operation.Elements().Select(e => e.Name.LocalName).Should().Equal("token", "sign", "cuitRepresentada", "idPersona");
        operation.Elements().Select(e => e.Value).Should().Equal("token", "sign", "20304050607", "20000000516");
        PadronXsd.Validate(PadronXsd.A10, operation).Should().BeEmpty("the request must satisfy the A10 WSDL schema");
        harness.LoginCount.Should().Be(1);
    }

    [Fact]
    public async Task MapsEveryWsdlField()
    {
        var harness = Harness(Fixtures.Read("Padron/padron-a10.get-persona.response.xml"));

        var result = await harness.Client.GetTaxpayerSummaryAsync(TaxId, cancellationToken: Ct);

        result.Should().NotBeNull();
        result.Metadata.Should().Be(new PadronResponseMetadata(new DateTimeOffset(2016, 12, 7, 11, 21, 59, 978, TimeSpan.FromHours(-3)), "setiwsh2"));
        result.TaxId.Should().Be("20000000516");
        result.PersonType.Should().Be("FISICA");
        result.KeyType.Should().Be("CUIT");
        result.KeyState.Should().Be("ACTIVO");
        result.FirstName.Should().Be("MARCELO NICOLAS");
        result.LastName.Should().Be("ERNESTO DANIEL");
        result.BusinessName.Should().Be("RAZON SOCIAL DE PRUEBA");
        result.DocumentType.Should().Be("DNI");
        result.DocumentNumber.Should().Be("51");
        result.MainActivityId.Should().Be(410011);
        result.MainActivityDescription.Should().Be("CONSTRUCCIÓN, REFORMA Y REPARACIÓN DE EDIFICIOS RESIDENCIALES");
        result.Dependency.Should().Be(new PadronDependency(702, "DISTRITO ZAPALA"));
        result.InactiveKeys.Should().Equal(20000000001, 20000000002);
        result.Addresses.Should().Equal(
            new PadronSummaryAddress("FISCAL", "LAGUNA LOS SAUCES 2", "JUNIN DE LOS ANDES", "8371", 20, "NEUQUEN", "NO DETERMINADO", "N/A PATRICIA ANDREA"),
            new PadronSummaryAddress("LEGAL/REAL", "ARAOZ 1901", null, "1425", 0, "CIUDAD AUTONOMA BUENOS AIRES", null, null));
    }

    [Fact]
    public async Task OnlyTheTaxId_LeavesTheRestNullAndTheListsEmpty()
    {
        var harness = Harness(Soap("<personaReturn><persona><idPersona>20000000516</idPersona></persona></personaReturn>"));

        var result = await harness.Client.GetTaxpayerSummaryAsync(TaxId, cancellationToken: Ct);

        result.Should().BeEquivalentTo(new PadronTaxpayerSummary(null, "20000000516", null, null, null, null, null, null, null, null, null, null, null, [], []));
    }

    [Fact]
    public async Task NoPersonaInTheReturn_AnswersNull()
    {
        var harness = Harness(Soap("<personaReturn><metadata><servidor>s</servidor></metadata></personaReturn>"));

        (await harness.Client.GetTaxpayerSummaryAsync(TaxId, cancellationToken: Ct)).Should().BeNull();
    }

    [Fact]
    public async Task NoReturnAtAll_AnswersNull()
    {
        var harness = Harness(Soap(""));

        (await harness.Client.GetTaxpayerSummaryAsync(TaxId, cancellationToken: Ct)).Should().BeNull();
    }

    [Fact]
    public async Task ToleratesPrefixedChildrenAndUnknownElements()
    {
        var harness = Harness(Soap("<personaReturn><persona><x:idPersona xmlns:x=\"urn:x\">20000000516</x:idPersona><unknown>1</unknown><tipoPersona> JURIDICA </tipoPersona></persona></personaReturn>"));

        var result = await harness.Client.GetTaxpayerSummaryAsync(TaxId, cancellationToken: Ct);

        result!.TaxId.Should().Be("20000000516");
        result.PersonType.Should().Be("JURIDICA");
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(-20000000516L)]
    [InlineData(2000000051L)]
    [InlineData(200000005160L)]
    public async Task RejectsAnythingButAnElevenDigitCuit_BeforeAnyCall(long taxId)
    {
        var harness = new PadronHarness();

        var act = () => harness.Client.GetTaxpayerSummaryAsync(taxId, cancellationToken: Ct);

        (await act.Should().ThrowAsync<ArcaValidationException>()).Which.Field.Should().Be("taxId");
        harness.LoginCount.Should().Be(0);
        harness.PadronRequests.Should().BeEmpty();
    }
}
