using System.Xml.Linq;

namespace Facturas.Net.Internal;

/// <summary>
/// Clasifica la respuesta de <c>FEXAuthorize</c> (<c>classifyWsfexAuthorization</c> del SDK original). WSFEX responde un comprobante por request, así que
/// todo resultado es de cabecera. La lectura nunca lanza: un campo mal formado queda ausente y nunca descarta el CAE ni el eco.
/// </summary>
internal static class WsfexAuthorizationClassifier
{
    private const string Approved = "A";
    private const string Rejected = "R";
    private const string Observed = "O";
    private const string Reprocess = "Reproceso";
    private const long MaxRequestId = 999_999_999_999_999;
    private const long MaxVoucherNumber = 99_999_999;
    private const int MaxSalesPoint = 99_999;
    private const int MaxVoucherType = 999;

    // 500/501/502/505 son fallas internas de ARCA y 1000/1001 rechazan el ticket: ninguna prueba qué hizo ARCA con el request.
    private static readonly HashSet<int> _infrastructureCodes = [500, 501, 502, 505, 1000, 1001];

    /// <summary>Clasifica <c>FEXAuthorizeResult</c>, evaluando las reglas en el orden del original.</summary>
    internal static WsfexAuthorizationOutcome Classify(XElement result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var authorization = WsfexResponseMapper.Record(WsfexResponseMapper.Find(result, "FEXResultAuth"));
        var code = WsfexResponseMapper.Text(authorization, "Resultado")?.ToUpperInvariant();
        var rejected = code == Rejected;
        var errors = WsfexResponseMapper.Errors(result).Select(e => e with
        {
            Source = ArcaIssueSource.Error,
            Category = _infrastructureCodes.Contains(e.Code) ? ArcaIssueCategory.Infrastructure : ArcaIssueCategory.Business,
            ResultLevel = ArcaFiscalResultLevel.Header,
        }).ToList();
        var observations = WsfexResponseMapper.Reasons(WsfexResponseMapper.Text(authorization, "Motivos_Obs"), rejected ? ArcaIssueCategory.Business : ArcaIssueCategory.Observation);
        var echo = Echo(authorization);
        var evidence = new Evidence(
            code is null ? null : ParseResult(code),
            errors,
            observations,
            WsfexResponseMapper.Flag(WsfexResponseMapper.Text(authorization, Reprocess)),
            echo,
            WsfexResponseMapper.Text(authorization, "Cae"),
            WsfexResponseMapper.Date(WsfexResponseMapper.Text(authorization, "Fch_venc_Cae")));

        var hasCae = evidence.Cae is not null;
        if (errors.Count > 0)
        {
            if (hasCae || code == Approved)
            {
                return Inconclusive(evidence, IndeterminateReason.ContradictoryResponse);
            }

            if (ArcaAuthentication.ClassifyIssues(errors, ArcaService.Wsfex, WsfexCmpBuilder.AuthorizeOperation) is { } authentication)
            {
                return Inconclusive(evidence, IndeterminateReason.AuthenticationRejected) with
                {
                    Authentication = new ArcaAuthenticationEvidence(authentication.Reason, authentication.ProviderCode),
                };
            }

            // ARCA valida el request antes de guardarlo: un error de validación no consumió ni el número ni el id.
            return errors.Any(e => e.Category == ArcaIssueCategory.Infrastructure)
                ? Inconclusive(evidence, IndeterminateReason.IncompleteResponse)
                : new WsfexAuthorizationOutcome.Rejected(errors, observations) { Result = evidence.Result, Reprocessed = evidence.Reprocessed, Echo = echo };
        }

        if (code == Approved)
        {
            return evidence is { Cae: { } cae, CaeExpiry: { } expiry } && echo?.Number is { } number
                ? new WsfexAuthorizationOutcome.Authorized(errors, observations, cae, expiry, number) { Result = evidence.Result, Reprocessed = evidence.Reprocessed, Echo = echo }
                : Inconclusive(evidence, IndeterminateReason.IncompleteResponse);
        }

        if (rejected)
        {
            return hasCae
                ? Inconclusive(evidence, IndeterminateReason.ContradictoryResponse)
                : new WsfexAuthorizationOutcome.Rejected(errors, observations) { Result = evidence.Result, Reprocessed = evidence.Reprocessed, Echo = echo };
        }

        return Inconclusive(evidence, IndeterminateReason.IncompleteResponse);
    }

    /// <summary>
    /// Convierte una excepción del envío en un resultado indeterminado: el request puede haber llegado a ARCA, así que nunca es un rechazo.
    /// La cancelación del llamador no pasa por acá.
    /// </summary>
    internal static WsfexAuthorizationOutcome.Indeterminate FromException(Exception error)
    {
        var attempt = WsfeAuthorizationClassifier.FromException(error, ArcaService.Wsfex, WsfexCmpBuilder.AuthorizeOperation);
        return new WsfexAuthorizationOutcome.Indeterminate([], [], attempt.Reason) { Authentication = attempt.Authentication };
    }

    // Una respuesta que falló puede volver rellena con ceros: un punto de venta, tipo o número en 0 es ausente, no un eco.
    private static WsfexEcho? Echo(XElement? authorization)
    {
        if (authorization is null)
        {
            return null;
        }

        var echo = new WsfexEcho(
            WsfexResponseMapper.Parse(WsfexResponseMapper.Text(authorization, "Id"), 0, MaxRequestId),
            (int?)WsfexResponseMapper.Parse(WsfexResponseMapper.Text(authorization, "Punto_vta"), 1, MaxSalesPoint),
            (int?)WsfexResponseMapper.Parse(WsfexResponseMapper.Text(authorization, "Cbte_tipo") ?? WsfexResponseMapper.Text(authorization, "Cbte_Tipo"), 1, MaxVoucherType),
            WsfexResponseMapper.Parse(WsfexResponseMapper.Text(authorization, "Cbte_nro"), 1, MaxVoucherNumber),
            WsfexResponseMapper.Date(WsfexResponseMapper.Text(authorization, "Fch_cbte")));
        return echo == new WsfexEcho(null, null, null, null, null) ? null : echo;
    }

    private static WsfeResult ParseResult(string code) => code switch
    {
        Approved => WsfeResult.Approved,
        Rejected => WsfeResult.Rejected,
        Observed => WsfeResult.ApprovedWithObservations,
        _ => WsfeResult.Unknown,
    };

    private static WsfexAuthorizationOutcome.Indeterminate Inconclusive(Evidence evidence, IndeterminateReason reason) =>
        new(evidence.Errors, evidence.Observations, reason)
        {
            Result = evidence.Result,
            Reprocessed = evidence.Reprocessed,
            Echo = evidence.Echo,
            Cae = evidence.Cae,
            CaeExpiry = evidence.CaeExpiry,
        };

    private sealed record Evidence(
        WsfeResult? Result,
        IReadOnlyList<ArcaFiscalIssue> Errors,
        IReadOnlyList<ArcaFiscalIssue> Observations,
        bool? Reprocessed,
        WsfexEcho? Echo,
        string? Cae,
        DateOnly? CaeExpiry);
}
