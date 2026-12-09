namespace Facturas.Net.Internal;

/// <summary>Resultado de clasificar la respuesta de <c>autorizarComprobante</c> (<c>classifyWsmtxcaAuthorization</c> del SDK original).</summary>
/// <param name="Evidence">Resultado, errores y observaciones recibidos.</param>
internal abstract record WsmtxcaClassification(AuthorizationEvidence Evidence)
{
    /// <summary>ARCA aprobó (<c>A</c> u <c>O</c>) con CAE y número, sin errores. El vencimiento puede faltar.</summary>
    internal sealed record Authorized(AuthorizationEvidence Evidence, string Cae, DateOnly? CaeExpiry, long VoucherNumber) : WsmtxcaClassification(Evidence);

    /// <summary>ARCA rechazó (<c>R</c>, sin CAE y con errores).</summary>
    internal sealed record Rejected(AuthorizationEvidence Evidence) : WsmtxcaClassification(Evidence);

    /// <summary>La respuesta no alcanza para concluir.</summary>
    internal sealed record Indeterminate(IndeterminateAttempt Attempt) : WsmtxcaClassification(Attempt.Evidence);
}

/// <summary>Clasificación de la respuesta de <c>autorizarComprobante</c> en autorizada, rechazada o indeterminada, y de sus excepciones en indeterminadas.</summary>
internal static class WsmtxcaAuthorizationClassifier
{
    /// <summary>Clasifica la respuesta, evaluando las reglas en el orden del original.</summary>
    internal static WsmtxcaClassification Classify(WsmtxcaAuthorizationResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        var result = response.Result;
        var cae = response.Cae;
        var number = response.VoucherNumber;
        var errors = response.Errors;
        var evidence = new AuthorizationEvidence(null, null, result is null ? null : ArcaFiscalResultLevel.Operation, errors, response.Observations)
        {
            OperationResult = result,
        };

        IndeterminateAttempt Inconclusive(IndeterminateReason reason) => new(reason, evidence)
        {
            Result = result,
            Cae = cae,
            CaeExpiry = response.CaeExpiry,
            VoucherNumber = number,
        };

        // El envío ya ocurrió: se conservan el CAE y la evidencia para conciliar.
        if (response.VoucherNumberInvalid)
        {
            return new WsmtxcaClassification.Indeterminate(Inconclusive(IndeterminateReason.InvalidResponse));
        }

        var approved = result is WsfeResult.Approved or WsfeResult.ApprovedWithObservations;
        var authentication = ArcaAuthentication.ClassifyIssues(errors, ArcaService.Wsmtxca, WsmtxcaRequestBuilder.AuthorizeOperation);
        if (authentication is not null && !approved && cae is null && number is null)
        {
            var rejected = Inconclusive(IndeterminateReason.AuthenticationRejected) with
            {
                Authentication = new ArcaAuthenticationEvidence(authentication.Reason, authentication.ProviderCode),
            };
            return new WsmtxcaClassification.Indeterminate(rejected);
        }

        if (approved && cae is not null && number is { } voucherNumber && errors.Count == 0)
        {
            return new WsmtxcaClassification.Authorized(evidence, cae, response.CaeExpiry, voucherNumber);
        }

        if (result == WsfeResult.Rejected && cae is null && errors.Count > 0)
        {
            return new WsmtxcaClassification.Rejected(evidence);
        }

        var contradictory = (result == WsfeResult.Rejected && cae is not null) || (approved && errors.Count > 0);
        return new WsmtxcaClassification.Indeterminate(Inconclusive(contradictory ? IndeterminateReason.ContradictoryResponse : IndeterminateReason.IncompleteResponse));
    }

    /// <summary>Convierte una excepción del envío en un resultado indeterminado, con los mismos motivos que WSFE.</summary>
    internal static IndeterminateAttempt FromException(Exception error) =>
        WsfeAuthorizationClassifier.FromException(error, ArcaService.Wsmtxca, WsmtxcaRequestBuilder.AuthorizeOperation);
}
