namespace Facturas.Net.Internal;

// Notas de crédito y de débito E: leen el original una vez, derivan la nota de él y la emiten por el mismo camino que una factura.
internal sealed partial class ExportEngine
{
    private const int MaxOriginalSalesPoint = 99_998;
    private const string NoOriginalMessage = "ARCA has no voucher at for.";

    /// <summary>Emite una nota E: lee el original antes de numerar y de escribir, y la envía con el lock, la reserva y la recuperación de una factura.</summary>
    internal Task<ExportIssueResult> IssueNoteAsync(ExportNoteInput note, IssueOptions? options, CancellationToken cancellationToken)
    {
        ExportDerivation.AssertNoteTarget(note.For.VoucherType, note.IsCredit);
        return RunAsync(
            note.Kind,
            options,
            represented => InputFingerprint.Compute(note, represented),
            async token => (await PrepareNoteAsync(note, options?.RepresentedTaxId, options?.ForceRefresh ?? false, token).ConfigureAwait(false)).Prepared,
            cancellationToken);
    }

    /// <summary>Calcula lo que enviaría una nota E. Lee el original pero no numera ni escribe; las opciones son las de la emisión, sin las que no tienen sentido acá.</summary>
    internal async Task<ExportPreview> PreviewNoteAsync(ExportNoteInput note, LookupOptions? options, CancellationToken cancellationToken)
    {
        options ??= new LookupOptions();
        RequireWsfex(options.Service);
        IssueEngine.ValidateRepresented(options.RepresentedTaxId);
        ExportDerivation.AssertNoteTarget(note.For.VoucherType, note.IsCredit);
        var (original, prepared) = await PrepareNoteAsync(note, options.RepresentedTaxId, options.ForceRefresh, cancellationToken).ConfigureAwait(false);
        return ExportPreviews.From(prepared, [ExportSummaries.From(original)]);
    }

    // Toda la validación del llamador termina acá, antes de leer el número: lee el original, deriva la nota y valida la ventana de fechas.
    private async Task<(WsfexVoucherInfo Original, ExportPrepared Prepared)> PrepareNoteAsync(ExportNoteInput note, string? representedTaxId, bool forceRefresh, CancellationToken cancellationToken)
    {
        IssueEngine.AssertBound(note.For.SalesPoint, MaxOriginalSalesPoint, "for.salesPoint");
        IssueEngine.AssertBound(note.For.Number, MaxVoucherNumber, "for.number");
        var original = await wsfex.LookupVoucherAsync(note.For.SalesPoint, (int)note.For.VoucherType, note.For.Number, IssueEngine.Represented(representedTaxId), forceRefresh, cancellationToken).ConfigureAwait(false)
            ?? throw new ArcaValidationException(ArcaValidationCodes.InvalidValue, NoOriginalMessage, "for", "an authorized export voucher");
        var today = FiscalClock.Today(time);
        var prepared = ExportDerivation.DeriveNote(original, note, today);
        ExportDerivation.AssertWindow(prepared.Voucher, today);
        return (original, prepared);
    }
}
