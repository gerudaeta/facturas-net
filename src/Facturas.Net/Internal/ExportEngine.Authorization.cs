using Microsoft.Extensions.Logging;

namespace Facturas.Net.Internal;

// Número e id de request, reserva, replay, envío de FEXAuthorize y reconciliación por FEXGetCMP.
internal sealed partial class ExportEngine
{
    // Un envío nuevo: lee el número y el id bajo el lock del emisor y, con clave, reserva el par antes de enviar.
    private async Task<ExportIssueResult> FreshAsync(ExportPrepared prepared, IssueOptions options, string issuer, KeyedExport? call, CancellationToken cancellationToken)
    {
        var voucher = prepared.Voucher;
        var number = await NextNumberAsync(voucher, options, cancellationToken).ConfigureAwait(false);
        var requestId = await NextRequestIdAsync(issuer, options, cancellationToken).ConfigureAwait(false);
        if (call is null)
        {
            return await SubmitAsync(new Claim(voucher, prepared.Amounts, number, requestId, Fresh: true, options, issuer, null, null), cancellationToken).ConfigureAwait(false);
        }

        var record = new ExportAttemptRecord
        {
            V = StoreRecords.ExportVersion,
            Operation = call.Operation,
            Service = StoreRecords.ExportService,
            RepresentedTaxId = options.RepresentedTaxId,
            SalesPoint = voucher.SalesPoint,
            VoucherType = voucher.VoucherType,
            Number = number,
            RequestId = requestId,
            InputHash = call.InputHash,
            Sent = voucher,
            CreatedAt = time.GetUtcNow(),
        };
        var keyStore = store!;
        if (!await StoreCall.RunAsync(() => keyStore.AddAsync(call.AttemptKey, StoreRecords.Serialize(record), cancellationToken)).ConfigureAwait(false))
        {
            var winner = await ReadAsync(keyStore, call.AttemptKey, cancellationToken).ConfigureAwait(false) ?? throw new ArcaConfigurationException(ReservationDisappeared);
            return await ReplayAsync(call, winner, options, cancellationToken).ConfigureAwait(false);
        }

        LogReserved(logger, voucher.SalesPoint, voucher.VoucherType, number, requestId);
        return await SubmitAsync(new Claim(voucher, prepared.Amounts, number, requestId, Fresh: true, options, issuer, call, record), cancellationToken).ConfigureAwait(false);
    }

    // Reenvía lo guardado con su mismo id y número: nunca deriva ni valida la ventana de fechas.
    private Task<ExportIssueResult> ReplayAsync(KeyedExport call, string json, IssueOptions options, CancellationToken cancellationToken)
    {
        var record = StoreRecords.ReadExportAttempt(json, DomesticRecordMessage);
        if (record.Operation != call.Operation || record.InputHash != call.InputHash || record.RepresentedTaxId != options.RepresentedTaxId)
        {
            throw new ArcaValidationException(ArcaValidationCodes.IdempotencyMismatch, MismatchMessage, IdempotencyKeyField);
        }

        var claim = new Claim(record.Sent, new IssueAmounts(record.Sent.TotalAmount, record.Sent.TotalAmount, 0), record.Number, record.RequestId, Fresh: false, options, options.RepresentedTaxId ?? taxId, call, record);
        return SubmitAsync(claim, cancellationToken);
    }

    private async Task<long> NextNumberAsync(WsfexVoucher voucher, IssueOptions options, CancellationToken cancellationToken)
    {
        var last = await wsfex.GetLastVoucherNumberAsync(voucher.SalesPoint, voucher.VoucherType, IssueEngine.Represented(options.RepresentedTaxId), options.ForceRefresh, cancellationToken).ConfigureAwait(false);
        var next = last + 1;
        if (next is < 1 or > MaxVoucherNumber)
        {
            throw new ArcaServiceException("ARCA returned an invalid next voucher number.", null, ArcaService.Wsfex, WsfexRequestBuilder.LastVoucherOperation, []);
        }

        return next;
    }

    // El siguiente id es el mayor entre el último que ARCA vio y el último que este emisor reservó, más uno: un envío que ARCA aún no vio nunca cede su id.
    // El marcador se persiste antes de la reserva; uno ilegible se conserva y detiene la emisión.
    private async Task<long> NextRequestIdAsync(string issuer, IssueOptions options, CancellationToken cancellationToken)
    {
        var last = await wsfex.GetLastRequestIdAsync(IssueEngine.Represented(options.RepresentedTaxId), options.ForceRefresh, cancellationToken).ConfigureAwait(false);
        var markerStore = store ?? _local;
        var markerKey = StoreKeys.WsfexRequestId(environment, issuer);
        var marker = StoreRecords.ReadRequestIdMarker(await ReadAsync(markerStore, markerKey, cancellationToken).ConfigureAwait(false));
        var id = Math.Max(last, marker) + 1;
        if (id > StoreRecords.MaxRequestId)
        {
            throw new ArcaConfigurationException(IdsExhausted);
        }

        await StoreCall.RunAsync(() => markerStore.SetAsync(markerKey, StoreRecords.SerializeMarker(id), cancellationToken)).ConfigureAwait(false);
        return id;
    }

    // Un único reintento con otro id si ARCA contesta el comprobante de otro request; una segunda colisión es un error de configuración.
    private async Task<ExportIssueResult> SubmitAsync(Claim claim, CancellationToken cancellationToken)
    {
        var result = await AttemptOnceAsync(claim, claim.RequestId, claim.Fresh, cancellationToken).ConfigureAwait(false);
        if (result is null)
        {
            LogCollision(logger, claim.Voucher.SalesPoint, claim.Voucher.VoucherType, claim.Number);
            var id = await NextRequestIdAsync(claim.Issuer, claim.Options, cancellationToken).ConfigureAwait(false);
            if (claim.Call is { } call && claim.Record is { } record)
            {
                await StoreCall.RunAsync(() => store!.SetAsync(call.AttemptKey, StoreRecords.Serialize(record with { RequestId = id }), cancellationToken)).ConfigureAwait(false);
            }

            result = await AttemptOnceAsync(claim, id, mayCollide: true, cancellationToken).ConfigureAwait(false) ?? throw new ArcaConfigurationException(ReusedIdTwice);
            return With(claim, id, result);
        }

        return With(claim, claim.RequestId, result);
    }

    private static ExportIssueResult With(Claim claim, long requestId, ExportIssueResult result) =>
        claim.Options.IncludeRequest ? result with { Request = new ExportSentRequest(requestId, claim.Number, claim.Voucher) } : result;

    // Envía una vez y clasifica; null significa que el id ya estaba usado por otro comprobante.
    private async Task<ExportIssueResult?> AttemptOnceAsync(Claim claim, long id, bool mayCollide, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var outcome = await SendAsync(claim, id, claim.Options.ForceRefresh, cancellationToken).ConfigureAwait(false);
        if (outcome is WsfexAuthorizationOutcome.Indeterminate { Reason: IndeterminateReason.AuthenticationRejected } && !claim.Options.ForceRefresh)
        {
            // El ticket se rechazó antes de la lógica fiscal: un reenvío con ticket nuevo nunca sigue a una escritura incierta.
            outcome = await SendAsync(claim, id, forceRefresh: true, cancellationToken).ConfigureAwait(false);
        }

        if (Answered(claim, id, outcome) is { } answered)
        {
            return answered;
        }

        var (found, failure) = await ConsultAsync(claim, cancellationToken).ConfigureAwait(false);
        if (failure is not null)
        {
            return new ExportIssueResult.Indeterminate(claim.Coordinates, outcome, failure);
        }

        if (mayCollide && outcome is WsfexAuthorizationOutcome.Authorized { Reprocessed: true } && found is null)
        {
            return null;
        }

        return Settled(claim, id, outcome, found);
    }

    // Cualquier falla del envío (login, transporte, fault, respuesta ilegible, cancelación) es una escritura incierta, nunca un error.
    private async Task<WsfexAuthorizationOutcome> SendAsync(Claim claim, long id, bool forceRefresh, CancellationToken cancellationToken)
    {
        try
        {
            return await wsfex.AuthorizeAsync(claim.Voucher, id, claim.Number, IssueEngine.Represented(claim.Options.RepresentedTaxId), forceRefresh, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            return WsfexAuthorizationClassifier.FromException(ex);
        }
    }

    // Una autorización directa solo se confía si no es un reproceso y su eco coincide con lo enviado; un rechazo, salvo el de numeración fuera de secuencia.
    private static ExportIssueResult? Answered(Claim claim, long id, WsfexAuthorizationOutcome outcome)
    {
        switch (outcome)
        {
            case WsfexAuthorizationOutcome.Authorized authorized when authorized.Reprocessed != true && authorized.VoucherNumber == claim.Number && EchoMatches(claim, id, authorized.Echo):
                return new ExportIssueResult.Authorized(Issued(claim, id, authorized.Cae, authorized.CaeExpiry, authorized.Echo?.Date, null)) { Authorization = authorized };
            case WsfexAuthorizationOutcome.Rejected rejected when !rejected.Errors.Any(error => error.Code == NumberOutOfSequenceCode):
                return new ExportIssueResult.Rejected(claim.Coordinates, [.. rejected.Errors, .. rejected.Observations], rejected);
            default:
                return null;
        }
    }

    private static bool EchoMatches(Claim claim, long id, WsfexEcho? echo) =>
        echo is null
        || ((echo.Id is null || echo.Id == id)
            && (echo.SalesPoint is null || echo.SalesPoint == claim.Voucher.SalesPoint)
            && (echo.VoucherType is null || echo.VoucherType == claim.Voucher.VoucherType)
            && (echo.Number is null || echo.Number == claim.Number)
            && (echo.Date is null || echo.Date == claim.Voucher.VoucherDate));

    // Lee el número enviado; una consulta que falla o una llamada cancelada deja el resultado indeterminado.
    private async Task<(WsfexVoucherInfo? Found, IndeterminateLookup? Failure)> ConsultAsync(Claim claim, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return (null, new IndeterminateLookup.Aborted());
        }

        try
        {
            var found = await wsfex.LookupVoucherAsync(claim.Voucher.SalesPoint, claim.Voucher.VoucherType, claim.Number, IssueEngine.Represented(claim.Options.RepresentedTaxId), claim.Options.ForceRefresh, cancellationToken).ConfigureAwait(false);
            return (found, null);
        }
        catch (Exception ex)
        {
            return (null, cancellationToken.IsCancellationRequested ? new IndeterminateLookup.Aborted() : new IndeterminateLookup.Failed(ArcaErrorMetadata.From(ex)));
        }
    }

    // El comprobante hallado es el enviado solo si trae el mismo id, la misma identidad fiscal y un resultado aprobado con CAE y vencimiento.
    private static ExportIssueResult Settled(Claim claim, long id, WsfexAuthorizationOutcome outcome, WsfexVoucherInfo? found)
    {
        if (found is null)
        {
            return outcome is WsfexAuthorizationOutcome.Rejected rejected
                ? new ExportIssueResult.Rejected(claim.Coordinates, [.. rejected.Errors, .. rejected.Observations], rejected)
                : new ExportIssueResult.Indeterminate(claim.Coordinates, outcome, new IndeterminateLookup.NotFound());
        }

        if (found.Id != id || !ExportIdentity.Same(claim.Voucher, found))
        {
            return new ExportIssueResult.Conflict(claim.Coordinates, outcome, ExportSummaries.From(found), found.Id == id ? DifferentFieldsReason : NumberHeldReason);
        }

        var direct = outcome as WsfexAuthorizationOutcome.Authorized;
        var cae = found.Cae ?? direct?.Cae;
        var expiry = found.CaeExpiry ?? direct?.CaeExpiry;
        if (found.Result != ApprovedResult || cae is null || expiry is null)
        {
            return new ExportIssueResult.Indeterminate(claim.Coordinates, outcome, new IndeterminateLookup.Incomplete(NoApprovedResult));
        }

        var issued = Issued(claim, id, cae, expiry.Value, direct?.Echo?.Date, found.VoucherDate);
        return direct is not null
            ? new ExportIssueResult.Authorized(issued) { Authorization = direct }
            : new ExportIssueResult.Authorized(issued) { Recovery = new ExportRecoveredAuthorization(outcome, ExportSummaries.From(found)) };
    }

    // La fecha es la enviada; si lo guardado no la trae, la que ARCA devolvió (eco o comprobante hallado): una autorización nunca se pierde por eso.
    private static ExportIssuedVoucher Issued(Claim claim, long id, string cae, DateOnly caeExpiry, DateOnly? echoedDate, DateOnly? foundDate) =>
        new ExportIssuedVoucher(
            claim.Coordinates,
            id,
            claim.Voucher.VoucherDate ?? echoedDate ?? foundDate ?? throw new ArcaInvariantException("A sent export voucher has no date."),
            ExportPreviews.Header(claim.Voucher),
            cae,
            caeExpiry,
            claim.Amounts).WithQr(claim.Issuer, claim.Voucher);

    // Consulta el número reservado sin enviar: el intento es vacío, así que nunca produce un rechazo.
    private async Task<ExportIssueResult> ConsultReservationAsync(ExportAttemptRecord record, RecoverOptions options, CancellationToken cancellationToken)
    {
        var issuer = record.RepresentedTaxId ?? taxId;
        var claim = new Claim(
            record.Sent,
            new IssueAmounts(record.Sent.TotalAmount, record.Sent.TotalAmount, 0),
            record.Number,
            record.RequestId,
            Fresh: false,
            new IssueOptions { RepresentedTaxId = record.RepresentedTaxId, ForceRefresh = options.ForceRefresh, IncludeRequest = options.IncludeRequest },
            issuer,
            null,
            record);
        var attempt = new WsfexAuthorizationOutcome.Indeterminate([], [], IndeterminateReason.IncompleteResponse);
        var (found, failure) = await ConsultAsync(claim, cancellationToken).ConfigureAwait(false);
        var result = failure is not null
            ? new ExportIssueResult.Indeterminate(claim.Coordinates, attempt, failure)
            : Settled(claim, record.RequestId, attempt, found);
        return With(claim, record.RequestId, result);
    }
}
