using AwesomeAssertions;
using Facturas.Net.Tests.Support;

namespace Facturas.Net.Tests.Wsfex;

/// <summary>Clasificación de la respuesta de <c>FEXAuthorize</c> (bloque "issue classification" del original).</summary>
public class WsfexAuthorizeClassificationTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string AuthResult(params (string Name, string Value)[] overrides)
    {
        var fields = new List<(string Name, string Value)>
        {
            ("Id", "41"),
            ("Cuit", "20123456786"),
            ("Cbte_tipo", "19"),
            ("Punto_vta", "3"),
            ("Cbte_nro", "7"),
            ("Cae", "75123456789012"),
            ("Fch_venc_Cae", "20261011"),
            ("Fch_cbte", "20261001"),
            ("Resultado", "A"),
            ("Reproceso", "N"),
            ("Motivos_Obs", string.Empty),
        };
        foreach (var (name, value) in overrides)
        {
            fields[fields.FindIndex(f => f.Name == name)] = (name, value);
        }

        return "<FEXResultAuth>" + string.Concat(fields.Select(f => $"<{f.Name}>{f.Value}</{f.Name}>")) + "</FEXResultAuth>";
    }

    private static Task<WsfexAuthorizationOutcome> Authorize(WsfexHarness harness) =>
        harness.Client.AuthorizeAsync(WsfexVouchers.GoodsInvoice(), 41, 7, cancellationToken: Ct);

    private static ArcaFiscalIssue Issue(int code, string message, ArcaIssueCategory category) =>
        new(code, message) { Source = ArcaIssueSource.Error, Category = category, ResultLevel = ArcaFiscalResultLevel.Header };

    [Fact]
    public async Task Authorized_CarriesTheEchoAndTheReprocessFlag()
    {
        var harness = new WsfexHarness().EnqueueOk("FEXAuthorize", AuthResult());

        var outcome = await Authorize(harness);

        var authorized = outcome.Should().BeOfType<WsfexAuthorizationOutcome.Authorized>().Which;
        (authorized.Cae, authorized.CaeExpiry, authorized.VoucherNumber).Should().Be(("75123456789012", new DateOnly(2026, 10, 11), 7L));
        authorized.Result.Should().Be(WsfeResult.Approved);
        authorized.Reprocessed.Should().BeFalse();
        authorized.Echo.Should().Be(new WsfexEcho(41, 3, 19, 7, new DateOnly(2026, 10, 1)));
        authorized.Errors.Should().BeEmpty();
        authorized.Observations.Should().BeEmpty();
    }

    [Fact]
    public async Task ARepeatedId_IsReportedAsReprocessed_WithTheStoredAnswer()
    {
        var harness = new WsfexHarness().EnqueueOk("FEXAuthorize", AuthResult(("Id", "40"), ("Cbte_nro", "6"), ("Reproceso", "S")));

        var outcome = await Authorize(harness);

        var authorized = outcome.Should().BeOfType<WsfexAuthorizationOutcome.Authorized>().Which;
        (authorized.VoucherNumber, authorized.Reprocessed).Should().Be((6L, true));
        (authorized.Echo!.Id, authorized.Echo.Number).Should().Be((40L, 6L));
    }

    [Fact]
    public async Task ObservationCodes_AreKeptAsObservations_OnAnAuthorizedVoucher()
    {
        var harness = new WsfexHarness().EnqueueOk("FEXAuthorize", AuthResult(("Motivos_Obs", "14; 16")));

        var outcome = await Authorize(harness);

        outcome.Should().BeOfType<WsfexAuthorizationOutcome.Authorized>();
        outcome.Observations.Should().Equal(
            new ArcaFiscalIssue(14, "14") { Source = ArcaIssueSource.Observation, Category = ArcaIssueCategory.Observation, ResultLevel = ArcaFiscalResultLevel.Header },
            new ArcaFiscalIssue(16, "16") { Source = ArcaIssueSource.Observation, Category = ArcaIssueCategory.Observation, ResultLevel = ArcaFiscalResultLevel.Header });
    }

    [Fact]
    public async Task UncodedObservationText_IsOneObservation()
    {
        var harness = new WsfexHarness().EnqueueOk("FEXAuthorize", AuthResult(("Motivos_Obs", "Observado por padron")));

        var outcome = await Authorize(harness);

        outcome.Observations.Should().ContainSingle().Which.Should().Match<ArcaFiscalIssue>(i => i.Message == "Observado por padron" && i.Code == 0);
    }

    [Fact]
    public async Task AnApprovalWithoutACae_IsIncomplete()
    {
        var harness = new WsfexHarness().EnqueueOk("FEXAuthorize", AuthResult(("Cae", string.Empty)));

        var outcome = await Authorize(harness);

        var indeterminate = outcome.Should().BeOfType<WsfexAuthorizationOutcome.Indeterminate>().Which;
        indeterminate.Reason.Should().Be(IndeterminateReason.IncompleteResponse);
        indeterminate.Result.Should().Be(WsfeResult.Approved);
        indeterminate.Echo!.Number.Should().Be(7);
    }

    [Theory]
    [InlineData("Fch_venc_Cae")]
    [InlineData("Cbte_nro")]
    public async Task AnApprovalWithoutExpiryOrNumber_IsIncomplete(string missing)
    {
        var harness = new WsfexHarness().EnqueueOk("FEXAuthorize", AuthResult((missing, string.Empty)));

        var outcome = await Authorize(harness);

        outcome.Should().BeOfType<WsfexAuthorizationOutcome.Indeterminate>().Which.Reason.Should().Be(IndeterminateReason.IncompleteResponse);
    }

    [Fact]
    public async Task AMissingResult_IsIncomplete()
    {
        var harness = new WsfexHarness().EnqueueOk("FEXAuthorize", AuthResult(("Resultado", string.Empty), ("Cae", string.Empty)));

        var outcome = await Authorize(harness);

        var indeterminate = outcome.Should().BeOfType<WsfexAuthorizationOutcome.Indeterminate>().Which;
        (indeterminate.Reason, indeterminate.Result).Should().Be((IndeterminateReason.IncompleteResponse, (WsfeResult?)null));
    }

    [Fact]
    public async Task ARejection_KeepsItsReasonsAsBusinessObservations()
    {
        var harness = new WsfexHarness().EnqueueOk("FEXAuthorize", AuthResult(("Cae", string.Empty), ("Fch_venc_Cae", string.Empty), ("Resultado", "R"), ("Motivos_Obs", "21")));

        var outcome = await Authorize(harness);

        outcome.Should().BeOfType<WsfexAuthorizationOutcome.Rejected>();
        outcome.Result.Should().Be(WsfeResult.Rejected);
        outcome.Errors.Should().BeEmpty();
        outcome.Observations.Should().Equal(
            new ArcaFiscalIssue(21, "21") { Source = ArcaIssueSource.Observation, Category = ArcaIssueCategory.Business, ResultLevel = ArcaFiscalResultLevel.Header });
    }

    [Theory]
    [InlineData("1000", ArcaAuthenticationReason.InvalidToken)]
    [InlineData("1001", ArcaAuthenticationReason.MissingRelationship)]
    public async Task ErrCode1000And1001_AreAuthenticationRejected_WithoutRetrying(string code, ArcaAuthenticationReason reason)
    {
        var harness = new WsfexHarness().EnqueueError("FEXAuthorize", code, "Usuario no autorizado a realizar esta operación");

        var outcome = await Authorize(harness);

        var indeterminate = outcome.Should().BeOfType<WsfexAuthorizationOutcome.Indeterminate>().Which;
        indeterminate.Reason.Should().Be(IndeterminateReason.AuthenticationRejected);
        indeterminate.Authentication.Should().Be(new ArcaAuthenticationEvidence(reason, code));
        indeterminate.Errors.Should().Equal(Issue(int.Parse(code), "Usuario no autorizado a realizar esta operación", ArcaIssueCategory.Infrastructure));
        harness.LoginCount.Should().Be(1);
        harness.WsfexRequests.Should().ContainSingle();
    }

    [Theory]
    [InlineData("500")]
    [InlineData("501")]
    [InlineData("502")]
    [InlineData("505")]
    public async Task InfrastructureErrCodes_KeepTheOutcomeIndeterminate(string code)
    {
        var harness = new WsfexHarness().EnqueueError("FEXAuthorize", code, "Error interno - Autorizador - Transaccion Activa");

        var outcome = await Authorize(harness);

        var indeterminate = outcome.Should().BeOfType<WsfexAuthorizationOutcome.Indeterminate>().Which;
        indeterminate.Reason.Should().Be(IndeterminateReason.IncompleteResponse);
        indeterminate.Errors.Should().Equal(Issue(int.Parse(code), "Error interno - Autorizador - Transaccion Activa", ArcaIssueCategory.Infrastructure));
    }

    [Theory]
    [InlineData("1014")]
    [InlineData("1510")]
    [InlineData("1535")]
    [InlineData("1607")]
    [InlineData("1668")]
    [InlineData("2053")]
    public async Task BusinessErrCodes_AreRejectedAtHeaderLevel(string code)
    {
        var harness = new WsfexHarness().EnqueueError("FEXAuthorize", code, "Validacion");

        var outcome = await Authorize(harness);

        outcome.Should().BeOfType<WsfexAuthorizationOutcome.Rejected>();
        outcome.Result.Should().BeNull();
        outcome.Echo.Should().BeNull();
        outcome.Errors.Should().Equal(Issue(int.Parse(code), "Validacion", ArcaIssueCategory.Business));
        outcome.Observations.Should().BeEmpty();
    }

    [Fact]
    public async Task TheZeroFilledEchoOfAFailedRequest_IsDropped()
    {
        var harness = new WsfexHarness().EnqueueResult(
            "FEXAuthorize",
            "<FEXResultAuth><Id>41</Id><Cuit>0</Cuit><Cbte_tipo>0</Cbte_tipo><Punto_vta>0</Punto_vta><Cbte_nro>0</Cbte_nro></FEXResultAuth>"
            + "<FEXErr><ErrCode>1535</ErrCode><ErrMsg>No corresponde en secuencia</ErrMsg></FEXErr>");

        var outcome = await Authorize(harness);

        outcome.Should().BeOfType<WsfexAuthorizationOutcome.Rejected>();
        outcome.Echo.Should().Be(new WsfexEcho(41, null, null, null, null));
    }

    [Fact]
    public async Task AnErrorWithACae_IsContradictory()
    {
        var harness = new WsfexHarness().EnqueueResult(
            "FEXAuthorize", AuthResult() + "<FEXErr><ErrCode>1510</ErrCode><ErrMsg>Punto de venta</ErrMsg></FEXErr>");

        var outcome = await Authorize(harness);

        var indeterminate = outcome.Should().BeOfType<WsfexAuthorizationOutcome.Indeterminate>().Which;
        (indeterminate.Reason, indeterminate.Cae).Should().Be((IndeterminateReason.ContradictoryResponse, "75123456789012"));
    }

    [Fact]
    public async Task AnErrorWithAnApprovedResultAndNoCae_IsContradictory()
    {
        var harness = new WsfexHarness().EnqueueResult(
            "FEXAuthorize", AuthResult(("Cae", string.Empty)) + "<FEXErr><ErrCode>1510</ErrCode><ErrMsg>Punto de venta</ErrMsg></FEXErr>");

        var outcome = await Authorize(harness);

        outcome.Should().BeOfType<WsfexAuthorizationOutcome.Indeterminate>().Which.Reason.Should().Be(IndeterminateReason.ContradictoryResponse);
    }

    [Fact]
    public async Task ARejectionWithACae_IsContradictory()
    {
        var harness = new WsfexHarness().EnqueueOk("FEXAuthorize", AuthResult(("Resultado", "R")));

        var outcome = await Authorize(harness);

        outcome.Should().BeOfType<WsfexAuthorizationOutcome.Indeterminate>().Which.Reason.Should().Be(IndeterminateReason.ContradictoryResponse);
    }

    [Fact]
    public async Task AnObservedResult_IsNotTrusted()
    {
        var harness = new WsfexHarness().EnqueueOk("FEXAuthorize", AuthResult(("Resultado", "O")));

        var outcome = await Authorize(harness);

        var indeterminate = outcome.Should().BeOfType<WsfexAuthorizationOutcome.Indeterminate>().Which;
        (indeterminate.Reason, indeterminate.Result).Should().Be((IndeterminateReason.IncompleteResponse, WsfeResult.ApprovedWithObservations));
    }

    [Fact]
    public async Task ATransportFailure_IsIndeterminate()
    {
        var harness = new WsfexHarness().Enqueue(() => throw new HttpRequestException("socket hang up"));

        var outcome = await Authorize(harness);

        var indeterminate = outcome.Should().BeOfType<WsfexAuthorizationOutcome.Indeterminate>().Which;
        indeterminate.Reason.Should().Be(IndeterminateReason.TransportError);
        indeterminate.Errors.Should().BeEmpty();
        indeterminate.Observations.Should().BeEmpty();
        indeterminate.Echo.Should().BeNull();
        indeterminate.Authentication.Should().BeNull();
        harness.WsfexRequests.Should().ContainSingle();
    }

    [Fact]
    public async Task ASoapFault_IsIndeterminate()
    {
        const string fault = "<soap:Envelope xmlns:soap=\"http://schemas.xmlsoap.org/soap/envelope/\"><soap:Body><soap:Fault><faultcode>soap:Server</faultcode><faultstring>boom</faultstring></soap:Fault></soap:Body></soap:Envelope>";
        var harness = new WsfexHarness().Enqueue(() => FakeHttpHandler.Response(fault, 500));

        var outcome = await Authorize(harness);

        outcome.Should().BeOfType<WsfexAuthorizationOutcome.Indeterminate>().Which.Reason.Should().Be(IndeterminateReason.SoapFault);
    }

    [Fact]
    public async Task AnUnreadableResponse_IsIndeterminate()
    {
        var harness = new WsfexHarness().Enqueue(() => FakeHttpHandler.Response("<html>nope</html>", 200, "text/html"));

        var outcome = await Authorize(harness);

        outcome.Should().BeOfType<WsfexAuthorizationOutcome.Indeterminate>().Which.Reason.Should().Be(IndeterminateReason.InvalidResponse);
    }

    [Fact]
    public async Task AnAuthenticationFault_IsAuthenticationRejected()
    {
        const string fault = "<soap:Envelope xmlns:soap=\"http://schemas.xmlsoap.org/soap/envelope/\"><soap:Body><soap:Fault><faultcode>soap:Server</faultcode><faultstring>Computador no autorizado a acceder al servicio</faultstring></soap:Fault></soap:Body></soap:Envelope>";
        var harness = new WsfexHarness().Enqueue(() => FakeHttpHandler.Response(fault, 500));

        var outcome = await Authorize(harness);

        var indeterminate = outcome.Should().BeOfType<WsfexAuthorizationOutcome.Indeterminate>().Which;
        (indeterminate.Reason, indeterminate.Authentication!.Reason).Should().Be((IndeterminateReason.AuthenticationRejected, ArcaAuthenticationReason.UnauthorizedComputer));
    }

    [Fact]
    public async Task ACallerCancellation_Propagates()
    {
        using var cts = new CancellationTokenSource();
        var harness = new WsfexHarness().Enqueue(() =>
        {
            cts.Cancel();
            throw new OperationCanceledException(cts.Token);
        });

        var act = () => harness.Client.AuthorizeAsync(WsfexVouchers.GoodsInvoice(), 41, 7, cancellationToken: cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }
}
