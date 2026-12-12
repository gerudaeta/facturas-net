using System.Xml.Linq;
using AwesomeAssertions;
using Facturas.Net.Tests.Support;

namespace Facturas.Net.Tests.Padron;

/// <summary>
/// Padrón A100 (<c>getParameterCollectionByName</c>). La respuesta de prueba sale del manual v2.1 con los cortes de página reparados y
/// la grafía del WSDL oficial (<c>description</c>; el ejemplo del manual escribe <c>decription</c>).
/// </summary>
public class PadronParameterTests
{
    private const string Collection = "SUPA.E_PROVINCIA";
    private const string Fixture = "Padron/padron-a100.get-parameter-collection.response.xml";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static PadronHarness Harness(string soapBody) =>
        new PadronHarness().Enqueue(() => FakeHttpHandler.Response(soapBody, 200, "text/xml"));

    private static string Soap(string collectionReturn) =>
        $"""<soap:Envelope xmlns:soap="http://schemas.xmlsoap.org/soap/envelope/"><soap:Body><ns2:getParameterCollectionByNameResponse xmlns:ns2="{PadronHarness.A100Namespace}">{collectionReturn}</ns2:getParameterCollectionByNameResponse></soap:Body></soap:Envelope>""";

    [Fact]
    public void TheFixtureSatisfiesTheWsdlSchema()
    {
        var response = XDocument.Parse(Fixtures.Read(Fixture)).Descendants().Single(e => e.Name.LocalName == "getParameterCollectionByNameResponse");

        PadronXsd.Validate(PadronXsd.A100, response).Should().BeEmpty();
    }

    [Fact]
    public async Task SendsTheOperationFromTheWsdl_ValidAgainstItsSchema()
    {
        var harness = Harness(Fixtures.Read(Fixture));

        await harness.Client.GetParameterCollectionAsync(Collection, cancellationToken: Ct);

        var request = harness.PadronRequests.Should().ContainSingle().Subject;
        request.Uri.Should().Be(ArcaEndpoints.GetUrl(ArcaService.PadronA100, ArcaEnvironment.Test));
        request.Headers["SOAPAction"].Should().Be("\"\"");
        var operation = harness.PadronOperation();
        operation.Name.NamespaceName.Should().Be(PadronHarness.A100Namespace);
        operation.Name.LocalName.Should().Be("getParameterCollectionByName");
        operation.Elements().Select(e => e.Name.LocalName).Should().Equal("token", "sign", "cuitRepresentada", "collectionName");
        operation.Elements().Select(e => e.Value).Should().Equal("token", "sign", "20304050607", Collection);
        PadronXsd.Validate(PadronXsd.A100, operation).Should().BeEmpty("the request must satisfy the A100 WSDL schema");
        harness.LoginCount.Should().Be(1);
    }

    [Fact]
    public async Task MapsTheCollection_KeepingAttributeOrderAndRepeatedNames()
    {
        var harness = Harness(Fixtures.Read(Fixture));

        var result = await harness.Client.GetParameterCollectionAsync(Collection, cancellationToken: Ct);

        result.Name.Should().Be("SUPA.E_PROVINCIA");
        result.Metadata.Should().Be(new PadronResponseMetadata(new DateTimeOffset(2017, 5, 5, 10, 54, 45, 34, TimeSpan.FromHours(-3)), "awshomo.afip.gov.ar"));
        result.Parameters.Should().HaveCount(3);
        result.Parameters[0].Id.Should().Be("19");
        result.Parameters[0].Description.Should().Be("MISIONES");
        result.Parameters[0].Attributes.Should().Equal(
            new PadronParameterAttribute("NOMBRE_PROVINCIA", "MISIONES"),
            new PadronParameterAttribute("COD_PROVINCIA", "19"),
            new PadronParameterAttribute("CODIGO_SIM_PROVINCIA", "MI"));
        result.Parameters[1].Id.Should().Be("22");
        result.Parameters[2].Description.Should().BeNull();
        result.Parameters[2].Attributes.Should().Equal(new PadronParameterAttribute("COD_RUBRO", "1"), new PadronParameterAttribute("COD_RUBRO", "2"));
    }

    [Fact]
    public async Task AcceptsTheManualsMisspelledDescription()
    {
        var harness = Harness(Soap("<parameterCollectionReturn><parameterCollection><name>X</name><parameterList><decription>MISIONES</decription><id>19</id></parameterList></parameterCollection></parameterCollectionReturn>"));

        var result = await harness.Client.GetParameterCollectionAsync("X", cancellationToken: Ct);

        result.Parameters.Should().ContainSingle().Which.Description.Should().Be("MISIONES");
    }

    [Fact]
    public async Task ACollectionWithoutParameters_IsEmpty_AndWithoutAnythingKeepsTheRequestedName()
    {
        var empty = await Harness(Soap("<parameterCollectionReturn><parameterCollection><name>SUPA.VACIA</name></parameterCollection></parameterCollectionReturn>")).Client.GetParameterCollectionAsync("SUPA.VACIA", cancellationToken: Ct);
        var none = await Harness(Soap("")).Client.GetParameterCollectionAsync("SUPA.NADA", cancellationToken: Ct);

        empty.Name.Should().Be("SUPA.VACIA");
        empty.Parameters.Should().BeEmpty();
        none.Name.Should().Be("SUPA.NADA");
        none.Parameters.Should().BeEmpty();
        none.Metadata.Should().BeNull();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task RejectsABlankCollectionName_BeforeAnyCall(string? name)
    {
        var harness = new PadronHarness();

        var act = () => harness.Client.GetParameterCollectionAsync(name!, cancellationToken: Ct);

        (await act.Should().ThrowAsync<ArcaValidationException>()).Which.Field.Should().Be("collectionName");
        harness.LoginCount.Should().Be(0);
        harness.PadronRequests.Should().BeEmpty();
    }

    [Fact]
    public async Task AFaultIsNeverTurnedIntoAnEmptyResult_EvenIfItSaysNoExiste()
    {
        var harness = new PadronHarness().EnqueueFault("La coleccion no existe");

        var act = () => harness.Client.GetParameterCollectionAsync("SUPA.NO_EXISTE", cancellationToken: Ct);

        (await act.Should().ThrowAsync<ArcaSoapFaultException>()).Which.Message.Should().Be("La coleccion no existe");
    }

    [Fact]
    public async Task AuthenticationFaults_AreClassifiedWithoutRetry()
    {
        var login = new PadronHarness();
        login.FailNextLogin("Computador no autorizado a acceder a los servicios de AFIP", "ns1:coe.notAuthorized");
        var relations = new PadronHarness().EnqueueFault("No apareció CUIT en lista de relaciones");

        var unauthorized = (await ((Func<Task>)(() => login.Client.GetParameterCollectionAsync(Collection, cancellationToken: Ct))).Should().ThrowAsync<ArcaAuthenticationException>()).Which;
        var missing = (await ((Func<Task>)(() => relations.Client.GetParameterCollectionAsync(Collection, cancellationToken: Ct))).Should().ThrowAsync<ArcaAuthenticationException>()).Which;

        unauthorized.Reason.Should().Be(ArcaAuthenticationReason.UnauthorizedComputer);
        unauthorized.Service.Should().Be(ArcaService.PadronA100);
        login.PadronRequests.Should().BeEmpty();
        missing.Reason.Should().Be(ArcaAuthenticationReason.MissingRelationship);
        missing.Operation.Should().Be("getParameterCollectionByName");
        relations.PadronRequests.Should().ContainSingle();
    }
}
