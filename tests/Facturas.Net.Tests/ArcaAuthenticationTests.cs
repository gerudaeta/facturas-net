using AwesomeAssertions;
using Facturas.Net.Internal;

namespace Facturas.Net.Tests;

public class ArcaAuthenticationTests
{
    [Theory]
    [InlineData(ArcaService.Wsfe, "600", "unrelated provider text", ArcaAuthenticationReason.InvalidToken)]
    [InlineData(ArcaService.Wsfe, " 601 ", "unrelated provider text", ArcaAuthenticationReason.MissingRelationship)]
    [InlineData(ArcaService.Wsmtxca, null, "ValidacionDeToken: firma inválida", ArcaAuthenticationReason.InvalidToken)]
    [InlineData(ArcaService.Wsmtxca, null, "Token vencido Fecha y Hora de Vencimiento", ArcaAuthenticationReason.InvalidToken)]
    [InlineData(ArcaService.Wsfe, null, "No se corresponden token y firma", ArcaAuthenticationReason.InvalidToken)]
    [InlineData(ArcaService.Wsmtxca, null, "Computador no autorizado a acceder a los servicios de AFIP", ArcaAuthenticationReason.UnauthorizedComputer)]
    [InlineData(ArcaService.Wsmtxca, null, "No autorizado a acceder al servicio", ArcaAuthenticationReason.AuthenticationRejected)]
    [InlineData(ArcaService.Wsmtxca, null, "No apareció CUIT en lista de relaciones", ArcaAuthenticationReason.MissingRelationship)]
    [InlineData(ArcaService.Wsmtxca, null, "No aparecio CUIT en lista de relaciones", ArcaAuthenticationReason.MissingRelationship)]
    [InlineData(ArcaService.Wsmtxca, null, "CUIT   representada\tno incluida en TOKEN", ArcaAuthenticationReason.MissingRelationship)]
    public void ClassifyCandidate_RecognizesCodesAndNormalizedPhrases(ArcaService service, string? code, string message, ArcaAuthenticationReason reason)
    {
        var error = ArcaAuthentication.ClassifyCandidate(service, "operation", code, message, cause: null);

        error.Should().NotBeNull();
        error!.Reason.Should().Be(reason);
        error.Code.Should().Be("ARCA_AUTHENTICATION_ERROR");
        error.Service.Should().Be(service);
        error.Operation.Should().Be("operation");
        error.Message.Should().NotContain(message);
    }

    [Theory]
    [InlineData("ValidacionDeTokens: plural near miss")]
    [InlineData("El computador fue autorizado previamente")]
    [InlineData("No autorizado a emitir comprobantes")]
    [InlineData("El token budget no alcanzó")]
    [InlineData("No apareció CUIT en una lista de relaciones comerciales")]
    public void ClassifyCandidate_IgnoresNearMisses(string message) =>
        ArcaAuthentication.ClassifyCandidate(ArcaService.Wsmtxca, "operation", null, message, cause: null).Should().BeNull();

    [Fact]
    public void ClassifyCandidate_StructuredCodesApplyOnlyToWsfe() =>
        ArcaAuthentication.ClassifyCandidate(ArcaService.Wsmtxca, "operation", "600", "unrelated", cause: null).Should().BeNull();

    [Fact]
    public void ClassifyException_UsesFaultsAndIssuesButNotArbitraryErrorsOrCauses()
    {
        var fault = new ArcaSoapFaultException("ValidacionDeToken", "soap:Server");
        ArcaAuthentication.ClassifyException(fault, ArcaService.Wsfe, "FEDummy")!.Reason.Should().Be(ArcaAuthenticationReason.InvalidToken);

        var service = new ArcaServiceException(
            "(700) other",
            "700",
            ArcaService.Wsfe,
            "FEParamGetTiposCbte",
            [new ArcaFiscalIssue(700, "other"), new ArcaFiscalIssue(601, "x")]);
        var fromIssues = ArcaAuthentication.ClassifyException(service, ArcaService.Wsfe, "FEParamGetTiposCbte")!;
        fromIssues.Reason.Should().Be(ArcaAuthenticationReason.MissingRelationship);
        fromIssues.ProviderCode.Should().Be("601");
        fromIssues.InnerException.Should().BeSameAs(service);

        var wrapper = new InvalidOperationException("generic wrapper", new InvalidOperationException("ValidacionDeToken"));
        ArcaAuthentication.ClassifyException(wrapper, ArcaService.Wsfe, "FEDummy").Should().BeNull();
        ArcaAuthentication.ClassifyException(new ArcaTransportException("ValidacionDeToken"), ArcaService.Wsfe, "FEDummy").Should().BeNull();
    }

    [Fact]
    public void Exception_RedactsAndBoundsItsMetadata()
    {
        var error = new ArcaAuthenticationException(
            "<Token>token-value</Token>" + new string('x', 5000),
            ArcaAuthenticationReason.AuthenticationRejected,
            ArcaService.Wsfe,
            "FECAESolicitar",
            "<Sign>sign-value</Sign>" + new string('y', 1000));

        error.Message.Should().HaveLength(4096).And.NotContain("token-value");
        error.ProviderCode.Should().HaveLength(512).And.NotContain("sign-value");
    }

    [Fact]
    public async Task ExecuteWithRecovery_RetriesOnceWithForceRefresh()
    {
        var attempts = new List<bool>();

        var result = await ArcaAuthentication.ExecuteWithRecoveryAsync(ArcaService.Wsfe, "op", forceRefresh: false, force =>
        {
            attempts.Add(force);
            return attempts.Count == 1
                ? throw new ArcaServiceException("(600) x", "600", ArcaService.Wsfe, "op", [new ArcaFiscalIssue(600, "x")])
                : Task.FromResult("ok");
        });

        result.Should().Be("ok");
        attempts.Should().Equal(false, true);
    }

    [Fact]
    public async Task ExecuteWithRecovery_DoesNotRetryWhenCallerAlreadyForcedOrErrorIsNotAuthentication()
    {
        var forcedAttempts = 0;
        var forced = () => ArcaAuthentication.ExecuteWithRecoveryAsync<string>(ArcaService.Wsfe, "op", forceRefresh: true, _ =>
        {
            forcedAttempts++;
            throw new ArcaServiceException("(600) x", "600", ArcaService.Wsfe, "op", [new ArcaFiscalIssue(600, "x")]);
        });
        await forced.Should().ThrowAsync<ArcaAuthenticationException>();
        forcedAttempts.Should().Be(1);

        var businessAttempts = 0;
        var business = () => ArcaAuthentication.ExecuteWithRecoveryAsync<string>(ArcaService.Wsfe, "op", forceRefresh: false, _ =>
        {
            businessAttempts++;
            throw new ArcaServiceException("(700) x", "700", ArcaService.Wsfe, "op", [new ArcaFiscalIssue(700, "x")]);
        });
        (await business.Should().ThrowAsync<ArcaServiceException>()).Which.ServiceCode.Should().Be("700");
        businessAttempts.Should().Be(1);
    }

    [Fact]
    public async Task ExecuteWithRecovery_SecondFailureIsThrown()
    {
        var attempts = 0;
        var act = () => ArcaAuthentication.ExecuteWithRecoveryAsync<string>(ArcaService.Wsfe, "op", forceRefresh: false, _ =>
        {
            attempts++;
            throw new ArcaServiceException("(601) x", "601", ArcaService.Wsfe, "op", [new ArcaFiscalIssue(601, "x")]);
        });

        await act.Should().ThrowAsync<ArcaAuthenticationException>();
        attempts.Should().Be(2);
    }
}
