namespace Facturas.Net.Internal;

/// <summary>Notas de crédito y de débito (<c>issueCreditNote</c> del SDK original): leen cada original una sola vez antes de numerar y de escribir.</summary>
internal sealed partial class IssueEngine
{
    private const string OriginalNotFound = "issueCreditNote failed: original voucher not found";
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
            represented => InputFingerprint.Compute(kind, request, represented, options?.Number),
            _ => Task.FromResult(PreparePeriod(kind, request)),
            cancellationToken);
    }

    /// <summary>Vista previa de una nota sobre originales: lee los originales, pero no numera ni escribe.</summary>
    internal async Task<NotePreview> PreviewNoteAsync(NoteInput note, LookupOptions? options, CancellationToken cancellationToken)
    {
        options ??= new LookupOptions();
        ValidateRepresented(options.RepresentedTaxId);
        var originals = await ReadOriginalsAsync(note.For, options.RepresentedTaxId, options.ForceRefresh, cancellationToken).ConfigureAwait(false);
        var derived = DeriveNote(note, originals);
        return ToPreview(derived, originals.Select(WsfeIdentity.ToSummary).ToList());
    }

    /// <summary>Vista previa de una nota por período: no consulta nada.</summary>
    internal NotePreview PreviewPeriodNote(StoreOperation kind, PeriodNoteRequest request, LookupOptions? options)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateRepresented((options ?? new LookupOptions()).RepresentedTaxId);
        return ToPreview(PreparePeriod(kind, request), null);
    }

    private static NotePreview ToPreview(DerivedInvoice derived, IReadOnlyList<VoucherSummary>? originals)
    {
        var voucher = derived.Voucher;
        return new NotePreview(derived.VoucherClass, (VoucherType)voucher.VoucherType, voucher.VoucherDate, FiscalHeader.From(voucher), derived.Amounts, voucher, originals);
    }

    private Task<IssueResult> IssueNoteAsync(NoteInput note, IssueOptions? options, CancellationToken cancellationToken) =>
        RunAsync(
            note.Kind,
            options,
            represented => InputFingerprint.Compute(note, represented, options?.Number),
            async token =>
            {
                // Los originales se leen antes de numerar y de reservar: un original inexistente o excedido no deja nada escrito.
                var originals = await ReadOriginalsAsync(note.For, options?.RepresentedTaxId, options?.ForceRefresh ?? false, token).ConfigureAwait(false);
                return DeriveNote(note, originals);
            },
            cancellationToken);

    private DerivedInvoice PreparePeriod(StoreOperation kind, PeriodNoteRequest request)
    {
        var today = FiscalClock.Today(time);
        var derived = NoteDerivation.DerivePeriod(kind, request, today);
        VoucherDateWindow.Assert(derived.Voucher.VoucherDate, (Concept)derived.Voucher.Concept, today);
        return derived;
    }

    private DerivedInvoice DeriveNote(NoteInput note, IReadOnlyList<WsfeVoucherInfo> originals)
    {
        var today = FiscalClock.Today(time);
        var derived = note.Lines is null ? NoteDerivation.DeriveFull(originals[0], note, today) : NoteDerivation.DerivePartial(originals, note, today);
        VoucherDateWindow.Assert(derived.Voucher.VoucherDate, (Concept)derived.Voucher.Concept, today);
        return derived;
    }

    private async Task<IReadOnlyList<WsfeVoucherInfo>> ReadOriginalsAsync(IReadOnlyList<VoucherCoordinates> targets, string? representedTaxId, bool forceRefresh, CancellationToken cancellationToken)
    {
        var originals = new List<WsfeVoucherInfo>(targets.Count);
        for (var index = 0; index < targets.Count; index++)
        {
            var target = targets[index];
            var field = targets.Count == 1 ? "input.for" : $"input.for[{index}]";
            var found = await wsfe.QueryVoucherAsync(target.SalesPoint, (int)target.VoucherType, target.Number, Represented(representedTaxId), forceRefresh, cancellationToken).ConfigureAwait(false)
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
