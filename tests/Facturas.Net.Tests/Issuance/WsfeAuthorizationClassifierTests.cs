using AwesomeAssertions;
using Facturas.Net.Internal;

namespace Facturas.Net.Tests.Issuance;

public class WsfeAuthorizationClassifierTests
{
    private static readonly DateOnly _expiry = new(2026, 5, 1);

    private static WsfeAuthorizationResponse Response(
        WsfeResult? header = null,
        WsfeResult? detail = null,
        string? cae = null,
        DateOnly? expiry = null,
        IReadOnlyList<ArcaFiscalIssue>? errors = null,
        IReadOnlyList<ArcaFiscalIssue>? observations = null,
        bool withDetail = true)
    {
        WsfeAuthorizationDetail[] details = withDetail || detail is not null
            ? [new WsfeAuthorizationDetail(null, null, null, null, null, null, detail, cae, expiry, observations ?? [])]
            : [];
        return new WsfeAuthorizationResponse(
            header is null ? null : new WsfeAuthorizationHeader(null, null, null, null, null, header, null),
            details,
            errors ?? [],
            []);
    }

    private static IndeterminateAttempt Indeterminate(WsfeAuthorizationResponse response) =>
        WsfeAuthorizationClassifier.Classify(response).Should().BeOfType<WsfeClassification.Indeterminate>().Subject.Attempt;

    [Fact]
    public void Classify_AuthorizedWithEveryObservation_KeepsThemAsObservationsWithDetailLevel()
    {
        var response = Response(WsfeResult.Approved, WsfeResult.Approved, "123456789", _expiry, observations: [new ArcaFiscalIssue(10041, "Primera"), new ArcaFiscalIssue(10042, "Segunda")]);

        var authorized = WsfeAuthorizationClassifier.Classify(response).Should().BeOfType<WsfeClassification.Authorized>().Subject;

        authorized.Cae.Should().Be("123456789");
        authorized.CaeExpiry.Should().Be(_expiry);
        authorized.Evidence.HeaderResult.Should().Be(WsfeResult.Approved);
        authorized.Evidence.DetailResult.Should().Be(WsfeResult.Approved);
        authorized.Evidence.ResultLevel.Should().Be(ArcaFiscalResultLevel.Detail);
        authorized.Evidence.Errors.Should().BeEmpty();
        authorized.Evidence.Observations.Should().Equal(
            new ArcaFiscalIssue(10041, "Primera") { Source = ArcaIssueSource.Observation, Category = ArcaIssueCategory.Observation, ResultLevel = ArcaFiscalResultLevel.Detail },
            new ArcaFiscalIssue(10042, "Segunda") { Source = ArcaIssueSource.Observation, Category = ArcaIssueCategory.Observation, ResultLevel = ArcaFiscalResultLevel.Detail });
    }

    [Fact]
    public void Classify_AuthorizedWithoutHeader_IsStillAuthorized()
    {
        WsfeAuthorizationClassifier.Classify(Response(detail: WsfeResult.Approved, cae: "1", expiry: _expiry)).Should().BeOfType<WsfeClassification.Authorized>();
    }

    [Fact]
    public void Classify_DetailRejection_KeepsObservationsAsBusinessIssues()
    {
        var response = Response(detail: WsfeResult.Rejected, observations: [new ArcaFiscalIssue(10016, "Número incorrecto"), new ArcaFiscalIssue(10017, "Fecha inválida")]);

        var rejected = WsfeAuthorizationClassifier.Classify(response).Should().BeOfType<WsfeClassification.Rejected>().Subject;

        rejected.Evidence.ResultLevel.Should().Be(ArcaFiscalResultLevel.Detail);
        rejected.Evidence.Observations.Select(o => (o.Code, o.Category)).Should().Equal((10016, ArcaIssueCategory.Business), (10017, ArcaIssueCategory.Business));
        rejected.Evidence.Issues.Select(i => i.Code).Should().Equal(10016, 10017);
    }

    [Fact]
    public void Classify_HeaderRejectionWithOnlyBusinessErrors_IsRejectedAtHeaderLevel()
    {
        var response = Response(WsfeResult.Rejected, withDetail: false, errors: [new ArcaFiscalIssue(10002, "CantReg inválido"), new ArcaFiscalIssue(1005, "Punto de venta inválido")]);

        var rejected = WsfeAuthorizationClassifier.Classify(response).Should().BeOfType<WsfeClassification.Rejected>().Subject;

        rejected.Evidence.ResultLevel.Should().Be(ArcaFiscalResultLevel.Header);
        rejected.Evidence.Errors.Should().OnlyContain(e => e.Category == ArcaIssueCategory.Business && e.Source == ArcaIssueSource.Error && e.ResultLevel == ArcaFiscalResultLevel.Header);
    }

    [Theory]
    [InlineData(500)]
    [InlineData(501)]
    [InlineData(502)]
    public void Classify_InfrastructureError_IsIncompleteResponseEvenWithHeaderRejection(int code)
    {
        var attempt = Indeterminate(Response(WsfeResult.Rejected, withDetail: false, errors: [new ArcaFiscalIssue(code, "Transacción activa")]));

        attempt.Reason.Should().Be(IndeterminateReason.IncompleteResponse);
        attempt.Result.Should().Be(WsfeResult.Rejected);
        attempt.Evidence.Errors.Should().ContainSingle().Which.Category.Should().Be(ArcaIssueCategory.Infrastructure);
    }

    [Fact]
    public void Classify_HeaderAndDetailDisagree_IsContradictoryAndKeepsTheCae()
    {
        var attempt = Indeterminate(Response(WsfeResult.Approved, WsfeResult.Rejected, "123"));

        attempt.Reason.Should().Be(IndeterminateReason.ContradictoryResponse);
        attempt.Evidence.HeaderResult.Should().Be(WsfeResult.Approved);
        attempt.Evidence.DetailResult.Should().Be(WsfeResult.Rejected);
        attempt.Cae.Should().Be("123");
    }

    [Fact]
    public void Classify_AuthenticationErrorWithoutAnyResult_IsAuthenticationRejectedWithEvidence()
    {
        var attempt = Indeterminate(Response(withDetail: false, errors: [new ArcaFiscalIssue(600, "ValidacionDeToken: token y firma rechazados")]));

        attempt.Reason.Should().Be(IndeterminateReason.AuthenticationRejected);
        attempt.Authentication.Should().Be(new ArcaAuthenticationEvidence(ArcaAuthenticationReason.InvalidToken, "600"));
    }

    [Fact]
    public void Classify_AuthenticationErrorBesideAnApprovedHeader_IsNotAuthenticationRejected()
    {
        var attempt = Indeterminate(Response(WsfeResult.Approved, withDetail: false, errors: [new ArcaFiscalIssue(600, "ValidacionDeToken")]));

        attempt.Reason.Should().Be(IndeterminateReason.IncompleteResponse);
        attempt.Authentication.Should().BeNull();
    }

    public static TheoryData<string, WsfeAuthorizationResponse, IndeterminateReason> Indeterminates => new()
    {
        { "observed (O) is not authorized here", Response(WsfeResult.ApprovedWithObservations, WsfeResult.ApprovedWithObservations, "1", _expiry), IndeterminateReason.IncompleteResponse },
        { "approved without cae", Response(WsfeResult.Approved, WsfeResult.Approved, null, _expiry), IndeterminateReason.IncompleteResponse },
        { "approved without cae expiry", Response(WsfeResult.Approved, WsfeResult.Approved, "1", null), IndeterminateReason.ContradictoryResponse },
        { "approved with a business error", Response(WsfeResult.Approved, WsfeResult.Approved, "1", _expiry, errors: [new ArcaFiscalIssue(10000, "x")]), IndeterminateReason.ContradictoryResponse },
        { "detail approved but header rejected", Response(WsfeResult.Rejected, WsfeResult.Approved, "1", _expiry), IndeterminateReason.ContradictoryResponse },
        { "detail rejected with a cae", Response(WsfeResult.Rejected, WsfeResult.Rejected, "1"), IndeterminateReason.ContradictoryResponse },
        { "header rejected without errors", Response(WsfeResult.Rejected, withDetail: false), IndeterminateReason.IncompleteResponse },
        { "empty response", new WsfeAuthorizationResponse(null, [], [], []), IndeterminateReason.IncompleteResponse },
        { "unknown result", Response(WsfeResult.Unknown, WsfeResult.Unknown), IndeterminateReason.IncompleteResponse },
        { "approved header with cae but no detail result", Response(WsfeResult.Approved, null, "1"), IndeterminateReason.ContradictoryResponse },
    };

    [Theory]
    [MemberData(nameof(Indeterminates))]
    public void Classify_Inconclusive_IsIndeterminateWithTheOriginalReason(string _, WsfeAuthorizationResponse response, IndeterminateReason reason)
    {
        Indeterminate(response).Reason.Should().Be(reason);
    }

    [Fact]
    public void Classify_UsesOnlyTheFirstDetail()
    {
        var first = new WsfeAuthorizationDetail(null, null, null, null, null, null, WsfeResult.Rejected, null, null, []);
        var second = new WsfeAuthorizationDetail(null, null, null, null, null, null, WsfeResult.Approved, "1", _expiry, []);

        WsfeAuthorizationClassifier.Classify(new WsfeAuthorizationResponse(null, [first, second], [], [])).Should().BeOfType<WsfeClassification.Rejected>();
    }

    public static TheoryData<string, Exception, IndeterminateReason> Exceptions => new()
    {
        { "transport", new ArcaTransportException("connection lost"), IndeterminateReason.TransportError },
        { "soap fault", new ArcaSoapFaultException("boom", "Server"), IndeterminateReason.SoapFault },
        { "invalid response", new ArcaInvalidSoapResponseException("bad"), IndeterminateReason.InvalidResponse },
        { "anything else", new InvalidOperationException("x"), IndeterminateReason.UnexpectedError },
        { "authentication exception", new ArcaAuthenticationException("rejected", ArcaAuthenticationReason.InvalidToken, ArcaService.Wsfe, "FECAESolicitar", "600"), IndeterminateReason.AuthenticationRejected },
        { "soap fault that reads as authentication", new ArcaSoapFaultException("ValidacionDeToken: no autorizado"), IndeterminateReason.AuthenticationRejected },
        { "service exception with 601", new ArcaServiceException("x", "601", ArcaService.Wsfe, "FECAESolicitar", [new ArcaFiscalIssue(601, "No aparecio CUIT en lista de relaciones")]), IndeterminateReason.AuthenticationRejected },
    };

    [Theory]
    [MemberData(nameof(Exceptions))]
    public void FromException_MapsEveryFailureToAnIndeterminateReason(string _, Exception error, IndeterminateReason reason)
    {
        var attempt = WsfeAuthorizationClassifier.FromException(error);

        attempt.Reason.Should().Be(reason);
        attempt.Evidence.Errors.Should().BeEmpty();
        attempt.Evidence.Observations.Should().BeEmpty();
        (attempt.Authentication is not null).Should().Be(reason == IndeterminateReason.AuthenticationRejected);
    }

    [Fact]
    public void FromException_AuthenticationEvidenceCarriesTheStructuredReasonAndCode()
    {
        var error = new ArcaAuthenticationException("rejected", ArcaAuthenticationReason.MissingRelationship, ArcaService.Wsfe, "FECAESolicitar", "601");

        WsfeAuthorizationClassifier.FromException(error).Authentication.Should().Be(new ArcaAuthenticationEvidence(ArcaAuthenticationReason.MissingRelationship, "601"));
    }

    [Fact]
    public void ErrorMetadata_KeepsOnlySafeFields()
    {
        var transport = new ArcaTransportException("lost", statusCode: 502, contentType: "text/html", responseBodyPreview: "<Token>secret</Token>");

        var metadata = ArcaErrorMetadata.From(transport);

        metadata.Name.Should().Be(nameof(ArcaTransportException));
        metadata.Code.Should().Be("ARCA_TRANSPORT_ERROR");
        metadata.StatusCode.Should().Be(502);
        metadata.Message.Should().Be("lost");
        metadata.ToString().Should().NotContain("secret");
        ArcaErrorMetadata.From(new InvalidOperationException("<Token>abc</Token> boom")).Message.Should().Be("<Token>[REDACTED]</Token> boom");
        ArcaErrorMetadata.From(new InvalidOperationException("x")).Code.Should().BeNull();
    }
}
