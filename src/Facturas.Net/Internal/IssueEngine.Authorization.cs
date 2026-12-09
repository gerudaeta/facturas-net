namespace Facturas.Net.Internal;

// Envío de FECAESolicitar y reconciliación por FECompConsultar. RecoverAsync y la barrera de secuencia reutilizan ConsultReservationAsync y RecoverInvoiceAsync.
internal sealed partial class IssueEngine
{
    // Código de WSFE: el número no es el siguiente al último autorizado, o ya está usado.
    private const int NumberAlreadyUsedCode = 10016;

    private const string StrangerReason = "This key never wrote the number it reserved, and another voucher occupies it";
    private const string UnrecordedConflictSuffix = ". Configure a store and pass idempotencyKey for retries.";
    private const string MissingAuthorizationReason = "Cannot verify the authorization (cae, caeExpiry)";

    /// <summary>
    /// Envía el comprobante con el número dado y clasifica lo que ARCA responde (<c>runAuthorization</c>). Es la única llamada de autorización de todos los
    /// caminos; la única excepción es el reenvío tras un ticket rechazado, que nunca sigue a una escritura incierta.
    /// </summary>
    internal async Task<IssueResult> RunAuthorizationAsync(DerivedInvoice prepared, IssueOptions options, long number, Submission submission, CancellationToken cancellationToken)
    {
        var context = ContextOf(prepared, options, number);
        if (submission.LookupFirst)
        {
            // Un envío anterior de esta clave pudo aterrizar: se consulta antes de escribir. Solo un número vacío permite reescribir.
            var attempt = ReplayEvidence();
            WsfeVoucherInfo? found;
            try
            {
                found = await QueryAsync(context, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                return LookupFailed(context, attempt, ex, cancellationToken);
            }

            if (found is not null)
            {
                return await RecoverInvoiceAsync(context, attempt, found, strangerAtNumber: false, cancellationToken).ConfigureAwait(false);
            }
        }

        var classification = await AuthorizeAsync(context, options.ForceRefresh, cancellationToken).ConfigureAwait(false);
        if (classification is WsfeClassification.Indeterminate { Attempt.Reason: IndeterminateReason.AuthenticationRejected } && !options.ForceRefresh)
        {
            // El proveedor solo clasifica un ticket rechazado cuando no devolvió CAE, resultado ni número: la escritura no llegó a la lógica fiscal.
            classification = await AuthorizeAsync(context, forceRefresh: true, cancellationToken).ConfigureAwait(false);
        }

        return classification switch
        {
            WsfeClassification.Authorized authorized => new IssueResult.Authorized(context.Issued(authorized.Cae, authorized.CaeExpiry))
            {
                Authorization = authorized.Evidence,
                Request = context.Request,
            },
            WsfeClassification.Rejected rejected => await ResolveRejectionAsync(context, rejected.Evidence, submission.StrangerAtNumber, cancellationToken).ConfigureAwait(false),
            WsfeClassification.Indeterminate indeterminate => await RecoverInvoiceAsync(context, indeterminate.Attempt, null, strangerAtNumber: false, cancellationToken).ConfigureAwait(false),
            _ => throw new ArcaInvariantException("Unknown WSFE classification."),
        };
    }

    // Cualquier falla del envío (login, transporte, fault, respuesta ilegible, cancelación) es una escritura incierta, nunca un error.
    private async Task<WsfeClassification> AuthorizeAsync(IssueContext context, bool forceRefresh, CancellationToken cancellationToken)
    {
        try
        {
            var response = await wsfe.RequestAuthorizationAsync(context.Voucher, Represented(context.Options.RepresentedTaxId), forceRefresh, cancellationToken).ConfigureAwait(false);
            return WsfeAuthorizationClassifier.Classify(response);
        }
        catch (Exception ex)
        {
            return new WsfeClassification.Indeterminate(WsfeAuthorizationClassifier.FromException(ex));
        }
    }

    private Task<WsfeVoucherInfo?> QueryAsync(IssueContext context, CancellationToken cancellationToken)
    {
        Task<WsfeVoucherInfo?> Read() => wsfe.QueryVoucherAsync(
            context.Attempted.SalesPoint,
            (int)context.Attempted.VoucherType,
            context.Attempted.Number,
            Represented(context.Options.RepresentedTaxId),
            context.Options.ForceRefresh,
            cancellationToken);

        return context.Lookups is { } cache ? cache.GetAsync(context.Attempted, Read) : Read();
    }

    private static IssueResult.Indeterminate LookupFailed(IssueContext context, IndeterminateAttempt attempt, Exception error, CancellationToken cancellationToken) =>
        new(context.Attempted, attempt, cancellationToken.IsCancellationRequested ? new IndeterminateLookup.Aborted() : new IndeterminateLookup.Failed(ArcaErrorMetadata.From(error)))
        {
            Request = context.Request,
        };

    /// <summary>
    /// Un rechazo con clave consulta el número una vez (<c>resolveRejection</c>): si ARCA lo rechazó por número usado, lo que haya ahí puede ser el envío
    /// anterior de esta clave (autorizado) o un ajeno (conflicto). Sin clave nunca consulta.
    /// </summary>
    private async Task<IssueResult> ResolveRejectionAsync(IssueContext context, AuthorizationEvidence evidence, bool strangerAtNumber, CancellationToken cancellationToken)
    {
        if (context.Options.IdempotencyKey is not null && evidence.Issues.Any(i => i.Code == NumberAlreadyUsedCode))
        {
            var attempt = new IndeterminateAttempt(IndeterminateReason.ContradictoryResponse, evidence) { Result = WsfeResult.Rejected };
            var recovered = await RecoverInvoiceAsync(context, attempt, null, strangerAtNumber, cancellationToken).ConfigureAwait(false);
            if (recovered is IssueResult.Authorized or IssueResult.Conflict
                || (!strangerAtNumber && recovered is IssueResult.Indeterminate { Lookup: IndeterminateLookup.Failed or IndeterminateLookup.Aborted }))
            {
                return recovered;
            }
        }

        return new IssueResult.Rejected(context.Attempted, evidence.Issues, evidence) { Request = context.Request };
    }

    /// <summary>
    /// Reconcilia un intento incierto consultando el número (<c>recoverInvoice</c>): es el único camino que convierte una incertidumbre en autorizado o
    /// conflicto. No escribe en ARCA. Si <paramref name="supplied"/> no es <see langword="null"/>, usa esa consulta en lugar de hacer otra.
    /// </summary>
    internal async Task<IssueResult> RecoverInvoiceAsync(IssueContext context, IndeterminateAttempt attempt, WsfeVoucherInfo? supplied, bool strangerAtNumber, CancellationToken cancellationToken)
    {
        if (supplied is null && cancellationToken.IsCancellationRequested)
        {
            // La escritura pudo aterrizar: la reserva queda y RecoverAsync la resuelve. No se consulta con un token cancelado.
            return new IssueResult.Indeterminate(context.Attempted, attempt, new IndeterminateLookup.Aborted()) { Request = context.Request };
        }

        var found = supplied;
        if (found is null)
        {
            try
            {
                found = await QueryAsync(context, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                return LookupFailed(context, attempt, ex, cancellationToken);
            }
        }

        if (found is null)
        {
            return new IssueResult.Indeterminate(context.Attempted, attempt, new IndeterminateLookup.NotFound()) { Request = context.Request };
        }

        if (strangerAtNumber)
        {
            return new IssueResult.Conflict(context.Attempted, WsfeIdentity.ToSummary(found), StrangerReason) { Attempt = attempt, Request = context.Request };
        }

        var match = WsfeIdentity.Match(context.Voucher, context.Attempted.Number, found);
        switch (match.Verdict)
        {
            case IdentityVerdict.Conflict:
                return new IssueResult.Conflict(context.Attempted, WsfeIdentity.ToSummary(found), match.Reason + UnrecordedConflictSuffix) { Attempt = attempt, Request = context.Request };
            case IdentityVerdict.Match when found.Cae is { Length: > 0 } cae && found.CaeExpiry is { } expiry:
                var summary = WsfeIdentity.ToSummary(found);
                return new IssueResult.Authorized(context.Issued(cae, expiry))
                {
                    Recovery = new RecoveredAuthorization(attempt, summary),
                    Request = context.Request,
                };
            default:
                return new IssueResult.Indeterminate(context.Attempted, attempt, new IndeterminateLookup.Incomplete(match.Reason ?? MissingAuthorizationReason)) { Request = context.Request };
        }
    }

    /// <summary>
    /// Consulta una reserva sin escribir jamás en ARCA (<c>consultReservation</c>): es el camino de solo lectura de <c>RecoverAsync</c> y el que usa la
    /// barrera de secuencia para un claim cuya suerte nadie registró.
    /// </summary>
    internal Task<IssueResult> ConsultReservationAsync(
        AttemptRecord record,
        IssueOptions options,
        bool strangerAtNumber,
        CancellationToken cancellationToken,
        LookupCache? lookups = null)
    {
        var stored = options with { RepresentedTaxId = record.RepresentedTaxId };
        var context = ContextOf(PreparedFromRecord(record), stored, record.Number, lookups);
        return RecoverInvoiceAsync(context, ReplayEvidence(), null, strangerAtNumber, cancellationToken);
    }

    // La respuesta para una reserva que esta llamada no debe escribir: otro claim retiene su numeración o su número fue a otra clave.
    internal static IssueResult.Indeterminate Withheld(AttemptRecord reservation, IndeterminateLookup lookup, IssueOptions options, long? number = null) =>
        new(
            new VoucherCoordinates(reservation.SalesPoint, (VoucherType)reservation.VoucherType, number ?? reservation.Number),
            ReplayEvidence(),
            lookup)
        {
            Request = options.IncludeRequest ? reservation.Sent : null,
        };
}
