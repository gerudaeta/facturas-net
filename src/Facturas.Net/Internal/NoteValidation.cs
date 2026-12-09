using System.Globalization;

namespace Facturas.Net.Internal;

/// <summary>
/// Input de una nota ya validado y copiado (<c>assertCreditNoteInput</c> del SDK original): las listas son del SDK, así que el llamador puede
/// mutar las suyas sin que la reserva ni la huella cambien.
/// </summary>
/// <param name="Kind">Crédito o débito.</param>
/// <param name="For">Originales, en el orden pedido.</param>
/// <param name="SalesPoint">Punto de venta propio de la nota.</param>
/// <param name="Date">Fecha de la nota.</param>
/// <param name="To">Condición del receptor, si el original no la informa.</param>
/// <param name="Taxes">Tributos.</param>
/// <param name="OptionalFields">Campos opcionales.</param>
/// <param name="Lines">Ítems o importes revisados; <see langword="null"/> en una nota total.</param>
/// <param name="Fce">Datos FCE de la nota.</param>
internal sealed record NoteInput(
    StoreOperation Kind,
    IReadOnlyList<VoucherCoordinates> For,
    int? SalesPoint,
    DateOnly? Date,
    ReceiverVatCondition? To,
    IReadOnlyList<Tribute>? Taxes,
    IReadOnlyList<WsfeOptionalField>? OptionalFields,
    NoteLines? Lines,
    FceOptions? Fce = null)
{
    /// <summary>Nota de crédito (si no, de débito).</summary>
    internal bool IsCredit => Kind == StoreOperation.CreditNote;
}

/// <summary>Validación pura del input de una nota, con los códigos, campos, mensajes y orden del SDK original.</summary>
internal static class NoteValidation
{
    private const int MaxSalesPoint = 99_999;
    private const int MaxVoucherType = 999;
    private const long MaxVoucherNumber = 99_999_999;
    private const string InputFor = "input.for";
    private const string Wording = "issueCreditNote";

    private static readonly HashSet<VoucherType> _invoicesAndDebits =
    [
        VoucherType.InvoiceA, VoucherType.DebitNoteA, VoucherType.InvoiceB, VoucherType.DebitNoteB, VoucherType.InvoiceC, VoucherType.DebitNoteC,
        VoucherType.InvoiceARetentionLegend, VoucherType.DebitNoteARetentionLegend,
        VoucherType.FceInvoiceA, VoucherType.FceDebitNoteA, VoucherType.FceInvoiceB, VoucherType.FceDebitNoteB, VoucherType.FceInvoiceC, VoucherType.FceDebitNoteC,
    ];

    private static readonly HashSet<VoucherType> _ordinaryCreditNotes = [VoucherType.CreditNoteA, VoucherType.CreditNoteB, VoucherType.CreditNoteC];

    /// <summary>Mensaje de las validaciones de nota que no tienen campo: <c>issueCreditNote cannot proceed: {reason}.</c> (también para débito, como el original).</summary>
    internal static ArcaValidationException Invalid(string reason) =>
        new(ArcaValidationCodes.InvalidValue, $"{Wording} cannot proceed: {reason}.");

    /// <summary>Valida y copia una nota de crédito.</summary>
    /// <exception cref="ArcaValidationException">El input es inválido.</exception>
    internal static NoteInput Validate(CreditNoteRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Build(StoreOperation.CreditNote, request.For, request.Mode, request.SalesPoint, request.Date, request.To, request.Taxes, request.OptionalFields, request.Fce);
    }

    /// <summary>Valida y copia una nota de débito.</summary>
    /// <exception cref="ArcaValidationException">El input es inválido.</exception>
    internal static NoteInput Validate(DebitNoteRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Build(StoreOperation.DebitNote, request.For, request.Mode, request.SalesPoint, request.Date, request.To, request.Taxes, request.OptionalFields, request.Fce);
    }

    /// <summary>
    /// Reglas de asociación de las notas FCE (<c>validateFceAssociations</c>), antes de cualquier consulta: con WSMTXCA o sin anulación hay un único original, y sin
    /// anulación ese original es la factura FCE. Varios originales FCE solo valen para anular por WSFE.
    /// </summary>
    /// <exception cref="ArcaValidationException">La nota no cumple las reglas; campo <c>input.for</c> o <c>input.for.voucherType</c>.</exception>
    internal static void ValidateFceAssociations(NoteInput note, IssuanceService service)
    {
        if (!note.For.Any(target => VoucherFamilies.Of((int)target.VoucherType).IsFce))
        {
            return;
        }

        var nonAnnulment = FceFields.Annulment(note.Fce, note.OptionalFields) == false;
        var wsmtxca = service == IssuanceService.Wsmtxca;
        if ((wsmtxca || nonAnnulment) && note.For.Count != 1)
        {
            throw new ArcaValidationException(
                ArcaValidationCodes.InvalidValue,
                wsmtxca ? "WSMTXCA FCE notes require exactly one associated original." : "Non-annulment FCE notes require exactly one associated invoice.",
                InputFor,
                "one FCE original");
        }

        var target = note.For[0];
        if (nonAnnulment && target.VoucherType != VoucherFamilies.Of((int)target.VoucherType).Invoice)
        {
            throw new ArcaValidationException(
                ArcaValidationCodes.InvalidValue,
                "Non-annulment FCE notes must be associated to an FCE invoice.",
                $"{InputFor}.voucherType",
                "an FCE invoice type");
        }
    }

    private static NoteInput Build(
        StoreOperation kind,
        IReadOnlyList<VoucherCoordinates> originals,
        NoteMode mode,
        int? salesPoint,
        DateOnly? date,
        ReceiverVatCondition? to,
        IReadOnlyList<Tribute>? taxes,
        IReadOnlyList<WsfeOptionalField>? optionalFields,
        FceOptions? fce)
    {
        ArgumentNullException.ThrowIfNull(mode);
        IssuanceValidation.ValidateTaxes(taxes);
        IssuanceValidation.ValidateOptionalFields(optionalFields);
        FceFields.Validate(fce, optionalFields);
        var targets = Targets(originals, kind);
        if (salesPoint is { } own)
        {
            AssertBound(own, MaxSalesPoint, "salesPoint");
        }

        if (to is { } condition && !Enum.IsDefined(condition))
        {
            throw Invalid("to.condition must be a supported receiver condition");
        }

        var lines = mode switch
        {
            NoteLines partial => CopyLines(partial),
            _ => AssertFull(targets, taxes),
        };
        return new NoteInput(kind, targets, salesPoint, date, to, taxes is null ? null : [.. taxes], optionalFields is null ? null : [.. optionalFields], lines, fce);
    }

    // Una nota total no tiene tributos propios (espeja los del original) ni varios originales (no tiene un único total).
    private static NoteLines? AssertFull(IReadOnlyList<VoucherCoordinates> targets, IReadOnlyList<Tribute>? taxes)
    {
        if (taxes is not null)
        {
            throw new ArcaValidationException(
                ArcaValidationCodes.InvalidValue,
                $"{Wording} takes total only with items; all: true credits the original's own total.",
                "input.total",
                "no total when all is true");
        }

        return targets.Count > 1
            ? throw new ArcaValidationException(
                ArcaValidationCodes.InvalidValue,
                $"{Wording} takes all: true against one original; a full note of several originals has no single total. Pass items or amounts instead.",
                "input.all",
                "one original in for when all is true")
            : null;
    }

    // El llamador conserva sus listas: una mutación posterior no debe llegar a ARCA.
    private static NoteLines CopyLines(NoteLines lines) => lines switch
    {
        NoteLines.ByItems { Items: null } => throw new ArcaValidationException(
            ArcaValidationCodes.InvalidValue,
            $"{Wording} requires items to be a non-empty array of items.",
            "input.items",
            "a non-empty array of items"),
        NoteLines.ByItems items => items with { Items = [.. items.Items] },
        NoteLines.ByAmounts amounts => amounts with { Amounts = amounts.Amounts with { VatRates = amounts.Amounts.VatRates is null ? null : [.. amounts.Amounts.VatRates] } },
        _ => throw ValidationErrors.InvalidValue("mode", "items, amounts or all"),
    };

    private static List<VoucherCoordinates> Targets(IReadOnlyList<VoucherCoordinates>? originals, StoreOperation kind)
    {
        if (originals is null)
        {
            throw new ArcaValidationException(
                ArcaValidationCodes.MissingField,
                $"{Wording} requires for: the coordinates of the authorized invoice the note corrects.",
                InputFor,
                "{ salesPoint, voucherType, number }");
        }

        if (originals.Count == 0)
        {
            throw new ArcaValidationException(
                ArcaValidationCodes.MissingField,
                $"{Wording} requires for to name at least one authorized original.",
                InputFor,
                "a non-empty array of { salesPoint, voucherType, number }");
        }

        var targets = new List<VoucherCoordinates>(originals.Count);
        for (var index = 0; index < originals.Count; index++)
        {
            targets.Add(Target(originals[index], originals.Count == 1 ? "for" : $"for[{index.ToString(CultureInfo.InvariantCulture)}]", kind));
        }

        var seen = new HashSet<VoucherCoordinates>();
        for (var index = 0; index < targets.Count; index++)
        {
            if (!seen.Add(targets[index]))
            {
                throw new ArcaValidationException(
                    ArcaValidationCodes.InvalidValue,
                    $"{Wording} requires each original in for to be unique.",
                    $"input.for[{index.ToString(CultureInfo.InvariantCulture)}]",
                    "unique voucher coordinates");
            }
        }

        return targets;
    }

    private static VoucherCoordinates Target(VoucherCoordinates target, string path, StoreOperation kind)
    {
        AssertBound(target.SalesPoint, MaxSalesPoint, $"{path}.salesPoint");
        AssertBound((int)target.VoucherType, MaxVoucherType, $"{path}.voucherType");
        AssertBound(target.Number, MaxVoucherNumber, $"{path}.number");
        var type = target.VoucherType;
        var debit = kind == StoreOperation.DebitNote;
        if (!(_invoicesAndDebits.Contains(type) || (debit && _ordinaryCreditNotes.Contains(type))))
        {
            throw new ArcaValidationException(
                ArcaValidationCodes.InvalidValue,
                $"{(debit ? "issueDebitNote" : Wording)} requires an authorized original in a supported family in for.voucherType.",
                $"input.{path}.voucherType",
                debit ? "a supported invoice or debit note, or an ordinary credit note (3, 8, 13)" : "a supported invoice or debit note");
        }

        return target;
    }

    private static void AssertBound(long value, long max, string path)
    {
        if (value < 1 || value > max)
        {
            throw new ArcaValidationException(
                ArcaValidationCodes.InvalidValue,
                $"{Wording} requires input.{path} to be an integer from 1 through {max.ToString(CultureInfo.InvariantCulture)}.",
                $"input.{path}");
        }
    }
}
