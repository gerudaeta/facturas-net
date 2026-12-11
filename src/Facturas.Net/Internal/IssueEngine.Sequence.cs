namespace Facturas.Net.Internal;

/// <summary>Resultado de la barrera de secuencia: bloqueada (nada se envía) o libre, con o sin un número ya leído.</summary>
/// <param name="Blocked">La respuesta indeterminada <c>Blocked</c> si un claim previo sin resolver impide reservar.</param>
/// <param name="Reserved">Número ya leído de ARCA que el nuevo claim debe tomar, si la barrera lo leyó.</param>
internal readonly record struct SequenceBarrierResult(IssueResult.Indeterminate? Blocked = null, long? Reserved = null);

/// <summary>Cada comprobante se lee de ARCA una sola vez por pregunta, por más reservas que se comparen contra él (<c>lookupOnce</c>).</summary>
internal sealed class LookupCache
{
    private readonly Dictionary<(IssuanceService Service, VoucherCoordinates Coordinates), Task<WsfeVoucherInfo?>> _lookups = [];

    // Todas las claves de una sucesión comparten la numeración: el servicio y las coordenadas nombran el comprobante.
    internal Task<WsfeVoucherInfo?> GetAsync(IssuanceService service, VoucherCoordinates coordinates, Func<Task<WsfeVoucherInfo?>> read)
    {
        if (!_lookups.TryGetValue((service, coordinates), out var lookup))
        {
            _lookups[(service, coordinates)] = lookup = read();
        }

        return lookup;
    }
}

// Barrera de secuencia, desplazamiento (superseded), cadena de sucesión y recuperación de una reserva.
internal sealed partial class IssueEngine
{
    // Una cadena de sucesión más larga que esto no se recorre: cuenta como disputada.
    private const int MaxSuccessionHops = 16;

    private const string InvalidRecoverKeyMessage = "idempotencyKey must contain 1 to 255 characters.";
    private const string ReservationNotFoundMessage = "No reservation exists for this idempotency key";
    private const string OtherRepresentedMessage = "Reservation belongs to another represented taxpayer";

    /// <summary>
    /// Barrera de secuencia (<c>runSequenceBarrier</c>), que corre dentro del lock antes de reservar. Retiene la numeración mientras el último claim
    /// siga sin resolver: un claim que ARCA ya respondió, una reserva rechazada y un conflicto registrado la liberan. Un número vacío la libera solo
    /// para un claim que escribiría ese mismo número y solo si ARCA confirma que la numeración no avanzó; entonces la clave vieja queda registrada
    /// como <c>superseded</c>, así su propio reintento nunca toma el número que esta llamada está por escribir. Una consulta que no puede responder
    /// no escribe nada.
    /// </summary>
    private async Task<SequenceBarrierResult> RunSequenceBarrierAsync(IIdempotencyStore keyStore, KeyedCall call, DerivedInvoice prepared, CancellationToken cancellationToken)
    {
        var options = call.Options;
        var sequenceOwner = OwnerOf(options.RepresentedTaxId);
        var marker = StoreKeys.Sequence(environment, sequenceOwner, prepared.Voucher.SalesPoint, prepared.Voucher.VoucherType);
        if (await ReadAsync(keyStore, marker, cancellationToken).ConfigureAwait(false) is not { } markerJson)
        {
            return default;
        }

        var claimed = StoreRecords.ReadSequence(markerJson);
        if (claimed.ResolvedAt is not null)
        {
            return default;
        }

        // El claim puede ser de otro emisor que representa al mismo contribuyente: su reserva y su resolución viven bajo el CUIT de ese emisor.
        var owner = claimed.IssuerTaxId ?? taxId;
        var settledKey = StoreKeys.Settled(environment, owner, claimed.Key);
        if (await ReadAsync(keyStore, settledKey, cancellationToken).ConfigureAwait(false) is not null)
        {
            return default;
        }

        // El marcador se escribe antes que la reserva: una clave sin reserva nunca puso su número en un registro, mucho menos lo envió.
        if (await ReadAsync(keyStore, StoreKeys.Attempt(environment, owner, claimed.Key), cancellationToken).ConfigureAwait(false) is not { } reservation)
        {
            return default;
        }

        // La reserva, no el marcador, es la evidencia: nombra el número que se consulta y que repite un superseded.
        var record = StoreRecords.ReadAttempt(reservation);
        if (record.RejectedAt is not null)
        {
            // El claim se detuvo sin resolver su marcador, pero el rechazo de ARCA está registrado: su reintento trata todo comprobante ahí como ajeno.
            return default;
        }

        var blocked = Withheld(record, new IndeterminateLookup.Blocked(claimed.Key, owner), options) with
        {
            Request = options.IncludeRequest && prepared.Service == IssuanceService.Wsfe ? prepared.Voucher : null,
            WsmtxcaRequest = options.IncludeRequest ? prepared.ToWsmtxca() : null,
        };

        // El certificado de esta llamada puede no ser el que reclamó: sin CUIT representado leería su propia numeración en vez de la que el claim avanzó.
        var consulted = await ConsultReservationAsync(
            record with { RepresentedTaxId = record.RepresentedTaxId ?? sequenceOwner },
            new IssueOptions { ForceRefresh = options.ForceRefresh },
            strangerAtNumber: false,
            cancellationToken).ConfigureAwait(false);
        if (consulted is IssueResult.Conflict conflict)
        {
            await RecordConflictAsync(keyStore, settledKey, conflict).ConfigureAwait(false);
        }

        if (consulted is IssueResult.Authorized or IssueResult.Conflict)
        {
            return default;
        }

        // La consulta no vio nada. Solo un claim que escribiría este mismo número puede tomarlo, y solo la propia numeración prueba que está libre:
        // si ARCA ya avanzó, hay una escritura que la consulta no ve y nada puede desplazarse.
        if (consulted is not IssueResult.Indeterminate { Lookup: IndeterminateLookup.NotFound } || (options.Number is { } manual && manual != record.Number))
        {
            return new SequenceBarrierResult(Blocked: blocked);
        }

        var next = await NextNumberAsync(prepared, options with { Number = null }, cancellationToken).ConfigureAwait(false);
        if (next != record.Number)
        {
            return new SequenceBarrierResult(Blocked: blocked);
        }

        var superseded = new SettledRecord
        {
            V = StoreRecords.CurrentVersion,
            Kind = SettledKind.Superseded,
            Number = record.Number,
            By = call.Key,
            ByTaxId = taxId,
            SettledAt = time.GetUtcNow(),
        };
        await StoreCall.RunAsync(() => keyStore.AddAsync(settledKey, StoreRecords.Serialize(superseded), CancellationToken.None)).ConfigureAwait(false);
        return new SequenceBarrierResult(Reserved: next);
    }

    // Todo conflicto se vuelve durable: un reintento responde desde el store en vez de consultar un número que ya tiene un extraño.
    // Perder el add significa que otra llamada ya registró el mismo conflicto. Estas escrituras siguen a una respuesta de ARCA y no se cancelan.
    private async Task RecordConflictAsync(IIdempotencyStore keyStore, string settledKey, IssueResult.Conflict conflict)
    {
        var settled = new SettledRecord
        {
            V = StoreRecords.CurrentVersion,
            Kind = SettledKind.Conflict,
            Number = conflict.Attempted.Number,
            Found = conflict.Found,
            SettledAt = time.GetUtcNow(),
        };
        await StoreCall.RunAsync(() => keyStore.AddAsync(settledKey, StoreRecords.Serialize(settled), CancellationToken.None)).ConfigureAwait(false);
    }

    private static Task<string?> ReadAsync(IIdempotencyStore keyStore, string key, CancellationToken cancellationToken) =>
        StoreCall.RunAsync(() => keyStore.GetAsync(key, cancellationToken));

    /// <summary>
    /// Resuelve una reserva (<c>recover</c>). Nunca emite: no envía <c>FECAESolicitar</c> ni asigna un número, solo consulta el reservado. Toma el lock
    /// de la numeración y relee la reserva adentro, porque un reintento puede estar reenviando ese número.
    /// </summary>
    internal async Task<IssueResult> RecoverAsync(string idempotencyKey, RecoverOptions? options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(idempotencyKey);
        options ??= new RecoverOptions();
        ValidateRepresented(options.RepresentedTaxId);
        if (idempotencyKey.Length is < 1 or > MaxKeyLength)
        {
            throw new ArcaValidationException(ArcaValidationCodes.InvalidValue, InvalidRecoverKeyMessage, RecoverKeyField);
        }

        var keyStore = store ?? throw new ArcaConfigurationException(OwnerStoreMissing);
        var call = NewCall(
            idempotencyKey,
            StoreOperation.Issue,
            null,
            new IssueOptions { RepresentedTaxId = options.RepresentedTaxId, ForceRefresh = options.ForceRefresh, IncludeRequest = options.IncludeRequest });
        var json = await ReadAsync(keyStore, call.AttemptKey, cancellationToken).ConfigureAwait(false)
            ?? throw new ArcaValidationException(ArcaValidationCodes.ReservationNotFound, ReservationNotFoundMessage, RecoverKeyField);
        if (StoreRecords.IsExportRecord(json))
        {
            throw new ArcaValidationException(ArcaValidationCodes.IdempotencyMismatch, "The idempotency key belongs to an export voucher; use RecoverExportAsync.", RecoverKeyField);
        }

        var record = StoreRecords.ReadAttempt(json);
        if (options.RepresentedTaxId is { } represented && represented != (record.RepresentedTaxId ?? taxId))
        {
            throw new ArcaValidationException(ArcaValidationCodes.IdempotencyMismatch, OtherRepresentedMessage, RecoverKeyField);
        }

        return await ConsultKeyAsync(
            keyStore,
            call,
            record,
            locked: false,
            async (current, token) =>
            {
                // Una reserva rechazada nunca escribió su número: lo que haya ahí es ajeno.
                var outcome = await ConsultReservationAsync(current, call.Options, strangerAtNumber: current.RejectedAt is not null, token).ConfigureAwait(false);
                if (outcome is IssueResult.Conflict conflict)
                {
                    try
                    {
                        await RecordConflictAsync(keyStore, call.SettledKey, conflict).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is ArcaConfigurationException or OperationCanceledException)
                    {
                        // La consulta ya respondió: un nuevo recover repite el conflicto desde ARCA.
                        LogSettleFailed(logger, ex);
                    }
                }

                return outcome;
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Responde una clave con resultado registrado (<c>settledOutcome</c>). Un conflicto se repite sin llamar al proveedor. Una clave desplazada consulta
    /// su número una vez y nunca reenvía. Un número vacío es <c>Blocked</c>, no desplazado: un envío anterior de esta clave aún podría aterrizar. Un
    /// comprobante con los datos de esta clave y de ninguna de sus sucesoras es su escritura tardía y se le devuelve a ella. Cualquier otro pertenece a
    /// la clave que tomó la numeración, salvo que esa clave, o una que se la tomó a su vez, haya encontrado un extraño en el número.
    /// </summary>
    private async Task<IssueResult> SettledOutcomeAsync(IIdempotencyStore keyStore, KeyedCall call, AttemptRecord reservation, SettledRecord settled, CancellationToken cancellationToken)
    {
        if (settled.Kind == SettledKind.Conflict)
        {
            return SettledOutcomeConflict(reservation, settled, call.Options);
        }

        var once = new LookupCache();
        var outcome = await ConsultReservationAsync(reservation, call.Options, strangerAtNumber: true, cancellationToken, once).ConfigureAwait(false);
        if (outcome is IssueResult.Indeterminate indeterminate)
        {
            return indeterminate.Lookup is IndeterminateLookup.NotFound
                ? Withheld(reservation, new IndeterminateLookup.Blocked(settled.By!, settled.ByTaxId ?? taxId), call.Options, settled.Number)
                : outcome;
        }

        if (await OwnLateWriteAsync(keyStore, call, reservation, settled, outcome, once, cancellationToken).ConfigureAwait(false) is { } own)
        {
            return own;
        }

        return outcome is not IssueResult.Conflict || await SuccessionDisputedAsync(keyStore, settled, cancellationToken).ConfigureAwait(false)
            ? outcome
            : Withheld(reservation, new IndeterminateLookup.Superseded(settled.By!, settled.ByTaxId ?? taxId), call.Options, settled.Number);
    }

    /// <summary>
    /// El comprobante del número de una clave desplazada, cuando es su propia escritura tardía: coincide con su pedido y con el de ninguna clave de la
    /// sucesión que tomó el número. Uno que coincide con alguna, o una sucesión demasiado rota para comparar, se queda con las sucesoras. Si una clave de
    /// la sucesión tuvo todas sus escrituras rechazadas, el número estuvo libre para cualquier claim posterior, que pudo mandar también los datos de
    /// esta clave: el comprobante sigue siendo un conflicto para que una persona lo atribuya. Una sucesora cuya comparación no puede responder deja a
    /// esta clave indeterminada. <see langword="null"/> si no es una escritura tardía propia.
    /// </summary>
    private async Task<IssueResult?> OwnLateWriteAsync(
        IIdempotencyStore keyStore,
        KeyedCall call,
        AttemptRecord reservation,
        SettledRecord settled,
        IssueResult found,
        LookupCache once,
        CancellationToken cancellationToken)
    {
        var own = await ConsultReservationAsync(reservation, call.Options, strangerAtNumber: false, cancellationToken, once).ConfigureAwait(false);
        if (own is not IssueResult.Authorized)
        {
            return null;
        }

        var owner = settled.ByTaxId ?? taxId;
        var next = settled.By!;
        var released = false;
        for (var hop = 0; hop < MaxSuccessionHops; hop++)
        {
            if (await ReadAsync(keyStore, StoreKeys.Attempt(environment, owner, next), cancellationToken).ConfigureAwait(false) is not { } json)
            {
                return null;
            }

            var record = StoreRecords.ReadAttempt(json);
            var theirs = await ConsultReservationAsync(record with { Number = settled.Number }, call.Options, strangerAtNumber: false, cancellationToken, once).ConfigureAwait(false);
            if (theirs is IssueResult.Authorized)
            {
                return null;
            }

            if (theirs is IssueResult.Indeterminate)
            {
                return theirs;
            }

            released |= record.RejectedAt is not null;
            var after = await ReadAsync(keyStore, StoreKeys.Settled(environment, owner, next), cancellationToken).ConfigureAwait(false);
            if ((after is null ? null : StoreRecords.ReadSettled(after)) is not { Kind: SettledKind.Superseded } successor)
            {
                return released ? found : own;
            }

            owner = successor.ByTaxId ?? owner;
            next = successor.By!;
        }

        return null;
    }

    /// <summary>
    /// Sigue las claves que se tomaron el número unas a otras. Un conflicto registrado en cualquier punto de la cadena significa que un extraño llegó al
    /// número; un final sin registro significa que la última clave lo escribió o sigue siendo dueña de la pregunta. Cada clave se lee bajo el emisor que
    /// la reclamó. Una cadena demasiado larga para recorrer cuenta como disputada.
    /// </summary>
    private async Task<bool> SuccessionDisputedAsync(IIdempotencyStore keyStore, SettledRecord superseded, CancellationToken cancellationToken)
    {
        var owner = superseded.ByTaxId ?? taxId;
        var next = superseded.By!;
        for (var hop = 0; hop < MaxSuccessionHops; hop++)
        {
            if (await ReadAsync(keyStore, StoreKeys.Settled(environment, owner, next), cancellationToken).ConfigureAwait(false) is not { } json)
            {
                return false;
            }

            var record = StoreRecords.ReadSettled(json);
            if (record.Kind == SettledKind.Conflict)
            {
                return true;
            }

            owner = record.ByTaxId ?? owner;
            next = record.By!;
        }

        return true;
    }
}
