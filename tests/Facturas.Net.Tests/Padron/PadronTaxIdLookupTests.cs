using System.Text.Json;
using AwesomeAssertions;
using Facturas.Net.Tests.Support;

namespace Facturas.Net.Tests.Padron;

public class PadronTaxIdLookupTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static PadronHarness Harness(string tree) =>
        new PadronHarness().EnqueueTree("getIdPersonaListByDocumento", PadronHarness.A13Namespace, tree);

    [Fact]
    public async Task ReturnsEveryTaxId_AndUsesTheA13Ticket()
    {
        var harness = Harness(Fixtures.Read("Padron/get-id-persona-list-by-documento.response.tree.json"));

        var result = await harness.Client.GetTaxIdByDocumentAsync(12345678, cancellationToken: Ct);

        using var expected = JsonDocument.Parse(Fixtures.Read("Padron/get-id-persona-list-by-documento.expected.json"));
        result!.TaxIds.Should().Equal(expected.RootElement.GetProperty("taxIds").EnumerateArray().Select(e => e.GetString()));
        harness.PadronOperation().Elements().Select(e => e.Name.LocalName).Should().Equal("token", "sign", "cuitRepresentada", "documento");
        harness.PadronOperation().Element("documento")!.Value.Should().Be("12345678");
        harness.PadronRequests.Single().Uri.Should().Be(ArcaEndpoints.GetUrl(ArcaService.PadronA13, ArcaEnvironment.Test));
    }

    [Fact]
    public async Task SingleTaxId_IsAList()
    {
        var result = await Harness("""{"idPersonaListReturn":{"idPersona":20123456786}}""").Client.GetTaxIdByDocumentAsync(12345678, cancellationToken: Ct);

        result!.TaxIds.Should().Equal("20123456786");
    }

    [Fact]
    public async Task NoListReturn_AnswersNull_AndAnEmptyListHasNoTaxIds()
    {
        (await Harness("{}").Client.GetTaxIdByDocumentAsync(12345678, cancellationToken: Ct)).Should().BeNull();
        (await Harness("""{"idPersonaListReturn":null}""").Client.GetTaxIdByDocumentAsync(12345678, cancellationToken: Ct)).Should().BeNull();
        var empty = await Harness("""{"idPersonaListReturn":{"x":"1"}}""").Client.GetTaxIdByDocumentAsync(12345678, cancellationToken: Ct);
        empty!.TaxIds.Should().BeEmpty();
    }
}
