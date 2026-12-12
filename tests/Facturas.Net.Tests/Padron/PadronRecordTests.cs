using System.Xml.Linq;
using AwesomeAssertions;
using Facturas.Net.Tests.Support;

namespace Facturas.Net.Tests.Padron;

/// <summary>
/// Padrón A4 (<c>getPersona</c>). La respuesta de prueba sale del manual v1.3 con los cortes de página reparados y los campos que el
/// ejemplo no trae agregados con los nombres del WSDL oficial, que manda sobre el manual (<c>relacion</c>, <c>telefono</c>, <c>email</c>).
/// </summary>
public class PadronRecordTests
{
    private const long TaxId = 20000000516;
    private const string Fixture = "Padron/padron-a4.get-persona.response.xml";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static PadronHarness Harness(string soapBody) =>
        new PadronHarness().Enqueue(() => FakeHttpHandler.Response(soapBody, 200, "text/xml"));

    private static string Soap(string personaReturn) =>
        $"""<soap:Envelope xmlns:soap="http://schemas.xmlsoap.org/soap/envelope/"><soap:Body><ns2:getPersonaResponse xmlns:ns2="{PadronHarness.A4Namespace}">{personaReturn}</ns2:getPersonaResponse></soap:Body></soap:Envelope>""";

    private static DateOnly Day(int year, int month, int day) => new(year, month, day);

    [Fact]
    public void TheFixtureSatisfiesTheWsdlSchema()
    {
        var response = XDocument.Parse(Fixtures.Read(Fixture)).Descendants().Single(e => e.Name.LocalName == "getPersonaResponse");

        PadronXsd.Validate(PadronXsd.A4, response).Should().BeEmpty();
    }

    [Fact]
    public async Task SendsTheOperationFromTheWsdl_ValidAgainstItsSchema()
    {
        var harness = Harness(Fixtures.Read(Fixture));

        await harness.Client.GetTaxpayerRecordAsync(TaxId, cancellationToken: Ct);

        var request = harness.PadronRequests.Should().ContainSingle().Subject;
        request.Uri.Should().Be(ArcaEndpoints.GetUrl(ArcaService.PadronA4, ArcaEnvironment.Test));
        request.Headers["SOAPAction"].Should().Be("\"\"");
        var operation = harness.PadronOperation();
        operation.Name.NamespaceName.Should().Be(PadronHarness.A4Namespace);
        operation.Name.LocalName.Should().Be("getPersona");
        operation.Elements().Select(e => e.Name.LocalName).Should().Equal("token", "sign", "cuitRepresentada", "idPersona");
        operation.Elements().Select(e => e.Value).Should().Equal("token", "sign", "20304050607", "20000000516");
        PadronXsd.Validate(PadronXsd.A4, operation).Should().BeEmpty("the request must satisfy the A4 WSDL schema");
        harness.LoginCount.Should().Be(1);
    }

    [Fact]
    public async Task MapsEveryWsdlField()
    {
        var harness = Harness(Fixtures.Read(Fixture));

        var result = await harness.Client.GetTaxpayerRecordAsync(TaxId, cancellationToken: Ct);

        result.Should().NotBeNull();
        result.Metadata.Should().Be(new PadronResponseMetadata(new DateTimeOffset(2016, 12, 2, 11, 12, 37, 87, TimeSpan.FromHours(-3)), "setiwebhomoext.afip.gob.ar"));
        result.TaxId.Should().Be("20000000516");
        result.PersonType.Should().Be("FISICA");
        result.KeyType.Should().Be("CUIT");
        result.KeyState.Should().Be("ACTIVO");
        result.FirstName.Should().Be("MARCELO NICOLAS");
        result.LastName.Should().Be("ERNESTO DANIEL");
        result.BusinessName.Should().Be("RAZON SOCIAL DE PRUEBA");
        result.DocumentType.Should().Be("DNI");
        result.DocumentNumber.Should().Be("51");
        result.Sex.Should().Be("MASCULINO");
        result.LegalForm.Should().Be("SOCIEDAD ANONIMA");
        result.ClosingMonth.Should().Be(12);
        result.RegisteredOn.Should().Be(Day(2010, 10, 30));
        result.SocialContractDate.Should().Be(Day(2001, 2, 3));
        result.DeathDate.Should().Be(Day(2030, 4, 5));
        result.BirthDate.Should().Be(Day(1891, 1, 1));
        result.RetirementDate.Should().Be(Day(2020, 6, 7));
        result.MigrationExpirationDate.Should().Be(Day(2025, 12, 31));
        result.NationalCapitalPercentage.Should().Be(99.5m);
        result.RetirementLaw.Should().Be(24241);
        result.RegistrationNumber.Should().Be("0123");
        result.RegistrationAuthority.Should().Be("IGJ");
        result.RegistrationLocality.Should().Be("NEUQUEN");
        result.RegistrationProvince.Should().Be("NEUQUEN");
        result.ResidenceType.Should().Be("PERMANENTE");
        result.MonotributoPartnerCount.Should().Be(2);
        result.OriginatingAuthorityType.Should().Be("BANCARIO");
        result.OriginatingAuthority.Should().Be("BANCO NACION");
        result.Dependency.Should().Be(new PadronDependency(702, "DISTRITO ZAPALA"));
        result.InactiveKeys.Should().Equal(20000000001, 20000000002);
        result.Activities.Should().Equal(new PadronRecordActivity(410011, "CONSTRUCCIÓN, REFORMA Y REPARACIÓN DE EDIFICIOS RESIDENCIALES", 883, 1, 201311));
        result.Categories.Should().Equal(new PadronRecordCategory("CATEGORIA B", "ACTIVO", 2, 20, 201001));
        result.Addresses.Should().Equal(
            new PadronRecordAddress("FISCAL", "LAGUNA LOS SAUCES 2", "JUNIN DE LOS ANDES", "8371", 20, "NEUQUEN", 1, "NO DETERMINADO", "N/A PATRICIA ANDREA"),
            new PadronRecordAddress("LOCALES Y ESTABLECIMIENTOS", "MANSILLA 3037", null, "1425", 0, "CIUDAD AUTONOMA BUENOS AIRES", 2, null, null));
        result.Emails.Should().Equal(new PadronRecordEmail("persona@example.com", "Confirmado", "PERSONAL"));
        result.Phones.Should().Equal(new PadronRecordPhone(1144445555, "Movil", "PARTICULAR"));
        result.Relations.Should().Equal(new PadronRecordRelation(Day(2015, 1, 2), Day(2035, 3, 4), "20000000516", "30000000007", "PRESIDENTE", "SOCIEDAD CON INTEGRANTES"));
        result.Regimes.Should().Equal(new PadronRecordRegime(
            "REG.PER. IMPUESTO DE EMERGENCIA A LOS AUTOMOTORES Y OTROS - FONDO NACIONAL DE INCENTIVO DOCENTE.", "BAJA DEFINITIVA", 64, 715, 200708, 31, "PERCEPCION"));
        result.Taxes.Should().Equal(
            new PadronRecordTax(11, "GANANCIAS PERSONAS FISICAS", "BAJA DEFINITIVA", Day(2002, 4, 5), 200611, 30),
            new PadronRecordTax(301, "EMPLEADOR-APORTES SEG. SOCIAL", "ACTIVO", Day(2005, 3, 15), 200503, 15),
            new PadronRecordTax(366, "ADICIONAL EMERG.CIGARRILLOS", "ACTIVO", Day(2008, 1, 28), 200708, 1));
    }

    [Fact]
    public async Task OnlyTheTaxId_LeavesTheRestNullAndTheListsEmpty()
    {
        var harness = Harness(Soap("<personaReturn><persona><idPersona>20000000516</idPersona></persona></personaReturn>"));

        var result = await harness.Client.GetTaxpayerRecordAsync(TaxId, cancellationToken: Ct);

        result.Should().NotBeNull();
        result.TaxId.Should().Be("20000000516");
        result.Metadata.Should().BeNull();
        result.NationalCapitalPercentage.Should().BeNull();
        result.RegisteredOn.Should().BeNull();
        result.Dependency.Should().BeNull();
        result.Activities.Should().BeEmpty();
        result.Addresses.Should().BeEmpty();
        result.Taxes.Should().BeEmpty();
        result.Categories.Should().BeEmpty();
        result.Regimes.Should().BeEmpty();
        result.Relations.Should().BeEmpty();
        result.Phones.Should().BeEmpty();
        result.Emails.Should().BeEmpty();
        result.InactiveKeys.Should().BeEmpty();
    }

    [Fact]
    public async Task ASingleRepeatedElement_IsAOneItemList_AndANilOrEmptyOneIsSkipped()
    {
        var harness = Harness(Soap(
            "<personaReturn><persona><impuesto><idImpuesto>30</idImpuesto></impuesto><impuesto xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\" xsi:nil=\"true\"/><claveInactivaAsociada>20000000001</claveInactivaAsociada></persona></personaReturn>"));

        var result = await harness.Client.GetTaxpayerRecordAsync(TaxId, cancellationToken: Ct);

        result!.Taxes.Should().Equal(new PadronRecordTax(30, null, null, null, null, null));
        result.InactiveKeys.Should().Equal(20000000001);
    }

    [Theory]
    [InlineData("1e1", 10)]
    [InlineData("100.0", 100)]
    [InlineData("33.3333", 33.3333)]
    public async Task NationalCapitalPercentage_IsADecimal_NeverADouble(string text, double expected)
    {
        var harness = Harness(Soap($"<personaReturn><persona><porcentajeCapitalNacional>{text}</porcentajeCapitalNacional></persona></personaReturn>"));

        var result = await harness.Client.GetTaxpayerRecordAsync(TaxId, cancellationToken: Ct);

        result!.NationalCapitalPercentage.Should().Be((decimal)expected);
    }

    [Fact]
    public async Task AMalformedNumberOrDate_IsNull_NotAnException()
    {
        var harness = Harness(Soap("<personaReturn><persona><mesCierre>doce</mesCierre><fechaInscripcion>mañana</fechaInscripcion><porcentajeCapitalNacional>x</porcentajeCapitalNacional></persona></personaReturn>"));

        var result = await harness.Client.GetTaxpayerRecordAsync(TaxId, cancellationToken: Ct);

        result!.ClosingMonth.Should().BeNull();
        result.RegisteredOn.Should().BeNull();
        result.NationalCapitalPercentage.Should().BeNull();
    }

    [Fact]
    public async Task DatesKeepTheDayAsWritten_WhateverTheOffset()
    {
        var harness = Harness(Soap("<personaReturn><persona><fechaInscripcion>2010-10-30T23:30:00-03:00</fechaInscripcion><fechaNacimiento>2010-10-30T00:30:00+05:00</fechaNacimiento><fechaJubilado>2011-01-02</fechaJubilado></persona></personaReturn>"));

        var result = await harness.Client.GetTaxpayerRecordAsync(TaxId, cancellationToken: Ct);

        result!.RegisteredOn.Should().Be(Day(2010, 10, 30));
        result.BirthDate.Should().Be(Day(2010, 10, 30));
        result.RetirementDate.Should().Be(Day(2011, 1, 2));
    }

    [Fact]
    public async Task NoPersonaInTheReturn_AnswersNull()
    {
        (await Harness(Soap("<personaReturn><metadata/></personaReturn>")).Client.GetTaxpayerRecordAsync(TaxId, cancellationToken: Ct)).Should().BeNull();
        (await Harness(Soap("")).Client.GetTaxpayerRecordAsync(TaxId, cancellationToken: Ct)).Should().BeNull();
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(-20000000516L)]
    [InlineData(2000000051L)]
    [InlineData(200000005160L)]
    public async Task RejectsAnythingButAnElevenDigitCuit_BeforeAnyCall(long taxId)
    {
        var harness = new PadronHarness();

        var act = () => harness.Client.GetTaxpayerRecordAsync(taxId, cancellationToken: Ct);

        (await act.Should().ThrowAsync<ArcaValidationException>()).Which.Field.Should().Be("taxId");
        harness.LoginCount.Should().Be(0);
        harness.PadronRequests.Should().BeEmpty();
    }
}
