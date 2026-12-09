namespace Facturas.Net.Internal;

/// <summary>Resultado de clasificar la respuesta de <c>FECAESolicitar</c> (<c>classifyWsfeAuthorization</c> del SDK original).</summary>
/// <param name="Evidence">Resultados, errores y observaciones recibidos.</param>
internal abstract record WsfeClassification(AuthorizationEvidence Evidence)
{
    /// <summary>ARCA aprobó (detalle <c>A</c>) con CAE y vencimiento.</summary>
    internal sealed record Authorized(AuthorizationEvidence Evidence, string Cae, DateOnly CaeExpiry) : WsfeClassification(Evidence);

    /// <summary>ARCA rechazó (<c>R</c>, en el detalle o en la cabecera).</summary>
    internal sealed record Rejected(AuthorizationEvidence Evidence) : WsfeClassification(Evidence);

    /// <summary>La respuesta no alcanza para concluir.</summary>
    internal sealed record Indeterminate(IndeterminateAttempt Attempt) : WsfeClassification(Attempt.Evidence);
}

/// <summary>Clasificación de la respuesta de <c>FECAESolicitar</c> en autorizada, rechazada o indeterminada, y de sus excepciones en indeterminadas.</summary>
internal static class WsfeAuthorizationClassifier
{
    private const string Operation = "FECAESolicitar";

    // Errores de FECAESolicitar que no prueban un rechazo de negocio: ARCA no pudo procesar la solicitud.
    private static readonly HashSet<int> _infrastructureCodes = [500, 501, 502, 600, 601];

    /// <summary>Clasifica la respuesta, evaluando las reglas en el orden del original.</summary>
    internal static WsfeClassification Classify(WsfeAuthorizationResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        var detail = response.Details.FirstOrDefault();
        var headerResult = response.Header?.Result;
        var detailResult = detail?.Result;
        var cae = string.IsNullOrWhiteSpace(detail?.Cae) ? null : detail.Cae.Trim();
        var caeExpiry = detail?.CaeExpiry;
        var detailRejected = detailResult == WsfeResult.Rejected;

        var errors = response.Errors.Select(e => e with
        {
            Source = ArcaIssueSource.Error,
            Category = _infrastructureCodes.Contains(e.Code) ? ArcaIssueCategory.Infrastructure : ArcaIssueCategory.Business,
            ResultLevel = ArcaFiscalResultLevel.Header,
        }).ToList();
        var observations = (detail?.Observations ?? []).Select(o => o with
        {
            Source = ArcaIssueSource.Observation,
            Category = detailRejected ? ArcaIssueCategory.Business : ArcaIssueCategory.Observation,
            ResultLevel = ArcaFiscalResultLevel.Detail,
        }).ToList();
        var level = detailResult is not null ? ArcaFiscalResultLevel.Detail : headerResult is not null ? ArcaFiscalResultLevel.Header : (ArcaFiscalResultLevel?)null;
        var evidence = new AuthorizationEvidence(headerResult, detailResult, level, errors, observations);
        var result = detailResult ?? headerResult;

        IndeterminateAttempt Inconclusive(IndeterminateReason reason) => new(reason, evidence)
        {
            Result = result,
            Cae = cae,
            CaeExpiry = caeExpiry,
        };

        if (headerResult is not null && detailResult is not null && headerResult != detailResult)
        {
            return new WsfeClassification.Indeterminate(Inconclusive(IndeterminateReason.ContradictoryResponse));
        }

        var authentication = ArcaAuthentication.ClassifyIssues(response.Errors, ArcaService.Wsfe, Operation);
        if (authentication is not null
            && detailResult is null
            && headerResult is not (WsfeResult.Approved or WsfeResult.ApprovedWithObservations)
            && cae is null)
        {
            var rejected = Inconclusive(IndeterminateReason.AuthenticationRejected) with
            {
                Authentication = new ArcaAuthenticationEvidence(authentication.Reason, authentication.ProviderCode),
            };
            return new WsfeClassification.Indeterminate(rejected);
        }

        if (errors.Any(e => e.Category == ArcaIssueCategory.Infrastructure))
        {
            return new WsfeClassification.Indeterminate(Inconclusive(IndeterminateReason.IncompleteResponse));
        }

        // El original solo autoriza con detalle A: O (observado) se concilia consultando el número.
        if (detailResult == WsfeResult.Approved && headerResult != WsfeResult.Rejected && errors.Count == 0 && cae is not null && caeExpiry is { } expiry)
        {
            return new WsfeClassification.Authorized(evidence, cae, expiry);
        }

        if (detailRejected && headerResult != WsfeResult.Approved && cae is null)
        {
            return new WsfeClassification.Rejected(evidence);
        }

        if (headerResult == WsfeResult.Rejected && detailResult is null && cae is null && errors.Count > 0
            && errors.All(e => e.Category == ArcaIssueCategory.Business))
        {
            return new WsfeClassification.Rejected(evidence);
        }

        var contradictory = result is WsfeResult.Approved or WsfeResult.Rejected && cae is not null;
        return new WsfeClassification.Indeterminate(Inconclusive(contradictory ? IndeterminateReason.ContradictoryResponse : IndeterminateReason.IncompleteResponse));
    }

    /// <summary>
    /// Convierte una excepción del envío en un resultado indeterminado: el envío puede haber llegado a ARCA, así que nunca es un rechazo.
    /// La cancelación del llamador no pasa por acá (el llamador decide si fue antes o después de despachar).
    /// </summary>
    internal static IndeterminateAttempt FromException(Exception error) => FromException(error, ArcaService.Wsfe, Operation);

    /// <summary>Igual que <see cref="FromException(Exception)"/> para el servicio y la operación indicados (WSMTXCA reutiliza los mismos motivos).</summary>
    internal static IndeterminateAttempt FromException(Exception error, ArcaService service, string operation)
    {
        ArgumentNullException.ThrowIfNull(error);
        var empty = new AuthorizationEvidence(null, null, null, [], []);
        var authentication = ArcaAuthentication.ClassifyException(error, service, operation);
        if (authentication is not null)
        {
            return new IndeterminateAttempt(IndeterminateReason.AuthenticationRejected, empty)
            {
                Authentication = new ArcaAuthenticationEvidence(authentication.Reason, authentication.ProviderCode),
            };
        }

        var reason = error switch
        {
            ArcaTransportException => IndeterminateReason.TransportError,
            ArcaSoapFaultException => IndeterminateReason.SoapFault,
            ArcaInvalidSoapResponseException => IndeterminateReason.InvalidResponse,
            _ => IndeterminateReason.UnexpectedError,
        };
        return new IndeterminateAttempt(reason, empty);
    }
}
