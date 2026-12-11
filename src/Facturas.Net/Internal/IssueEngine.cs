using System.Globalization;
using Microsoft.Extensions.Logging;

namespace Facturas.Net.Internal;

/// <summary>Una emisión con clave de idempotencia: sus claves del store, su huella y sus opciones.</summary>
/// <param name="Key">Clave del llamador.</param>
/// <param name="AttemptKey">Clave de la reserva en el store.</param>
/// <param name="SettledKey">Clave de la resolución en el store.</param>
/// <param name="Operation">Operación que se reserva.</param>
/// <param name="InputHash">Huella del input; <see langword="null"/> en una recuperación, que no emite.</param>
/// <param name="Options">Opciones de la llamada.</param>
internal sealed record KeyedCall(string Key, string AttemptKey, string SettledKey, StoreOperation Operation, string? InputHash, IssueOptions Options);

/// <summary>Cómo trata un envío del número reservado lo que pueda encontrar ahí.</summary>
/// <param name="LookupFirst">Un envío anterior de esta clave pudo aterrizar: se consulta antes de escribir.</param>
/// <param name="StrangerAtNumber">Esta clave nunca escribió el número: lo que haya ahí es ajeno.</param>
internal readonly record struct Submission(bool LookupFirst = false, bool StrangerAtNumber = false);

/// <summary>Lo que necesita reconciliar un intento: el comprobante, sus coordenadas, las opciones de la llamada y, si se pide, la caché de consultas.</summary>
internal sealed record IssueContext(DerivedInvoice Prepared, WsfeVoucher Voucher, VoucherCoordinates Attempted, IssueOptions Options, string IssuerTaxId, LookupCache? Lookups = null)
{
    /// <summary>El comprobante WSFE enviado, si el llamador lo pidió y el servicio es WSFE.</summary>
    internal WsfeVoucher? Request => Options.IncludeRequest && Prepared.Service == IssuanceService.Wsfe ? Voucher : null;

    /// <summary>El <c>comprobanteCAERequest</c> enviado, si el llamador lo pidió y el servicio es WSMTXCA.</summary>
    internal WsmtxcaVoucher? WsmtxcaRequest => Options.IncludeRequest ? Prepared.ToWsmtxca(Attempted.Number) : null;

    /// <summary>El comprobante emitido con el CAE informado y su QR (el emisor es el representado, si lo hay).</summary>
    internal IssuedVoucher Issued(string cae, DateOnly caeExpiry) => IssuedVoucher.From(Voucher, Prepared.VoucherClass, Prepared.Amounts, cae, caeExpiry).WithQr(Options.RepresentedTaxId ?? IssuerTaxId);
}

/// <summary>
/// Motor de emisión de WSFE (<c>runOperation</c> del SDK original): valida y deriva sin I/O, lee el número, reserva con clave, autoriza una sola vez
/// y reconcilia con <c>FECompConsultar</c>. Los resultados fiscales se devuelven; los errores de input y de configuración se lanzan antes de escribir.
/// </summary>
internal sealed partial class IssueEngine(WsfeClient wsfe, WsmtxcaClient wsmtxca, IIdempotencyStore? store, ArcaEnvironment environment, string taxId, TimeProvider time, ILogger<IssueEngine> logger)
{
    private const long MaxVoucherNumber = 99_999_999;
    private const int MaxKeyLength = 255;
    private const int CuitDigits = 11;
    private const int MaxSalesPoint = 99_999;
    private const int MaxVoucherType = 999;
    private const string IdempotencyKeyField = "options.idempotencyKey";
    private const string RecoverKeyField = "idempotencyKey";
    private const string NumberField = "options.number";
    private const string RepresentedTaxIdField = "options.representedTaxId";
    private const string OwnerStoreMissing = "idempotencyKey requires a store. Pass an IIdempotencyStore to the ArcaClient constructor.";
    private const string ReservationDisappeared = "ARCA reservation disappeared after atomic creation lost.";

    private static readonly AuthorizationEvidence _noEvidence = new(null, null, null, [], []);

    /// <summary>Emite un comprobante (<c>issue</c> del original).</summary>
    internal Task<IssueResult> IssueAsync(IssueRequest request, IssueOptions? options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return RunAsync(
            StoreOperation.Issue,
            options,
            represented => InputFingerprint.Compute(StoreOperation.Issue, request, represented, options?.Number, options?.Service ?? IssuanceService.Wsfe),
            _ => Task.FromResult(PrepareInvoice(request, options?.Service ?? IssuanceService.Wsfe)),
            cancellationToken);
    }

    /// <summary>
    /// Corre una emisión: valida las opciones, prepara (deriva y valida, posiblemente leyendo originales), lee o reserva el número y autoriza una sola vez.
    /// Un replay con clave reenvía lo guardado sin preparar de nuevo: no deriva, no valida la ventana ni vuelve a consultar los originales.
    /// </summary>
    private async Task<IssueResult> RunAsync(
        StoreOperation operation,
        IssueOptions? options,
        Func<string?, string> fingerprint,
        Func<CancellationToken, Task<DerivedInvoice>> prepare,
        CancellationToken cancellationToken)
    {
        options ??= new IssueOptions();
        ValidateOptions(options);
        if (options.IdempotencyKey is not { } key)
        {
            var fresh = await prepare(cancellationToken).ConfigureAwait(false);
            var number = await NextNumberAsync(fresh, options, cancellationToken).ConfigureAwait(false);
            return await RunAuthorizationAsync(fresh, options, number, default, cancellationToken).ConfigureAwait(false);
        }

        var keyStore = store ?? throw new ArcaConfigurationException(OwnerStoreMissing);
        var call = NewCall(key, operation, fingerprint(options.RepresentedTaxId), options);
        var existing = await StoreCall.RunAsync(() => keyStore.GetAsync(call.AttemptKey, cancellationToken)).ConfigureAwait(false);
        if (existing is not null)
        {
            // Un replay reenvía lo guardado: no se deriva ni se valida la ventana, aunque la fecha ya haya salido de ella.
            return await ReplayAsync(keyStore, call, existing, locked: false, cancellationToken).ConfigureAwait(false);
        }

        var prepared = await prepare(cancellationToken).ConfigureAwait(false);
        var lockKey = StoreKeys.SequenceLock(environment, OwnerOf(options.RepresentedTaxId), prepared.Voucher.SalesPoint, prepared.Voucher.VoucherType);

        // El lock se sostiene durante todo el claim, incluida la llamada a FECAESolicitar.
        return await StoreCall.LockAsync(
            keyStore,
            lockKey,
            async token =>
            {
                var prior = await StoreCall.RunAsync(() => keyStore.GetAsync(call.AttemptKey, token)).ConfigureAwait(false);
                if (prior is not null)
                {
                    return await ReplayAsync(keyStore, call, prior, locked: true, token).ConfigureAwait(false);
                }

                var barrier = await RunSequenceBarrierAsync(keyStore, call, prepared, token).ConfigureAwait(false);
                return barrier.Blocked ?? await ClaimAsync(keyStore, call, prepared, barrier.Reserved, token).ConfigureAwait(false);
            },
            logger,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Consulta un comprobante (<c>vouchers.lookup</c>); <see langword="null"/> si ARCA no lo tiene.</summary>
    internal async Task<VoucherSummary?> LookupAsync(VoucherCoordinates coordinates, LookupOptions? options, CancellationToken cancellationToken)
    {
        options ??= new LookupOptions();
        ValidateService(options.Service);
        if (ExportEngine.IsExportType((int)coordinates.VoucherType))
        {
            throw ValidationErrors.InvalidValue("voucher.voucherType", "a domestic voucher type: export vouchers (19, 20, 21) are consulted with LookupExportAsync");
        }

        AssertBound(coordinates.SalesPoint, MaxSalesPoint, "voucher.salesPoint");
        AssertBound((int)coordinates.VoucherType, MaxVoucherType, "voucher.voucherType");
        AssertBound(coordinates.Number, MaxVoucherNumber, "voucher.number");
        ValidateRepresented(options.RepresentedTaxId);
        var found = await ReadVoucherAsync(options.Service, coordinates.SalesPoint, (int)coordinates.VoucherType, coordinates.Number, options.RepresentedTaxId, options.ForceRefresh, cancellationToken).ConfigureAwait(false);
        if (found is null)
        {
            return null;
        }

        if (found.SalesPoint != coordinates.SalesPoint || found.VoucherType != (int)coordinates.VoucherType || found.VoucherNumber != coordinates.Number)
        {
            throw new ArcaServiceException("ARCA returned a voucher with other coordinates than the one requested", null, ServiceOf(options.Service), QueryOperationOf(options.Service), []);
        }

        return WsfeIdentity.ToSummary(found);
    }

    /// <summary>Último número autorizado de una numeración (<c>vouchers.lastAuthorized</c>); 0 si nunca se autorizó.</summary>
    internal async Task<long> LastAuthorizedAsync(int salesPoint, VoucherType voucherType, LookupOptions? options, CancellationToken cancellationToken)
    {
        options ??= new LookupOptions();
        ValidateService(options.Service);
        AssertBound(salesPoint, MaxSalesPoint, "sequence.salesPoint");
        AssertBound((int)voucherType, MaxVoucherType, "sequence.voucherType");
        ValidateRepresented(options.RepresentedTaxId);
        var next = await NextVoucherNumberAsync(options.Service, salesPoint, (int)voucherType, options.RepresentedTaxId, options.ForceRefresh, cancellationToken).ConfigureAwait(false);
        return next - 1;
    }

    internal static void AssertBound(long value, long max, string field)
    {
        if (value < 1 || value > max)
        {
            throw ValidationErrors.InvalidValue(field, $"an integer from 1 through {max.ToString(CultureInfo.InvariantCulture)}");
        }
    }

    internal static void ValidateOptions(IssueOptions options)
    {
        ValidateService(options.Service);
        if (options.Number is { } number && (number < 1 || number > MaxVoucherNumber))
        {
            throw new ArcaValidationException(ArcaValidationCodes.InvalidValue, "Invalid reserved number", NumberField);
        }

        ValidateRepresented(options.RepresentedTaxId);
        if (options.IdempotencyKey is { } key && (key.Length < 1 || key.Length > MaxKeyLength))
        {
            throw new ArcaValidationException(ArcaValidationCodes.InvalidValue, "idempotencyKey must contain 1 to 255 characters.", IdempotencyKeyField);
        }
    }

    internal static void ValidateRepresented(string? representedTaxId)
    {
        if (representedTaxId is not null && (representedTaxId.Length != CuitDigits || !representedTaxId.All(char.IsAsciiDigit)))
        {
            throw ValidationErrors.InvalidValue(RepresentedTaxIdField, "an 11-digit CUIT");
        }
    }

    internal static long? Represented(string? representedTaxId) =>
        representedTaxId is null ? null : long.Parse(representedTaxId, NumberStyles.None, CultureInfo.InvariantCulture);

    private string OwnerOf(string? representedTaxId) => representedTaxId ?? taxId;

    private KeyedCall NewCall(string key, StoreOperation operation, string? inputHash, IssueOptions options) =>
        new(key, StoreKeys.Attempt(environment, taxId, key), StoreKeys.Settled(environment, taxId, key), operation, inputHash, options);

    // Toda la validación del llamador termina acá, antes de leer el número: deriva, agrega las líneas de WSMTXCA y valida la ventana de fechas de ARCA.
    internal DerivedInvoice PrepareInvoice(IssueRequest request, IssuanceService service)
    {
        ValidateService(service);
        var today = FiscalClock.Today(time);
        var derived = WsfeDerivation.Derive(request, today);
        if (service == IssuanceService.Wsmtxca)
        {
            derived = AttachLines(derived, request.Items);
        }

        VoucherDateWindow.Assert(derived.Voucher.VoucherDate, (VoucherType)derived.Voucher.VoucherType, (Concept)derived.Voucher.Concept, service, today);
        return derived;
    }

    // WSMTXCA envía las líneas que describen los ítems (attachLines + validatePrepared del original): clase C y desglose revisado se rechazan acá.
    private static DerivedInvoice AttachLines(DerivedInvoice derived, IReadOnlyList<LineItem>? items)
    {
        var prepared = WsmtxcaTranslation.Prepare(derived, items);
        WsfeVoucherValidator.Validate(prepared.Header);
        WsfeDerivation.ValidateFiscalHeader(prepared.Header, derived.VoucherClass);
        WsmtxcaTranslation.ToRequest(prepared.Header, prepared.Lines);
        return derived with { Voucher = prepared.Header, Lines = prepared.Lines, Service = IssuanceService.Wsmtxca };
    }

    // Lo que se envió, con el total como único dato de importes (lo que alcanza para reconstruir el resultado de una reserva).
    private static DerivedInvoice PreparedFromRecord(AttemptRecord record) =>
        new(record.Sent, VoucherClasses.Of(record.VoucherType), new IssueAmounts(record.Sent.TotalAmount, record.Sent.TotalAmount, 0))
        {
            Service = record.Service ?? IssuanceService.Wsfe,
            Lines = record.Lines,
        };

    private async Task<long> NextNumberAsync(DerivedInvoice prepared, IssueOptions options, CancellationToken cancellationToken)
    {
        if (options.Number is { } reserved)
        {
            return reserved;
        }

        var next = await NextVoucherNumberAsync(prepared.Service, prepared.Voucher.SalesPoint, prepared.Voucher.VoucherType, options.RepresentedTaxId, options.ForceRefresh, cancellationToken).ConfigureAwait(false);
        if (next is < 1 or > MaxVoucherNumber)
        {
            throw new ArcaServiceException("ARCA returned an invalid next voucher number.", null, ServiceOf(prepared.Service), LastAuthorizedOperationOf(prepared.Service), []);
        }

        return next;
    }

    private IssueContext ContextOf(DerivedInvoice prepared, IssueOptions options, long number, LookupCache? lookups = null)
    {
        var voucher = prepared.Voucher with { VoucherNumber = number };
        return new IssueContext(prepared, voucher, new VoucherCoordinates(voucher.SalesPoint, (VoucherType)voucher.VoucherType, number), options, taxId, lookups);
    }

    private static IndeterminateAttempt ReplayEvidence() => new(IndeterminateReason.IncompleteResponse, _noEvidence);

    [LoggerMessage(EventId = 30, Level = LogLevel.Information, Message = "Reserved voucher {SalesPoint}-{VoucherType}-{Number} for an idempotency key")]
    private static partial void LogReserved(ILogger logger, int salesPoint, int voucherType, long number);

    [LoggerMessage(EventId = 31, Level = LogLevel.Information, Message = "Resending the reserved voucher {SalesPoint}-{VoucherType}-{Number} of an idempotency key")]
    private static partial void LogResending(ILogger logger, int salesPoint, int voucherType, long number);
}
