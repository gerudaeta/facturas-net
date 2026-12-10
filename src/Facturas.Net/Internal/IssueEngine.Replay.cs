using Microsoft.Extensions.Logging;

namespace Facturas.Net.Internal;

// Reserva (claim), replay de una clave existente, reenvío y persistencia de lo resuelto (settle).
internal sealed partial class IssueEngine
{
    private const string MismatchMessage = "The idempotency key was already used with different input or operation.";
    private const string RecordedConflictReason = "This key already recorded another voucher at the reserved number. Reconcile before issuing under a new key.";

    // Reserva el número bajo el lock de la secuencia y envía. El marcador se escribe ANTES que la reserva: una reserva que la barrera no ve es un
    // número que el próximo claim tomaría; un marcador sin reserva es inofensivo.
    private async Task<IssueResult> ClaimAsync(IIdempotencyStore keyStore, KeyedCall call, DerivedInvoice prepared, long? reserved, CancellationToken cancellationToken)
    {
        var options = call.Options;
        var number = options.Number ?? reserved ?? await NextNumberAsync(prepared, options, cancellationToken).ConfigureAwait(false);
        var sent = prepared.Voucher with { VoucherNumber = number };
        var now = time.GetUtcNow();
        var wsmtxca = prepared.Service == IssuanceService.Wsmtxca;
        var record = new AttemptRecord
        {
            // Un registro de WSMTXCA es v2: una versión que lo leyera como v1 lo reenviaría por WSFE.
            V = wsmtxca ? StoreRecords.WsmtxcaVersion : StoreRecords.CurrentVersion,
            Service = wsmtxca ? prepared.Service : null,
            Lines = wsmtxca ? prepared.Lines : null,
            Operation = call.Operation,
            RepresentedTaxId = options.RepresentedTaxId,
            SalesPoint = sent.SalesPoint,
            VoucherType = sent.VoucherType,
            Number = number,
            InputHash = call.InputHash!,
            Sent = sent,
            CreatedAt = now,
        };
        var claimed = new SequenceRecord { V = StoreRecords.CurrentVersion, Key = call.Key, IssuerTaxId = taxId, Number = number, ClaimedAt = now };
        var marker = MarkerKey(record);
        await StoreCall.RunAsync(() => keyStore.SetAsync(marker, StoreRecords.Serialize(claimed), cancellationToken)).ConfigureAwait(false);
        if (await StoreCall.RunAsync(() => keyStore.AddAsync(call.AttemptKey, StoreRecords.Serialize(record), cancellationToken)).ConfigureAwait(false))
        {
            LogReserved(logger, sent.SalesPoint, sent.VoucherType, number);
            var outcome = await RunAuthorizationAsync(prepared, options, number, new Submission(StrangerAtNumber: true), cancellationToken).ConfigureAwait(false);
            return await SettleAsync(keyStore, call, record, outcome, claimed, everyRejected: true).ConfigureAwait(false);
        }

        var winner = await StoreCall.RunAsync(() => keyStore.GetAsync(call.AttemptKey, cancellationToken)).ConfigureAwait(false)
            ?? throw new ArcaConfigurationException(ReservationDisappeared);

        // Ya estamos dentro del lock de la secuencia: el replay del ganador no lo vuelve a tomar.
        return await ReplayAsync(keyStore, call, winner, locked: true, cancellationToken).ConfigureAwait(false);
    }

    private string MarkerKey(AttemptRecord record) =>
        StoreKeys.Sequence(environment, OwnerOf(record.RepresentedTaxId), record.SalesPoint, record.VoucherType);

    /// <summary>
    /// Responde una clave que ya tiene reserva. Otro input u operación es un error de input, no un conflicto fiscal.
    /// </summary>
    internal Task<IssueResult> ReplayAsync(IIdempotencyStore keyStore, KeyedCall call, string json, bool locked, CancellationToken cancellationToken)
    {
        var stored = StoreRecords.ReadAttempt(json);
        if ((stored.Service ?? IssuanceService.Wsfe) != call.Options.Service || stored.Operation != call.Operation || stored.InputHash != call.InputHash || stored.RepresentedTaxId != call.Options.RepresentedTaxId)
        {
            throw new ArcaValidationException(ArcaValidationCodes.IdempotencyMismatch, MismatchMessage, IdempotencyKeyField);
        }

        return ConsultKeyAsync(keyStore, call, stored, locked, (current, token) => ResendAsync(keyStore, call, current, token), cancellationToken);
    }

    /// <summary>
    /// Responde una reserva guardada bajo el lock de su secuencia (<c>consultKey</c>): un reenvío puede reescribir el número reservado y una barrera
    /// puede desplazarla. La reserva leída antes del lock se lee de nuevo adentro. Un resultado ya registrado responde primero; si no, <paramref name="unrecorded"/>.
    /// </summary>
    internal async Task<IssueResult> ConsultKeyAsync(
        IIdempotencyStore keyStore,
        KeyedCall call,
        AttemptRecord stored,
        bool locked,
        Func<AttemptRecord, CancellationToken, Task<IssueResult>> unrecorded,
        CancellationToken cancellationToken)
    {
        async Task<IssueResult> ConsultAsync(AttemptRecord current, CancellationToken token)
        {
            var recorded = await StoreCall.RunAsync(() => keyStore.GetAsync(call.SettledKey, token)).ConfigureAwait(false);
            return recorded is null
                ? await unrecorded(current, token).ConfigureAwait(false)
                : await SettledOutcomeAsync(keyStore, call, current, StoreRecords.ReadSettled(recorded), token).ConfigureAwait(false);
        }

        if (locked)
        {
            return await ConsultAsync(stored, cancellationToken).ConfigureAwait(false);
        }

        var lockKey = StoreKeys.SequenceLock(environment, OwnerOf(stored.RepresentedTaxId), stored.SalesPoint, stored.VoucherType);
        return await StoreCall.LockAsync(
            keyStore,
            lockKey,
            async token =>
            {
                var json = await StoreCall.RunAsync(() => keyStore.GetAsync(call.AttemptKey, token)).ConfigureAwait(false);
                return await ConsultAsync(json is null ? stored : StoreRecords.ReadAttempt(json), token).ConfigureAwait(false);
            },
            logger,
            cancellationToken).ConfigureAwait(false);
    }

    // Un conflicto registrado se repite desde el store, sin llamar al proveedor.
    private IssueResult SettledOutcomeConflict(AttemptRecord reservation, SettledRecord settled, IssueOptions options) =>
        new IssueResult.Conflict(
            new VoucherCoordinates(reservation.SalesPoint, (VoucherType)reservation.VoucherType, settled.Number),
            settled.Found!,
            RecordedConflictReason)
        {
            Attempt = ReplayEvidence(),
            Request = RequestOf(reservation, options),
            WsmtxcaRequest = WsmtxcaRequestOf(reservation, options),
        };

    /// <summary>Reenvía el número reservado. Tras un rechazo se limpia la marca antes de enviar, porque el envío puede aterrizar.</summary>
    private async Task<IssueResult> ResendAsync(IIdempotencyStore keyStore, KeyedCall call, AttemptRecord current, CancellationToken cancellationToken)
    {
        var rejected = current.RejectedAt is not null;
        if (rejected && await ClearRejectionAsync(keyStore, call, current, cancellationToken).ConfigureAwait(false) is { } held)
        {
            return held;
        }

        LogResending(logger, current.SalesPoint, current.VoucherType, current.Number);
        var outcome = await RunAuthorizationAsync(
            PreparedFromRecord(current),
            call.Options with { RepresentedTaxId = current.RepresentedTaxId },
            current.Number,
            new Submission(LookupFirst: !rejected, StrangerAtNumber: rejected),
            cancellationToken).ConfigureAwait(false);
        return await SettleAsync(keyStore, call, current, outcome, written: null, everyRejected: rejected).ConfigureAwait(false);
    }

    // ARCA rechazó la última escritura: lo que haya en el número es ajeno. Solo un número vacío se reenvía, como claim propio.
    private async Task<IssueResult?> ClearRejectionAsync(IIdempotencyStore keyStore, KeyedCall call, AttemptRecord record, CancellationToken cancellationToken)
    {
        var consulted = await ConsultReservationAsync(record, call.Options, strangerAtNumber: true, cancellationToken).ConfigureAwait(false);
        var checkedNumber = await SettleAsync(keyStore, call, record, consulted, written: null, everyRejected: false).ConfigureAwait(false);
        if (checkedNumber is not IssueResult.Indeterminate { Lookup: IndeterminateLookup.NotFound })
        {
            return checkedNumber;
        }

        if (await ReclaimAsync(keyStore, call, record, cancellationToken).ConfigureAwait(false) is { } holder)
        {
            return Withheld(record, new IndeterminateLookup.Blocked(holder.Key, holder.IssuerTaxId ?? taxId), call.Options);
        }

        await StoreCall.RunAsync(() => keyStore.SetAsync(call.AttemptKey, StoreRecords.Serialize(record with { RejectedAt = null }), cancellationToken)).ConfigureAwait(false);
        return null;
    }

    // Retoma el marcador antes de reenviar un número rechazado, para que un reenvío sin respuesta sea uno que la barrera consulte.
    // Devuelve el claim ajeno sin resolver que aún puede aterrizar en ese número, si lo hay.
    private async Task<SequenceRecord?> ReclaimAsync(IIdempotencyStore keyStore, KeyedCall call, AttemptRecord record, CancellationToken cancellationToken)
    {
        var marker = MarkerKey(record);
        var json = await StoreCall.RunAsync(() => keyStore.GetAsync(marker, cancellationToken)).ConfigureAwait(false);
        var claimed = json is null ? null : StoreRecords.ReadSequence(json);
        if (claimed is not null && !IsOwnClaim(claimed, call.Key) && claimed.ResolvedAt is null)
        {
            return claimed;
        }

        var reopened = new SequenceRecord { V = StoreRecords.CurrentVersion, Key = call.Key, IssuerTaxId = taxId, Number = record.Number, ClaimedAt = time.GetUtcNow() };
        await StoreCall.RunAsync(() => keyStore.SetAsync(marker, StoreRecords.Serialize(reopened), cancellationToken)).ConfigureAwait(false);
        return null;
    }

    // Un marcador nombra este claim solo bajo esta clave y el CUIT de este emisor.
    private bool IsOwnClaim(SequenceRecord claimed, string key) => claimed.Key == key && (claimed.IssuerTaxId ?? taxId) == taxId;

    /// <summary>
    /// Todo conflicto se vuelve durable antes de llegar al llamador, y cada rechazo de ARCA se marca en la reserva antes de resolver el marcador de
    /// secuencia: un claim que se detiene en el medio le deja a la barrera un rechazo que encontrar. Estas escrituras siguen a una respuesta de ARCA y
    /// no se cancelan: ya ocurrió lo que hay que registrar.
    /// </summary>
    private async Task<IssueResult> SettleAsync(IIdempotencyStore keyStore, KeyedCall call, AttemptRecord record, IssueResult outcome, SequenceRecord? written, bool everyRejected)
    {
        // ARCA ya respondió: si el store falla, el resultado fiscal se devuelve igual y se abandona el resto del registro. Lo que queda en el store
        // es un prefijo de estas escrituras, el mismo estado que deja un proceso que muere tras la respuesta: el replay reconcilia por consulta y la
        // barrera consulta el número. Desvío deliberado del original, cuyo settle lanza.
        try
        {
            return await SettleCoreAsync(keyStore, call, record, outcome, written, everyRejected).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is ArcaConfigurationException or OperationCanceledException)
        {
            // Estas escrituras corren con CancellationToken.None: una cancelación acá es un timeout del store, nunca del llamador.
            LogSettleFailed(logger, ex);
            return outcome;
        }
    }

    private async Task<IssueResult> SettleCoreAsync(IIdempotencyStore keyStore, KeyedCall call, AttemptRecord record, IssueResult outcome, SequenceRecord? written, bool everyRejected)
    {
        var token = CancellationToken.None;
        if (outcome is IssueResult.Conflict conflict)
        {
            await RecordConflictAsync(keyStore, call.SettledKey, conflict).ConfigureAwait(false);
        }

        var marks = outcome is IssueResult.Rejected && everyRejected;
        if (marks)
        {
            var rejected = record with { RejectedAt = time.GetUtcNow() };
            await StoreCall.RunAsync(() => keyStore.SetAsync(call.AttemptKey, StoreRecords.Serialize(rejected), token)).ConfigureAwait(false);
        }

        // Marcador abierto = la suerte de esta reserva no se conoce: la barrera consultará esta clave antes de que el número avance.
        if (outcome is IssueResult.Indeterminate || (outcome is IssueResult.Rejected && !marks))
        {
            return outcome;
        }

        var marker = MarkerKey(record);
        var current = written;
        if (current is null)
        {
            var json = await StoreCall.RunAsync(() => keyStore.GetAsync(marker, token)).ConfigureAwait(false);
            current = json is null ? null : StoreRecords.ReadSequence(json);
        }

        if (current is not null && IsOwnClaim(current, call.Key) && current.Number == record.Number && current.ResolvedAt is null)
        {
            var resolved = current with { ResolvedAt = time.GetUtcNow() };
            await StoreCall.RunAsync(() => keyStore.SetAsync(marker, StoreRecords.Serialize(resolved), token)).ConfigureAwait(false);
        }

        return outcome;
    }

    [LoggerMessage(EventId = 32, Level = LogLevel.Warning, Message = "ARCA store failed after ARCA responded; the fiscal result is returned and the bookkeeping is left for the replay to reconcile")]
    private static partial void LogSettleFailed(ILogger logger, Exception exception);
}
