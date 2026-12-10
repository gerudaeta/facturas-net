using System.Xml.Linq;
using AwesomeAssertions;
using Facturas.Net.Tests.Support;

namespace Facturas.Net.Tests.Wsfex;

/// <summary>Un snapshot Verify por forma de request de WSFEX, revisado a mano contra el que arma el original.</summary>
public class WsfexRequestTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Task Check(WsfexHarness harness, string operation) =>
        Verify(XDocument.Parse(harness.WsfexRequests[0].Body)).UseDirectory("Snapshots").UseFileName($"WsfexRequest.{operation}");

    [Fact]
    public async Task FEXGetLast_ID()
    {
        var harness = new WsfexHarness().EnqueueOk("FEXGetLast_ID", "<FEXResultGet><Id>1</Id></FEXResultGet>");
        await harness.Client.GetLastRequestIdAsync(cancellationToken: Ct);
        await Check(harness, nameof(FEXGetLast_ID));
    }

    [Fact]
    public async Task FEXGetLast_CMP()
    {
        var harness = new WsfexHarness().EnqueueOk("FEXGetLast_CMP", "<FEXResult_LastCMP><Cbte_nro>6</Cbte_nro></FEXResult_LastCMP>");
        await harness.Client.GetLastVoucherNumberAsync(3, 19, cancellationToken: Ct);
        await Check(harness, nameof(FEXGetLast_CMP));
    }

    [Fact]
    public async Task FEXGetCMP()
    {
        var harness = new WsfexHarness().EnqueueError("FEXGetCMP", "1020", "Comprobante inexistente");
        await harness.Client.LookupVoucherAsync(3, 19, 7, cancellationToken: Ct);
        await Check(harness, nameof(FEXGetCMP));
    }

    [Fact]
    public async Task FEXGetPARAM_PtoVenta()
    {
        var harness = new WsfexHarness().EnqueueOk("FEXGetPARAM_PtoVenta", "<FEXResultGet></FEXResultGet>");
        await harness.Client.GetSalesPointsAsync(cancellationToken: Ct);
        await Check(harness, nameof(FEXGetPARAM_PtoVenta));
    }

    [Fact]
    public async Task FEXGetPARAM_Ctz()
    {
        var harness = new WsfexHarness().EnqueueOk("FEXGetPARAM_Ctz", "<FEXResultGet><Mon_ctz>1450.5</Mon_ctz><Mon_fecha>20260930</Mon_fecha></FEXResultGet>");
        await harness.Client.GetExchangeRateAsync("DOL", new DateOnly(2026, 9, 30), cancellationToken: Ct);
        await Check(harness, nameof(FEXGetPARAM_Ctz));
    }

    [Fact]
    public async Task FEXGetPARAM_Ctz_WithoutDate()
    {
        var harness = new WsfexHarness().EnqueueOk("FEXGetPARAM_Ctz", "<FEXResultGet><Mon_ctz>1450.5</Mon_ctz><Mon_fecha>20260930</Mon_fecha></FEXResultGet>");
        await harness.Client.GetExchangeRateAsync("DOL", cancellationToken: Ct);
        await Check(harness, nameof(FEXGetPARAM_Ctz_WithoutDate));
    }

    [Fact]
    public async Task FEXCheck_Permiso()
    {
        var harness = new WsfexHarness().EnqueueOk("FEXCheck_Permiso", "<FEXResultGet><Status>OK</Status></FEXResultGet>");
        await harness.Client.CheckPermitAsync("09052EC01006154G", 203, cancellationToken: Ct);
        await Check(harness, nameof(FEXCheck_Permiso));
    }

    [Fact]
    public async Task Envelope_DeclaresSoap11()
    {
        var harness = new WsfexHarness().EnqueueOk("FEXGetLast_ID", "<FEXResultGet><Id>1</Id></FEXResultGet>");
        await harness.Client.GetLastRequestIdAsync(cancellationToken: Ct);

        harness.WsfexRequests[0].Body.Should().Contain("xmlns:soap=\"http://schemas.xmlsoap.org/soap/envelope/\"");
        harness.Operation().Name.NamespaceName.Should().Be("http://ar.gov.afip.dif.fexv1/");
    }
}
