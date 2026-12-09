namespace Facturas.Net.Internal;

/// <summary>Notas de crédito y de débito (<c>issueCreditNote</c> del SDK original): leen cada original una sola vez antes de numerar y de escribir.</summary>
internal sealed partial class IssueEngine
{
    private const string OriginalNotFound = "issueCreditNote failed: original voucher not found";
    private const string WsmtxcaNoteOriginalMessage = "WSMTXCA notes require an invoice or debit note original.";
    private const string OriginalCoordinatesMismatch = "Original lookup coordinates do not match input.for";

    /// <summary>Emite una nota de crédito sobre uno o varios originales.</summary>
    internal Task<IssueResult> IssueCreditNoteAsync(CreditNoteRequest request, IssueOptions? options, CancellationToken cancellationToken) =>
        IssueNoteAsync(NoteValidation.Validate(request), options, cancellationToken);

    /// <summary>Emite una nota de débito sobre uno o varios originales.</summary>
    internal Task<IssueResult> IssueDebitNoteAsync(DebitNoteRequest request, IssueOptions? options, CancellationToken cancellationToken) =>
        IssueNoteAsync(NoteValidation.Validate(request), options, cancellationToken);

    /// <summary>Emite una nota de crédito o de débito asociada a un período.</summary>
    internal Task<IssueResult> IssuePeriodNoteAsync(StoreOperation kind, PeriodNoteRequest request, IssueOptions? options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return RunAsync(
            kind,
            options,
            represented => InputFingerprint.Compute(kind, request, represented, options?.Number, options?.Service ?? IssuanceService.Wsfe),
            _ => Task.FromResult(PreparePeriod(kind, request, options?.Service ?? IssuanceService.Wsfe)),
            cancellationToken);
    }

    /// <summary>Vista previa de una nota sobre originales: lee los originales, pero no numera ni escribe.</summary>
    internal async Task<NotePreview> PreviewNoteAsync(NoteInput note, LookupOptions? options, CancellationToken cancellationToken)
    {
        options ??= new LookupOptions();
        ValidateRepresented(options.RepresentedTaxId);
        ValidateService(options.Service);
        NoteValidation.ValidateFceAssociations(note, options.Service);
        ValidateNoteService(note.For, options.Service);
        var originals = await ReadOriginalsAsync(options.Service, note.For, options.RepresentedTaxId, options.ForceRefresh, cancellationToken).ConfigureAwait(false);
        var derived = DeriveNote(note, originals, options.Service, options.RepresentedTaxId);
        return ToPreview(derived, originals.Select(WsfeIdentity.ToSummary).ToList());
    }

    /// <summary>Vista previa de una nota por período: no consulta nada.</summary>
    internal NotePreview PreviewPeriodNote(StoreOperation kind, PeriodNoteRequest request, LookupOptions? options)
    {
        ArgumentNullException.ThrowIfNull(request);
        options ??= new LookupOptions();
        ValidateRepresented(options.RepresentedTaxId);
        return ToPreview(PreparePeriod(kind, request, options.Service), null);
    }

    private static NotePreview ToPreview(DerivedInvoice derived, IReadOnlyList<VoucherSummary>? originals)
    {
        var voucher = derived.Voucher;
        return new NotePreview(derived.VoucherClass, (VoucherType)voucher.VoucherType, voucher.VoucherDate, FiscalHeader.From(voucher), derived.Amounts, voucher, originals)
        {
            Service = derived.Service,
            WsmtxcaRequest = derived.ToWsmtxca(),
        };
    }

    private Task<IssueResult> IssueNoteAsync(NoteInput note, IssueOptions? options, CancellationToken cancellationToken) =>
        RunAsync(
            note.Kind,
            options,
            represented => InputFingerprint.Compute(note, represented, options?.Number, options?.Service ?? IssuanceService.Wsfe),
            async token =>
            {
                var service = options?.Service ?? IssuanceService.Wsfe;
                ValidateService(service);
                NoteValidation.ValidateFceAssociations(note, service);
                ValidateNoteService(note.For, service);

                // Los originales se leen antes de numerar y de reservar: un original inexistente o excedido no deja nada escrito.
                var originals = await ReadOriginalsAsync(service, note.For, options?.RepresentedTaxId, options?.ForceRefresh ?? false, token).ConfigureAwait(false);
                return DeriveNote(note, originals, service, options?.RepresentedTaxId);
            },
            cancellationToken);

    private DerivedInvoice PreparePeriod(StoreOperation kind, PeriodNoteRequest request, IssuanceService service)
    {
        ValidateService(service);
        var today = FiscalClock.Today(time);
        var derived = NoteDerivation.DerivePeriod(kind, request, today);
        if (service == IssuanceService.Wsmtxca)
        {
            derived = AttachLines(derived, request.Invoice.Items);
        }

        VoucherDateWindow.Assert(derived.Voucher.VoucherDate, (VoucherType)derived.Voucher.VoucherType, (Concept)derived.Voucher.Concept, service, today);
        return derived;
    }

    // Una nota tiene la clase de su original: la clase C y las notas de crédito como original se rechazan antes de cualquier consulta (validateNoteService).
    private static void ValidateNoteService(IReadOnlyList<VoucherCoordinates> targets, IssuanceService service)
    {
        if (service != IssuanceService.Wsmtxca)
        {
            return;
        }

        foreach (var target in targets)
        {
            if (target.VoucherType is VoucherType.CreditNoteA or VoucherType.CreditNoteB or VoucherType.CreditNoteC)
            {
                throw new ArcaValidationException(ArcaValidationCodes.InvalidValue, WsmtxcaNoteOriginalMessage, "input.for.voucherType");
            }

            WsmtxcaTranslation.AssertVoucherType((int)target.VoucherType);
        }
    }

    private DerivedInvoice DeriveNote(NoteInput note, IReadOnlyList<WsfeVoucherInfo> originals, IssuanceService service, string? representedTaxId)
    {
        var today = FiscalClock.Today(time);
        var derived = note.Lines is null ? NoteDerivation.DeriveFull(originals[0], note, today) : NoteDerivation.DerivePartial(originals, note, today);
        derived = WithIssuerTaxId(derived, representedTaxId);
        if (service == IssuanceService.Wsmtxca)
        {
            derived = note.Lines switch
            {
                // Una nota total espeja las líneas del original tal como ARCA las devolvió.
                null => MirrorLines(derived, originals[0]),
                NoteLines.ByItems items => AttachLines(derived, items.Items),
                _ => AttachLines(derived, null),
            };
        }

        VoucherDateWindow.Assert(derived.Voucher.VoucherDate, (VoucherType)derived.Voucher.VoucherType, (Concept)derived.Voucher.Concept, service, today);
        return derived;
    }

    // El comprobante asociado de una nota FCE lleva el CUIT del emisor (el representado, o el del cliente: nunca falta, ArcaOptions lo exige).
    private DerivedInvoice WithIssuerTaxId(DerivedInvoice derived, string? representedTaxId)
    {
        if (!VoucherFamilies.Of(derived.Voucher.VoucherType).IsFce)
        {
            return derived;
        }

        var issuer = OwnerOf(representedTaxId);
        return derived with { Voucher = derived.Voucher with { AssociatedVouchers = derived.Voucher.AssociatedVouchers?.Select(a => a with { TaxId = issuer }).ToList() } };
    }

    private static DerivedInvoice MirrorLines(DerivedInvoice derived, WsfeVoucherInfo original)
    {
        WsmtxcaTranslation.AssertVoucherType(derived.Voucher.VoucherType);
        var lines = original.Lines
            ?? throw new ArcaValidationException(ArcaValidationCodes.InvalidValue, "WSMTXCA did not return the original's line detail, so a full note cannot mirror it", "input.for");
        var mirrored = derived with { Service = IssuanceService.Wsmtxca, Lines = lines };
        mirrored.ToWsmtxca();
        return mirrored;
    }

    private async Task<IReadOnlyList<WsfeVoucherInfo>> ReadOriginalsAsync(IssuanceService service, IReadOnlyList<VoucherCoordinates> targets, string? representedTaxId, bool forceRefresh, CancellationToken cancellationToken)
    {
        var originals = new List<WsfeVoucherInfo>(targets.Count);
        for (var index = 0; index < targets.Count; index++)
        {
            var target = targets[index];
            var field = targets.Count == 1 ? "input.for" : $"input.for[{index}]";
            var found = await ReadVoucherAsync(service, target.SalesPoint, (int)target.VoucherType, target.Number, representedTaxId, forceRefresh, cancellationToken).ConfigureAwait(false)
                ?? throw new ArcaValidationException(ArcaValidationCodes.InvalidValue, OriginalNotFound, field);
            if (found.SalesPoint != target.SalesPoint || found.VoucherType != (int)target.VoucherType || found.VoucherNumber != target.Number)
            {
                throw new ArcaValidationException(ArcaValidationCodes.InvalidValue, OriginalCoordinatesMismatch, field);
            }

            originals.Add(found);
        }

        return originals;
    }
}
