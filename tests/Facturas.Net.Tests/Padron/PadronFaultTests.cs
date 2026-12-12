using System.Text.Json;
using AwesomeAssertions;
using Facturas.Net.Tests.Support;

namespace Facturas.Net.Tests.Padron;

public class PadronFaultTests
{
    private const string PersonaTree = """{"personaReturn":{"idPersona":"20123456786"}}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly (string Operation, string Namespace, ArcaService Service)[] _services =
    [
        ("getPersona_v2", PadronHarness.A5Namespace, ArcaService.PadronA5),
        ("getIdPersonaListByDocumento", PadronHarness.A13Namespace, ArcaService.PadronA13),
        ("getPersona", PadronHarness.A10Namespace, ArcaService.PadronA10),
        ("getPersona", PadronHarness.A4Namespace, ArcaService.PadronA4),
    ];

    public static TheoryData<int, int> FaultCases()
    {
        var count = JsonDocument.Parse(Fixtures.Read("Padron/faults.cases.json")).RootElement.GetProperty("cases").GetArrayLength();
        return [.. Enumerable.Range(0, count).SelectMany(c => Enumerable.Range(0, _services.Length).Select(s => (c, s)))];
    }

    private static Task<object?> Call(PadronHarness harness, int service) => service switch
    {
        0 => Wrap(harness.Client.GetTaxpayerDetailsAsync(20123456786, cancellationToken: Ct)),
        1 => Wrap(harness.Client.GetTaxIdByDocumentAsync(12345678, cancellationToken: Ct)),
        2 => Wrap(harness.Client.GetTaxpayerSummaryAsync(20123456786, cancellationToken: Ct)),
        3 => Wrap(harness.Client.GetTaxpayerRecordAsync(20123456786, cancellationToken: Ct)),
        _ => throw new InvalidOperationException($"Unmapped service {service}."),
    };

    private static async Task<object?> Wrap<T>(Task<T> task) => await task;

    [Theory]
    [MemberData(nameof(FaultCases))]
    public async Task FaultCasesFixture(int index, int service)
    {
        using var cases = JsonDocument.Parse(Fixtures.Read("Padron/faults.cases.json"));
        var @case = cases.RootElement.GetProperty("cases")[index];
        var where = @case.GetProperty("where").GetString();
        var message = @case.GetProperty("faultstring").GetString()!;
        var code = @case.GetProperty("faultcode").GetString();
        var (operation, _, arcaService) = _services[service];
        var harness = new PadronHarness();
        if (where == "auth.login")
        {
            harness.FailNextLogin(message, code);
        }
        else
        {
            harness.EnqueueFault(message, code);
        }

        var act = () => Call(harness, service);

        switch (index)
        {
            case 0:
                var unauthorized = (await act.Should().ThrowAsync<ArcaAuthenticationException>()).Which;
                unauthorized.Reason.Should().Be(ArcaAuthenticationReason.UnauthorizedComputer);
                unauthorized.Service.Should().Be(arcaService);
                unauthorized.Operation.Should().Be(operation);
                unauthorized.ProviderCode.Should().Be(code);
                unauthorized.InnerException.Should().BeOfType<ArcaSoapFaultException>();
                harness.PadronRequests.Should().BeEmpty();
                break;
            case 1:
                (await act.Should().ThrowAsync<ArcaSoapFaultException>()).Which.Message.Should().Be(message);
                harness.PadronRequests.Should().BeEmpty();
                break;
            case 2:
                var relationship = (await act.Should().ThrowAsync<ArcaAuthenticationException>()).Which;
                relationship.Reason.Should().Be(ArcaAuthenticationReason.MissingRelationship);
                relationship.Service.Should().Be(arcaService);
                relationship.Operation.Should().Be(operation);
                harness.LoginCount.Should().Be(1);
                harness.PadronRequests.Should().ContainSingle();
                break;
            case 3:
                (await act()).Should().BeNull();
                break;
            case 4:
                (await act.Should().ThrowAsync<ArcaSoapFaultException>()).Which.Message.Should().Be(message);
                break;
            default:
                throw new InvalidOperationException($"Unmapped fault case {index}.");
        }
    }

    [Fact]
    public async Task InvalidResponseWithNoExisteText_IsNotMistakenForNotFound()
    {
        var harness = new PadronHarness().Enqueue(() => FakeHttpHandler.Response("<html>no existe</html>", 502, "text/html"));

        var act = () => harness.Client.GetTaxpayerDetailsAsync(20123456786, cancellationToken: Ct);

        await act.Should().ThrowAsync<ArcaInvalidSoapResponseException>();
    }

    [Fact]
    public async Task ForceRefresh_AsksForANewTicket()
    {
        var harness = new PadronHarness()
            .EnqueueTree("getPersona_v2", PadronHarness.A5Namespace, PersonaTree)
            .EnqueueTree("getPersona_v2", PadronHarness.A5Namespace, PersonaTree);

        await harness.Client.GetTaxpayerDetailsAsync(20123456786, cancellationToken: Ct);
        await harness.Client.GetTaxpayerDetailsAsync(20123456786, forceRefresh: true, cancellationToken: Ct);

        harness.LoginCount.Should().Be(2);
    }
}
