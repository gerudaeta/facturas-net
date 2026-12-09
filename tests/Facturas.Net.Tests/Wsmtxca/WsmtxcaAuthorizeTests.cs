using AwesomeAssertions;
using Facturas.Net.Internal;
using Facturas.Net.Tests.Support;

namespace Facturas.Net.Tests.Wsmtxca;

/// <summary>Casos de <c>autorizarComprobante</c> de <c>wsmtxca.test.ts</c>: lectura de la respuesta, clasificación y excepciones.</summary>
public class WsmtxcaAuthorizeTests
{
    private const string Op = "autorizarComprobante";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Fixture(string name) => Fixtures.Read($"Wsmtxca/{name}");

    private static async Task<WsmtxcaClassification> Run(WsmtxcaHarness harness)
    {
        var response = await harness.Client.AuthorizeAsync(WsmtxcaVouchers.FacturaA(), cancellationToken: Ct);
        return WsmtxcaAuthorizationClassifier.Classify(response);
    }

    private static WsmtxcaHarness WithBody(string content) => new WsmtxcaHarness().EnqueueBody($"<autorizarComprobanteResponse xmlns=\"{WsmtxcaHarness.Namespace}\">{content}</autorizarComprobanteResponse>");

    [Fact]
    public async Task Authorized_O_WithCaeAndNumber_IsOperationLevel()
    {
        var harness = new WsmtxcaHarness().EnqueueTree(Op, Fixture("autorizar-comprobante-authorized.response.tree.json"));

        var classification = await Run(harness);

        var authorized = classification.Should().BeOfType<WsmtxcaClassification.Authorized>().Subject;
        authorized.Cae.Should().Be("12345678901234");
        authorized.VoucherNumber.Should().Be(11);
        authorized.CaeExpiry.Should().Be(new DateOnly(2026, 3, 1));
        authorized.Evidence.OperationResult.Should().Be(WsfeResult.ApprovedWithObservations);
        authorized.Evidence.ResultLevel.Should().Be(ArcaFiscalResultLevel.Operation);
        harness.LoginCount.Should().Be(1);
        harness.WsmtxcaRequests.Should().ContainSingle();
    }

    [Fact]
    public async Task Authorized_A_WithObservations_KeepsThemNormalized()
    {
        var harness = new WsmtxcaHarness().EnqueueTree(Op, Fixture("autorizar-comprobante-observations.response.tree.json"));

        var authorized = (await Run(harness)).Should().BeOfType<WsmtxcaClassification.Authorized>().Subject;

        authorized.Evidence.OperationResult.Should().Be(WsfeResult.Approved);
        authorized.Evidence.Observations.Should().HaveCount(2);
        authorized.Evidence.Observations.Select(o => (o.Code, o.Message, o.Source, o.Category, o.ResultLevel)).Should().Equal(
            (504, "Observación uno", ArcaIssueSource.Observation, ArcaIssueCategory.Observation, (ArcaFiscalResultLevel?)ArcaFiscalResultLevel.Operation),
            (505, "Observación dos", ArcaIssueSource.Observation, ArcaIssueCategory.Observation, ArcaFiscalResultLevel.Operation));
        authorized.VoucherNumber.Should().Be(11);
    }

    [Fact]
    public async Task Rejected_R_WithoutCae_TreatsInfrastructureLookingCodesAsBusiness()
    {
        var harness = new WsmtxcaHarness().EnqueueTree(Op, Fixture("autorizar-comprobante-rejected.response.tree.json"));

        var rejected = (await Run(harness)).Should().BeOfType<WsmtxcaClassification.Rejected>().Subject;

        rejected.Evidence.OperationResult.Should().Be(WsfeResult.Rejected);
        rejected.Evidence.Errors.Select(e => (e.Code, e.Category, e.Source)).Should().Equal(
            (500, ArcaIssueCategory.Business, ArcaIssueSource.Error),
            (501, ArcaIssueCategory.Business, ArcaIssueSource.Error),
            (502, ArcaIssueCategory.Business, ArcaIssueSource.Error));
        harness.LoginCount.Should().Be(1);
        harness.WsmtxcaRequests.Should().ContainSingle();
    }

    [Fact]
    public async Task Contradictory_R_WithCae_RetainsEvidence()
    {
        var harness = new WsmtxcaHarness().EnqueueTree(Op, Fixture("autorizar-comprobante-contradictory.response.tree.json"));

        var indeterminate = (await Run(harness)).Should().BeOfType<WsmtxcaClassification.Indeterminate>().Subject.Attempt;

        indeterminate.Reason.Should().Be(IndeterminateReason.ContradictoryResponse);
        indeterminate.Evidence.OperationResult.Should().Be(WsfeResult.Rejected);
        indeterminate.Cae.Should().Be("12345678901234");
        indeterminate.VoucherNumber.Should().Be(11);
    }

    [Fact]
    public async Task Contradictory_A_WithErrors()
    {
        var harness = WithBody("<resultado>A</resultado><comprobanteResponse><CAE>1</CAE><numeroComprobante>3</numeroComprobante></comprobanteResponse><arrayErrores><codigoDescripcion><codigo>500</codigo><descripcion>x</descripcion></codigoDescripcion></arrayErrores>");

        (await Run(harness)).Should().BeOfType<WsmtxcaClassification.Indeterminate>().Which.Attempt.Reason.Should().Be(IndeterminateReason.ContradictoryResponse);
    }

    [Theory]
    [InlineData("12abc")]
    [InlineData("0")]
    [InlineData("100000000")]
    [InlineData("-3")]
    public async Task InvalidNumber_KeepsCaeAndObservations_WithoutVoucherNumber(string number)
    {
        var tree = Fixture("autorizar-comprobante-invalid-number.cases.json");
        using var document = System.Text.Json.JsonDocument.Parse(tree);
        var response = document.RootElement.GetProperty("response").GetRawText().Replace("<caso>", number, StringComparison.Ordinal);
        var harness = new WsmtxcaHarness().EnqueueTree(Op, response);

        var attempt = (await Run(harness)).Should().BeOfType<WsmtxcaClassification.Indeterminate>().Subject.Attempt;

        attempt.Reason.Should().Be(IndeterminateReason.InvalidResponse);
        attempt.Result.Should().Be(WsfeResult.Approved);
        attempt.Evidence.ResultLevel.Should().Be(ArcaFiscalResultLevel.Operation);
        attempt.Evidence.OperationResult.Should().Be(WsfeResult.Approved);
        attempt.Cae.Should().Be("12345678901234");
        attempt.CaeExpiry.Should().Be(new DateOnly(2026, 3, 11));
        attempt.Evidence.Observations.Should().ContainSingle().Which.Should().Match<ArcaFiscalIssue>(o => o.Code == 504 && o.Message == "Observación");
        attempt.VoucherNumber.Should().BeNull();
        harness.WsmtxcaRequests.Should().ContainSingle();
    }

    [Fact]
    public async Task EmptyPayloadNumber_IsNotReplacedByTheOuterOne()
    {
        var harness = WithBody("<resultado>R</resultado><numeroComprobante>12</numeroComprobante><comprobanteResponse><numeroComprobante/></comprobanteResponse><arrayErrores><codigoDescripcion><codigo>500</codigo><descripcion>Unidad inválida</descripcion></codigoDescripcion></arrayErrores>");

        var attempt = (await Run(harness)).Should().BeOfType<WsmtxcaClassification.Indeterminate>().Subject.Attempt;

        attempt.Reason.Should().Be(IndeterminateReason.InvalidResponse);
        attempt.Evidence.OperationResult.Should().Be(WsfeResult.Rejected);
        attempt.Evidence.Errors.Should().ContainSingle().Which.Code.Should().Be(500);
        attempt.VoucherNumber.Should().BeNull();
    }

    [Fact]
    public async Task OuterFieldsAreUsedWhenThePayloadLacksThem_AndMaxNumberIsAccepted()
    {
        var harness = WithBody("<resultado>O</resultado><numeroComprobante>99999999</numeroComprobante><codigoAutorizacion>12345678901234</codigoAutorizacion><fechaVencimiento>2026-03-11T00:00:00</fechaVencimiento>");

        var authorized = (await Run(harness)).Should().BeOfType<WsmtxcaClassification.Authorized>().Subject;

        authorized.VoucherNumber.Should().Be(99_999_999);
        authorized.Cae.Should().Be("12345678901234");
        authorized.CaeExpiry.Should().Be(new DateOnly(2026, 3, 11));
    }

    [Fact]
    public async Task MissingNumber_IsIncompleteAndKeepsTheCae()
    {
        var harness = WithBody("<resultado>A</resultado><comprobanteResponse><CAE>12345678901234</CAE></comprobanteResponse>");

        var attempt = (await Run(harness)).Should().BeOfType<WsmtxcaClassification.Indeterminate>().Subject.Attempt;

        attempt.Reason.Should().Be(IndeterminateReason.IncompleteResponse);
        attempt.Cae.Should().Be("12345678901234");
        attempt.VoucherNumber.Should().BeNull();
    }

    [Theory]
    [InlineData("20260301", 2026, 3, 1)]
    [InlineData("2026-03-01", 2026, 3, 1)]
    [InlineData("2026-03-01T00:00:00-03:00", 2026, 3, 1)]
    public async Task CaeExpiry_IsNormalized(string wire, int year, int month, int day)
    {
        var harness = WithBody($"<resultado>A</resultado><comprobanteResponse><CAE>1</CAE><fechaVencimientoCAE>{wire}</fechaVencimientoCAE><numeroComprobante>5</numeroComprobante></comprobanteResponse>");

        (await Run(harness)).Should().BeOfType<WsmtxcaClassification.Authorized>().Which.CaeExpiry.Should().Be(new DateOnly(year, month, day));
    }

    [Fact]
    public async Task CaeExpiry_Garbage_IsAbsentButStillAuthorized()
    {
        var harness = WithBody("<resultado> a </resultado><comprobanteResponse><CAE>1</CAE><fechaVencimientoCAE>mañana</fechaVencimientoCAE><numeroComprobante>5</numeroComprobante></comprobanteResponse>");

        (await Run(harness)).Should().BeOfType<WsmtxcaClassification.Authorized>().Which.CaeExpiry.Should().BeNull();
    }

    [Theory]
    [InlineData("autorizarComprobanteResult")]
    [InlineData("comprobanteCAEResponse")]
    [InlineData("comprobanteCAEReponse")]
    public async Task ResponseWrappers_AreUnwrapped(string wrapper)
    {
        var harness = new WsmtxcaHarness().EnqueueBody($"<x xmlns=\"{WsmtxcaHarness.Namespace}\"><{wrapper}><resultado>A</resultado><CAE>9</CAE><numeroComprobante>2</numeroComprobante></{wrapper}></x>");

        (await Run(harness)).Should().BeOfType<WsmtxcaClassification.Authorized>().Which.VoucherNumber.Should().Be(2);
    }

    [Fact]
    public async Task UnknownResult_IsIncomplete()
    {
        var harness = WithBody("<resultado>Z</resultado>");

        var attempt = (await Run(harness)).Should().BeOfType<WsmtxcaClassification.Indeterminate>().Subject.Attempt;

        attempt.Reason.Should().Be(IndeterminateReason.IncompleteResponse);
        attempt.Result.Should().Be(WsfeResult.Unknown);
    }

    [Fact]
    public async Task AuthenticationTextInErrors_IsAuthenticationRejected()
    {
        var harness = WithBody("<resultado>R</resultado><arrayErrores><codigoDescripcion><codigo>1000</codigo><descripcion>No autorizado a acceder al servicio</descripcion></codigoDescripcion></arrayErrores>");

        var attempt = (await Run(harness)).Should().BeOfType<WsmtxcaClassification.Indeterminate>().Subject.Attempt;

        attempt.Reason.Should().Be(IndeterminateReason.AuthenticationRejected);
        attempt.Authentication.Should().NotBeNull();
        attempt.Authentication!.Reason.Should().Be(ArcaAuthenticationReason.AuthenticationRejected);
        attempt.Authentication.ProviderCode.Should().Be("1000");
    }

    [Fact]
    public async Task Issues_ObjectOrArray_AndDefaultMessage()
    {
        var harness = WithBody("<resultado>R</resultado><arrayErrores><codigoDescripcion><codigo>500</codigo></codigoDescripcion></arrayErrores>");

        var rejected = (await Run(harness)).Should().BeOfType<WsmtxcaClassification.Rejected>().Subject;

        rejected.Evidence.Errors.Should().ContainSingle().Which.Message.Should().Be("Unknown WSMTXCA issue");
    }

    [Fact]
    public async Task TransportFailure_IsThrownOnce_AndClassifiedAsTransportError()
    {
        var harness = new WsmtxcaHarness().Enqueue(() => throw new HttpRequestException("connection lost"));

        var act = () => harness.Client.AuthorizeAsync(WsmtxcaVouchers.FacturaA(), cancellationToken: Ct);

        var error = (await act.Should().ThrowAsync<ArcaTransportException>()).Which;
        harness.WsmtxcaRequests.Should().ContainSingle();
        WsmtxcaAuthorizationClassifier.FromException(error).Reason.Should().Be(IndeterminateReason.TransportError);
    }

    [Fact]
    public async Task AuthFault_IsNotRetried_AndKeepsTheFaultCodeAsProviderCode()
    {
        var harness = new WsmtxcaHarness().EnqueueFault("Token vencido Fecha y Hora de Vencimiento del Token Enviado", "soapenv:Client");

        var act = () => harness.Client.AuthorizeAsync(WsmtxcaVouchers.FacturaA(), cancellationToken: Ct);

        var error = (await act.Should().ThrowAsync<ArcaSoapFaultException>()).Which;
        var attempt = WsmtxcaAuthorizationClassifier.FromException(error);
        attempt.Reason.Should().Be(IndeterminateReason.AuthenticationRejected);
        attempt.Authentication.Should().Be(new ArcaAuthenticationEvidence(ArcaAuthenticationReason.InvalidToken, "soapenv:Client"));
        harness.LoginCount.Should().Be(1);
        harness.WsmtxcaRequests.Should().ContainSingle();
    }

    [Fact]
    public async Task OtherFaults_AndInvalidResponses_AreClassifiedLikeWsfe()
    {
        WsmtxcaAuthorizationClassifier.FromException(new ArcaSoapFaultException("boom", "soap:Server")).Reason.Should().Be(IndeterminateReason.SoapFault);
        WsmtxcaAuthorizationClassifier.FromException(new ArcaInvalidSoapResponseException("bad")).Reason.Should().Be(IndeterminateReason.InvalidResponse);
        WsmtxcaAuthorizationClassifier.FromException(new InvalidOperationException("x")).Reason.Should().Be(IndeterminateReason.UnexpectedError);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task AuthorizeAsync_UsesRepresentedTaxIdOrTheClientsOne_AndForceRefreshLogsInAgain()
    {
        var harness = new WsmtxcaHarness()
            .EnqueueTree(Op, Fixture("autorizar-comprobante-authorized.response.tree.json"))
            .EnqueueTree(Op, Fixture("autorizar-comprobante-authorized.response.tree.json"));

        await harness.Client.AuthorizeAsync(WsmtxcaVouchers.FacturaA(), 20304050607, cancellationToken: Ct);
        await harness.Client.AuthorizeAsync(WsmtxcaVouchers.FacturaA(), forceRefresh: true, cancellationToken: Ct);

        harness.Operation(0).Elements().First().Element("cuitRepresentada")!.Value.Should().Be("20304050607");
        harness.Operation(1).Elements().First().Element("cuitRepresentada")!.Value.Should().Be("20123456789");
        harness.LoginCount.Should().Be(2);
    }

    [Fact]
    public async Task AuthorizeAsync_NullVoucher_Throws()
    {
        var harness = new WsmtxcaHarness();

        var act = () => harness.Client.AuthorizeAsync(null!, cancellationToken: Ct);

        await act.Should().ThrowAsync<ArgumentNullException>();
    }
}
