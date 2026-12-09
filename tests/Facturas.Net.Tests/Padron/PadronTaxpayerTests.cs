using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using AwesomeAssertions;
using Facturas.Net.Tests.Support;

namespace Facturas.Net.Tests.Padron;

public class PadronTaxpayerTests
{
    private const long TaxId = 20123456786;

    private static readonly JsonSerializerOptions _json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Fixture(string name) => Fixtures.Read($"Padron/{name}");

    private static async Task<PadronTaxpayer?> Lookup(string tree)
    {
        var harness = new PadronHarness().EnqueueTree("getPersona_v2", PadronHarness.A5Namespace, tree);
        return await harness.Client.GetTaxpayerDetailsAsync(TaxId, cancellationToken: Ct);
    }

    private static JsonNode? Node<T>(T value) => JsonSerializer.SerializeToNode(value, _json);

    public static TheoryData<int> ConditionCases()
    {
        var count = JsonDocument.Parse(Fixtures.Read("Padron/condition-derivation.cases.json")).RootElement.GetProperty("cases").GetArrayLength();
        return [.. Enumerable.Range(0, count)];
    }

    private static ReceiverVatCondition? ParseCondition(JsonElement element) => element.ValueKind == JsonValueKind.Null
        ? null
        : element.GetString() switch
        {
            "responsable_inscripto" => ReceiverVatCondition.RegisteredTaxpayer,
            "monotributo" => ReceiverVatCondition.Monotributo,
            "exento" => ReceiverVatCondition.Exempt,
            "no_alcanzado" => ReceiverVatCondition.NotSubjectToVat,
            "consumidor_final" => ReceiverVatCondition.FinalConsumer,
            var other => throw new InvalidOperationException(other),
        };

    [Fact]
    public async Task Juridica_MatchesExpectedFixture()
    {
        var result = await Lookup(Fixture("get-persona-v2-juridica.response.tree.json"));

        var expected = JsonNode.Parse(Fixture("get-persona-v2-juridica.expected.json"))!.AsObject();
        result.Should().NotBeNull();
        result.TaxId.Should().Be(expected["taxId"]!.GetValue<string>());
        result.PersonType.Should().Be(expected["personType"]!.GetValue<string>());
        result.Name.Should().Be(expected["name"]!.GetValue<string>());
        result.Condition.Should().Be(ReceiverVatCondition.FinalConsumer);
        result.Taxes.Should().BeEmpty();
        result.Activities.Should().BeEmpty();
        result.Errors.Should().BeEmpty();
        result.Address.Should().BeNull();
    }

    [Theory]
    [MemberData(nameof(ConditionCases))]
    public async Task DerivesTheReceiverCondition(int index)
    {
        using var cases = JsonDocument.Parse(Fixture("condition-derivation.cases.json"));
        var @case = cases.RootElement.GetProperty("cases")[index];
        var tree = new JsonObject
        {
            ["personaReturn"] = JsonNode.Parse("""{"datosGenerales":{"idPersona":20123456786,"tipoPersona":"FISICA","nombre":"Ana","apellido":"Perez"}}"""),
        };
        foreach (var property in JsonNode.Parse(@case.GetProperty("data").GetRawText())!.AsObject().ToList())
        {
            property.Value!.Parent!.AsObject().Remove(property.Key);
            tree["personaReturn"]!.AsObject()[property.Key] = property.Value;
        }

        var result = await Lookup(tree.ToJsonString());

        result.Should().NotBeNull();
        result.TaxId.Should().Be("20123456786");
        result.PersonType.Should().Be("FISICA");
        result.Name.Should().Be("Perez Ana");
        result.Condition.Should().Be(ParseCondition(@case.GetProperty("condition")), @case.GetProperty("case").GetString());
        result.Taxes.Should().OnlyContain(t => t.Id != 0 && Enum.IsDefined(t.Regime));
    }

    [Fact]
    public async Task NotFound_ConstanciaErrorAnswersNull()
    {
        (await Lookup(Fixture("get-persona-v2-not-found.response.tree.json"))).Should().BeNull();
    }

    [Theory]
    [InlineData("La clave solicitada no existe")]
    [InlineData("NO EXISTE PERSONA CON ESE ID")]
    [InlineData("No existe persona con esa clave")]
    [InlineData("Persona no encontrada")]
    [InlineData("No se encontró información para la clave 20999999995")]
    public async Task NotFound_EveryPhraseIsMatchedWithoutAccentsOrCase(string message)
    {
        var tree = new JsonObject { ["personaReturn"] = new JsonObject { ["errorConstancia"] = new JsonObject { ["error"] = message } } };

        (await Lookup(tree.ToJsonString())).Should().BeNull();
    }

    [Fact]
    public async Task OtherConstanciaErrors_AreReturnedAndLeaveTheConditionUndecided()
    {
        var result = await Lookup(Fixture("get-persona-v2-constancia-error.response.tree.json"));

        var expected = JsonNode.Parse(Fixture("get-persona-v2-constancia-error.expected.json"))!.AsObject();
        result.Should().NotBeNull();
        result.TaxId.Should().Be(expected["taxId"]!.GetValue<string>());
        result.Taxes.Should().BeEmpty();
        result.Errors.Should().Equal(expected["errors"]!.AsArray().Select(e => e!.GetValue<string>()));
        result.Condition.Should().BeNull();
        result.ToReceiver().Should().BeNull();
    }

    [Fact]
    public async Task DomicilioAndActivities_AcrossBothRegimes()
    {
        var result = await Lookup(Fixture("get-persona-v2-domicilio-activities.response.tree.json"));

        var expected = JsonNode.Parse(Fixture("get-persona-v2-domicilio-activities.expected.json"))!.AsObject();
        result.Should().NotBeNull();
        JsonNode.DeepEquals(Node(result.Address), expected["address"]).Should().BeTrue(Node(result.Address)?.ToJsonString());
        JsonNode.DeepEquals(Node(result.Activities), expected["activities"]).Should().BeTrue(Node(result.Activities)?.ToJsonString());
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public async Task EmptyAddress_IsOmitted()
    {
        var result = await Lookup(Fixture("get-persona-v2-empty-address.response.tree.json"));

        result.Should().NotBeNull();
        result.Address.Should().BeNull();
        result.Activities.Should().BeEmpty();
    }

    [Fact]
    public async Task TaxIdFallsBackToTheRequestedOne_AndTaxRowsKeepDescriptionAndState()
    {
        var result = await Lookup("""{"personaReturn":{"datosGenerales":{"apellido":"Perez"},"datosRegimenGeneral":{"impuesto":[{"idImpuesto":"30","descripcionImpuesto":"IVA","estadoImpuesto":" ac "},{"idImpuesto":"x"}]}}}""");

        result.Should().NotBeNull();
        result.TaxId.Should().Be("20123456786");
        result.PersonType.Should().BeNull();
        result.Name.Should().Be("Perez");
        result.Taxes.Should().Equal(new PadronTax(30, "IVA", "AC", PadronRegime.General));
        result.Condition.Should().Be(ReceiverVatCondition.RegisteredTaxpayer);
    }

    [Fact]
    public async Task EmptyPersonaReturn_AnswersNull()
    {
        (await Lookup("""{"personaReturn":null}""")).Should().BeNull();
        (await Lookup("{}")).Should().BeNull();
    }

    [Theory]
    [InlineData(ReceiverVatCondition.RegisteredTaxpayer, "30")]
    [InlineData(ReceiverVatCondition.Monotributo, "20")]
    [InlineData(ReceiverVatCondition.Exempt, "32")]
    [InlineData(ReceiverVatCondition.NotSubjectToVat, "34")]
    public async Task ToReceiver_RegisteredConditionsUseTheNamedPath(ReceiverVatCondition expected, string taxId)
    {
        var result = await Lookup("""{"personaReturn":{"idPersona":"20123456786","datosGenerales":{"apellido":"Perez"},"datosRegimenGeneral":{"impuesto":{"idImpuesto":""" + taxId + "}}}}");

        result!.Condition.Should().Be(expected);
        result.ToReceiver().Should().Be(Receiver.Registered((RegisteredCondition)(int)expected, TaxId));
    }

    [Fact]
    public async Task ToReceiver_FinalConsumerCarriesTheCuit_AndContradictoryIsNull()
    {
        var final = await Lookup(Fixture("get-persona-v2-juridica.response.tree.json"));
        final!.ToReceiver().Should().Be(Receiver.FinalConsumerWithCuit(TaxId));

        var contradictory = await Lookup("""{"personaReturn":{"idPersona":"20123456786","datosRegimenGeneral":{"impuesto":{"idImpuesto":"30"}},"datosMonotributo":{"impuesto":{"idImpuesto":"20"}}}}""");
        contradictory!.Condition.Should().BeNull();
        contradictory.ToReceiver().Should().BeNull();
    }
}
