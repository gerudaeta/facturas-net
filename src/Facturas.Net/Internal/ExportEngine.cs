using Microsoft.Extensions.Logging;

namespace Facturas.Net.Internal;

/// <summary>
/// Motor de emisión de WSFEX: valida y deriva sin I/O, lee el número y el id de request bajo un lock por emisor, reserva con clave, autoriza una sola
/// vez y reconcilia con <c>FEXGetCMP</c>. Los resultados fiscales se devuelven; los errores de input y de configuración se lanzan antes de escribir.
/// </summary>
internal sealed partial class ExportEngine(WsfexClient wsfex, IIdempotencyStore? store, ArcaEnvironment environment, string taxId, TimeProvider time, ILogger<ExportEngine> logger, IIdempotencyStore? local = null)
{
    private const long MaxVoucherNumber = 99_999_999;
    private const int MaxKeyLength = 255;
    private const int MaxSalesPoint = 99_999;
    private const int MaxVoucherType = 999;
    private const int NumberOutOfSequenceCode = 1535;
    private const string IdempotencyKeyField = "options.idempotencyKey";
    private const string RecoverKeyField = "idempotencyKey";
    private const string OwnerStoreMissing = "idempotencyKey requires a store. Pass an IIdempotencyStore to the ArcaClient constructor.";
    private const string ReservationDisappeared = "ARCA reservation disappeared after atomic creation lost.";
    private const string MismatchMessage = "The idempotency key was already used with different input or operation.";
    private const string DomesticRecordMessage = "The idempotency key belongs to a domestic voucher; use RecoverAsync.";
    private const string OtherRepresentedMessage = "Reservation belongs to another represented taxpayer";
    private const string ReservationNotFoundMessage = "No reservation exists for this idempotency key";
    private const string ReusedIdTwice = "WSFEX answered a reused id twice.";
    private const string IdsExhausted = "WSFEX request ids are exhausted.";
    private const string NoApprovedResult = "ARCA reports no approved result, CAE and CAE expiry";
    private const string DifferentFieldsReason = "ARCA stored different fiscal fields under this request id";
    private const string NumberHeldReason = "Another request holds this voucher number";
    private const string ApprovedResult = "A";

    // Lock y marcador de ids sin store: son de todo el proceso (como los mapas de módulo del original), claveados por ambiente y emisor igual que en un
    // store, para que dos clientes del mismo emisor se serialicen y tomen ids y números distintos. La instancia compartida usa el reloj del sistema: no puede
    // depender del TimeProvider de un cliente, y ese reloj solo gobierna el tiempo máximo de espera de un lock. `local` es una costura interna para que los
    // tests aíslen su estado; en producción nunca se pasa.
    private static readonly InMemoryIdempotencyStore _shared = new();
    private readonly IIdempotencyStore _local = local ?? _shared;

    /// <summary>Tipos de comprobante que se autorizan por WSFEX: factura, nota de débito y nota de crédito E.</summary>
    internal static bool IsExportType(int voucherType) =>
        voucherType is (int)VoucherType.ExportInvoiceE or (int)VoucherType.ExportDebitNoteE or (int)VoucherType.ExportCreditNoteE;

    /// <summary>Emite una factura de exportación.</summary>
    internal Task<ExportIssueResult> IssueAsync(ExportIssueRequest request, IssueOptions? options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return RunAsync(
            StoreOperation.Issue,
            options,
            represented => InputFingerprint.Compute(StoreOperation.Issue, request, represented),
            _ => Task.FromResult(Prepare(request)),
            cancellationToken);
    }

    /// <summary>
    /// Corre una emisión de exportación: valida las opciones, prepara (deriva y valida la ventana), toma el lock del emisor, lee el número y el id, reserva
    /// con clave y autoriza una sola vez. Un replay con clave reenvía lo guardado sin preparar de nuevo. Es el punto de entrada común de la factura y,
    /// más adelante, de las notas.
    /// </summary>
    internal async Task<ExportIssueResult> RunAsync(
        StoreOperation operation,
        IssueOptions? options,
        Func<string?, string> fingerprint,
        Func<CancellationToken, Task<ExportPrepared>> prepare,
        CancellationToken cancellationToken)
    {
        options ??= new IssueOptions();
        ValidateOptions(options);
        var issuer = options.RepresentedTaxId ?? taxId;
        var lockKey = StoreKeys.WsfexLock(environment, issuer);
        if (options.IdempotencyKey is not { } key)
        {
            var fresh = await prepare(cancellationToken).ConfigureAwait(false);
            return await StoreCall.LockAsync(store ?? _local, lockKey, token => FreshAsync(fresh, options, issuer, null, token), logger, cancellationToken).ConfigureAwait(false);
        }

        var keyStore = store ?? throw new ArcaConfigurationException(OwnerStoreMissing);
        var call = new KeyedExport(StoreKeys.Attempt(environment, taxId, key), operation, fingerprint(options.RepresentedTaxId));
        var existing = await ReadAsync(keyStore, call.AttemptKey, cancellationToken).ConfigureAwait(false);
        if (existing is not null)
        {
            // Un replay reenvía lo guardado: no se deriva ni se valida la ventana, aunque la fecha ya haya salido de ella. Se relee bajo el lock porque
            // un reintento puede estar moviendo el id de la reserva.
            return await StoreCall.LockAsync(
                keyStore,
                lockKey,
                async token => await ReplayAsync(call, await ReadAsync(keyStore, call.AttemptKey, token).ConfigureAwait(false) ?? existing, options, token).ConfigureAwait(false),
                logger,
                cancellationToken).ConfigureAwait(false);
        }

        var prepared = await prepare(cancellationToken).ConfigureAwait(false);
        return await StoreCall.LockAsync(
            keyStore,
            lockKey,
            async token =>
            {
                var prior = await ReadAsync(keyStore, call.AttemptKey, token).ConfigureAwait(false);
                return prior is not null
                    ? await ReplayAsync(call, prior, options, token).ConfigureAwait(false)
                    : await FreshAsync(prepared, options, issuer, call, token).ConfigureAwait(false);
            },
            logger,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Consulta un comprobante de exportación; <see langword="null"/> si ARCA no lo tiene.</summary>
    internal async Task<ExportVoucherSummary?> LookupAsync(VoucherCoordinates coordinates, LookupOptions? options, CancellationToken cancellationToken)
    {
        options ??= new LookupOptions();
        RequireWsfex(options.Service);
        if (!IsExportType((int)coordinates.VoucherType))
        {
            throw ValidationErrors.InvalidValue("voucher.voucherType", "an export voucher type (19, 20 or 21): domestic vouchers are consulted with LookupAsync");
        }

        IssueEngine.AssertBound(coordinates.SalesPoint, MaxSalesPoint, "voucher.salesPoint");
        IssueEngine.AssertBound(coordinates.Number, MaxVoucherNumber, "voucher.number");
        IssueEngine.ValidateRepresented(options.RepresentedTaxId);
        var found = await wsfex.LookupVoucherAsync(coordinates.SalesPoint, (int)coordinates.VoucherType, coordinates.Number, IssueEngine.Represented(options.RepresentedTaxId), options.ForceRefresh, cancellationToken).ConfigureAwait(false);
        if (found is null)
        {
            return null;
        }

        if (found.SalesPoint != coordinates.SalesPoint || found.VoucherType != (int)coordinates.VoucherType || found.Number != coordinates.Number)
        {
            throw new ArcaServiceException("ARCA returned a voucher with other coordinates than the one requested", null, ArcaService.Wsfex, WsfexRequestBuilder.VoucherQueryOperation, []);
        }

        return ExportSummaries.From(found);
    }

    /// <summary>Último número autorizado de una numeración de exportación; 0 si nunca se autorizó.</summary>
    internal Task<long> LastAuthorizedAsync(int salesPoint, VoucherType voucherType, LookupOptions? options, CancellationToken cancellationToken)
    {
        options ??= new LookupOptions();
        RequireWsfex(options.Service);
        IssueEngine.AssertBound(salesPoint, MaxSalesPoint, "sequence.salesPoint");
        IssueEngine.AssertBound((int)voucherType, MaxVoucherType, "sequence.voucherType");
        IssueEngine.ValidateRepresented(options.RepresentedTaxId);
        return wsfex.GetLastVoucherNumberAsync(salesPoint, (int)voucherType, IssueEngine.Represented(options.RepresentedTaxId), options.ForceRefresh, cancellationToken);
    }

    /// <summary>
    /// Resuelve una reserva de exportación. Nunca emite: no envía <c>FEXAuthorize</c> ni toma un número o un id, solo consulta el número reservado. Toma
    /// el lock del emisor y relee la reserva adentro, porque un reintento puede estar moviendo su id.
    /// </summary>
    internal async Task<ExportIssueResult> RecoverAsync(string idempotencyKey, RecoverOptions? options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(idempotencyKey);
        options ??= new RecoverOptions();
        IssueEngine.ValidateRepresented(options.RepresentedTaxId);
        if (idempotencyKey.Length is < 1 or > MaxKeyLength)
        {
            throw new ArcaValidationException(ArcaValidationCodes.InvalidValue, "idempotencyKey must contain 1 to 255 characters.", RecoverKeyField);
        }

        var keyStore = store ?? throw new ArcaConfigurationException(OwnerStoreMissing);
        var attemptKey = StoreKeys.Attempt(environment, taxId, idempotencyKey);
        var json = await ReadAsync(keyStore, attemptKey, cancellationToken).ConfigureAwait(false)
            ?? throw new ArcaValidationException(ArcaValidationCodes.ReservationNotFound, ReservationNotFoundMessage, RecoverKeyField);
        var issuer = StoreRecords.ReadExportAttempt(json, DomesticRecordMessage).RepresentedTaxId ?? taxId;
        if (options.RepresentedTaxId is { } represented && represented != issuer)
        {
            throw new ArcaValidationException(ArcaValidationCodes.IdempotencyMismatch, OtherRepresentedMessage, RecoverKeyField);
        }

        return await StoreCall.LockAsync(
            keyStore,
            StoreKeys.WsfexLock(environment, issuer),
            async token =>
            {
                var current = StoreRecords.ReadExportAttempt(await ReadAsync(keyStore, attemptKey, token).ConfigureAwait(false) ?? json, DomesticRecordMessage);
                return await ConsultReservationAsync(current, options, token).ConfigureAwait(false);
            },
            logger,
            cancellationToken).ConfigureAwait(false);
    }

    private static void RequireWsfex(IssuanceService service)
    {
        if (service != IssuanceService.Wsfe)
        {
            throw ValidationErrors.InvalidValue("options.service", "absent: export vouchers always use WSFEX");
        }
    }

    private static void ValidateOptions(IssueOptions options)
    {
        IssueEngine.ValidateOptions(options);
        RequireWsfex(options.Service);
        if (options.Number is not null)
        {
            throw ValidationErrors.InvalidValue("options.number", "absent: WSFEX numbers are read under a lock");
        }
    }

    // Toda la validación del llamador termina acá, antes de leer el número: deriva y valida la ventana de fechas de exportación.
    private ExportPrepared Prepare(ExportIssueRequest request)
    {
        var today = FiscalClock.Today(time);
        var prepared = ExportDerivation.Derive(request, today);
        ExportDerivation.AssertWindow(prepared.Voucher, today);
        return prepared;
    }

    private static Task<string?> ReadAsync(IIdempotencyStore keyStore, string key, CancellationToken cancellationToken) =>
        StoreCall.RunAsync(() => keyStore.GetAsync(key, cancellationToken));

    /// <summary>Una emisión con clave: su reserva en el store, su operación y su huella.</summary>
    private sealed record KeyedExport(string AttemptKey, StoreOperation Operation, string InputHash);

    /// <summary>Lo que se envía: el comprobante, su número, su id de request y si es un envío nuevo o el reenvío de una reserva.</summary>
    private sealed record Claim(WsfexVoucher Voucher, IssueAmounts Amounts, long Number, long RequestId, bool Fresh, IssueOptions Options, string Issuer, KeyedExport? Call, ExportAttemptRecord? Record)
    {
        internal VoucherCoordinates Coordinates => new(Voucher.SalesPoint, (VoucherType)Voucher.VoucherType, Number);
    }

    [LoggerMessage(EventId = 60, Level = LogLevel.Information, Message = "Reserved export voucher {SalesPoint}-{VoucherType}-{Number} with request id {RequestId} for an idempotency key")]
    private static partial void LogReserved(ILogger logger, int salesPoint, int voucherType, long number, long requestId);

    [LoggerMessage(EventId = 61, Level = LogLevel.Warning, Message = "WSFEX answered a request id that was already used; taking a new one for {SalesPoint}-{VoucherType}-{Number}")]
    private static partial void LogCollision(ILogger logger, int salesPoint, int voucherType, long number);
}
