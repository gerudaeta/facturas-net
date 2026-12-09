using System.Globalization;

namespace Facturas.Net.Internal;

/// <summary>
/// Derivación pura (sin I/O) de una nota a partir de los originales ya consultados (<c>deriveWsfeFullCreditNote</c>, <c>deriveWsfePartialCreditNote</c>
/// y <c>preparePeriodNote</c> del SDK original), con las validaciones en el mismo orden. Todo lo que no son importes viene de los originales.
/// </summary>
internal static class NoteDerivation
{
    private const string Associated = "associatedPeriod";

    // Ternas de tipos de una familia: factura, nota de débito y nota de crédito (el índice 0, 1 y 2 del original).
    private static readonly Triad[] _triads =
    [
        new(VoucherType.InvoiceA, VoucherType.DebitNoteA, VoucherType.CreditNoteA, VoucherClass.A, Fce: false),
        new(VoucherType.InvoiceB, VoucherType.DebitNoteB, VoucherType.CreditNoteB, VoucherClass.B, Fce: false),
        new(VoucherType.InvoiceC, VoucherType.DebitNoteC, VoucherType.CreditNoteC, VoucherClass.C, Fce: false),
        new(VoucherType.InvoiceARetentionLegend, VoucherType.DebitNoteARetentionLegend, VoucherType.CreditNoteARetentionLegend, VoucherClass.A, Fce: false),
        new(VoucherType.FceInvoiceA, VoucherType.FceDebitNoteA, VoucherType.FceCreditNoteA, VoucherClass.A, Fce: true),
        new(VoucherType.FceInvoiceB, VoucherType.FceDebitNoteB, VoucherType.FceCreditNoteB, VoucherClass.B, Fce: true),
        new(VoucherType.FceInvoiceC, VoucherType.FceDebitNoteC, VoucherType.FceCreditNoteC, VoucherClass.C, Fce: true),
    ];

    private static readonly HashSet<int> _ordinaryCreditNotes = [(int)VoucherType.CreditNoteA, (int)VoucherType.CreditNoteB, (int)VoucherType.CreditNoteC];

    private sealed record Triad(VoucherType Invoice, VoucherType Debit, VoucherType Credit, VoucherClass Class, bool Fce)
    {
        internal bool Contains(int type) => type == (int)Invoice || type == (int)Debit || type == (int)Credit;
    }

    /// <summary>Lo que cada original aporta a la nota: todo lo heredado, y su propia asociación (que no se compara entre originales).</summary>
    private sealed record Header(
        int SalesPoint,
        int VoucherType,
        int Concept,
        int DocumentType,
        long DocumentNumber,
        int ReceiverVatConditionId,
        string CurrencyId,
        bool? SameCurrencyForeignCancellation,
        IReadOnlyList<WsfeBuyer>? Buyers,
        IReadOnlyList<WsfeActivity>? Activities,
        IReadOnlyList<WsfeOptionalField>? OptionalFields,
        decimal ExchangeRate,
        DateOnly VoucherDate,
        DateOnly? ServiceStartDate,
        DateOnly? ServiceEndDate,
        DateOnly? PaymentDueDate,
        WsfeAssociatedVoucher Association)
    {
        // Los campos que debe compartir todo original, con los nombres del SDK original y en su orden: el primero que difiere es el que se informa.
        internal IEnumerable<(string Name, string Value)> Inherited()
        {
            yield return (nameof(SalesPoint), Render(SalesPoint));
            yield return (nameof(VoucherType), Render(VoucherType));
            yield return (nameof(Concept), Render(Concept));
            yield return (nameof(DocumentType), Render(DocumentType));
            yield return (nameof(DocumentNumber), Render(DocumentNumber));
            yield return (nameof(ReceiverVatConditionId), Render(ReceiverVatConditionId));
            yield return (nameof(CurrencyId), Render(CurrencyId));
            yield return (nameof(SameCurrencyForeignCancellation), Render(SameCurrencyForeignCancellation));
            yield return (nameof(Buyers), Render(Buyers));
            yield return (nameof(Activities), Render(Activities));
            yield return (nameof(OptionalFields), Render(OptionalFields));
            yield return (nameof(ExchangeRate), Render(ExchangeRate));
            yield return (nameof(VoucherDate), Render(VoucherDate));
            yield return (nameof(ServiceStartDate), Render(ServiceStartDate));
            yield return (nameof(ServiceEndDate), Render(ServiceEndDate));
            yield return (nameof(PaymentDueDate), Render(PaymentDueDate));
        }

        private static string Render(object? value) => value switch
        {
            null => string.Empty,
            string text => text,
            IFormattable number => number.ToString(null, CultureInfo.InvariantCulture),
            System.Collections.IEnumerable items => string.Join('|', items.Cast<object?>().Select(Render)),
            _ => value.ToString() ?? string.Empty,
        };
    }

    private sealed record Prepared(int VoucherType, VoucherClass Class, Header Header, IReadOnlyList<WsfeAssociatedVoucher> Associations);

    /// <summary>Nota total: espeja la cabecera de importes, las alícuotas y los tributos del único original, sin recalcular.</summary>
    /// <exception cref="ArcaValidationException">El original o el input no permiten derivar la nota.</exception>
    internal static DerivedInvoice DeriveFull(WsfeVoucherInfo original, NoteInput note, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(note);
        if (!note.IsCredit)
        {
            throw new ArcaInvariantException("Only a credit note can mirror its original.");
        }

        var prepared = Prepare([original], note, today);
        var total = Required(original.TotalAmount, nameof(WsfeVoucherInfo.TotalAmount));
        var voucher = Compose(
            prepared,
            note,
            total,
            Required(original.NetAmount, nameof(WsfeVoucherInfo.NetAmount)),
            Required(original.VatAmount, nameof(WsfeVoucherInfo.VatAmount)),
            Required(original.NonTaxableAmount, nameof(WsfeVoucherInfo.NonTaxableAmount)),
            Required(original.ExemptAmount, nameof(WsfeVoucherInfo.ExemptAmount)),
            Required(original.TaxAmount, nameof(WsfeVoucherInfo.TaxAmount)),
            original.VatRates?.ToList(),
            original.Taxes?.ToList());
        return Finish(voucher, prepared.Class, new IssueAmounts(total, total, 0));
    }

    /// <summary>Nota parcial por ítems o importes revisados, con el mismo cálculo de importes que una factura y el tope del original en las de crédito.</summary>
    /// <exception cref="ArcaValidationException">El original o el input no permiten derivar la nota.</exception>
    internal static DerivedInvoice DerivePartial(IReadOnlyList<WsfeVoucherInfo> originals, NoteInput note, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(originals);
        ArgumentNullException.ThrowIfNull(note);
        var lines = note.Lines ?? throw ValidationErrors.InvalidValue("items", "items or amounts to credit chosen lines");
        var requested = lines switch
        {
            NoteLines.ByItems items => items.Total,
            NoteLines.ByAmounts amounts => amounts.Total,
            _ => null,
        };

        // El total pedido son centavos como cualquier importe: se valida antes de leer los originales.
        if (requested is { } asserted)
        {
            ArcaDecimal.AssertAmount(asserted, "total");
        }

        var prepared = Prepare(originals, note, today);
        var bare = lines is NoteLines.ByAmounts reviewed
            ? WsfeAmounts.Reviewed(reviewed.Amounts)
            : WsfeAmounts.Calculate(prepared.Class, ((NoteLines.ByItems)lines).Items, requested is { } total ? total - IssuanceValidation.TributeTotal(note.Taxes) : null);

        // El tope es la suma de los totales de todos los originales.
        Int128 originalTotal = 0;
        foreach (var original in originals)
        {
            originalTotal += Required(original.TotalAmount, nameof(WsfeVoucherInfo.TotalAmount));
        }

        var ceiling = originals.Count == 1 ? "the original" : "the sum of the originals";
        if (note.IsCredit && (requested ?? bare.Amounts.SentTotal) > originalTotal)
        {
            throw NoteValidation.Invalid($"the note total is greater than {ceiling}; the SDK does not track earlier notes against an original");
        }

        var header = WsfeAmounts.WithTaxes(bare, note.Taxes, lines is NoteLines.ByAmounts ? requested : null);
        if (note.IsCredit && header.Total > originalTotal)
        {
            throw NoteValidation.Invalid($"the note total is greater than {ceiling}");
        }

        var voucher = Compose(
            prepared,
            note,
            header.Total,
            header.Net,
            header.Vat,
            header.Untaxed,
            header.Exempt,
            header.Tax,
            header.VatRates.ToList(),
            note.Taxes?.Select(t => new WsfeTax(t.Id, t.Description, t.Base, t.Rate, t.Amount)).ToList());
        return Finish(voucher, prepared.Class, header.Amounts);
    }

    /// <summary>Nota por período (<c>preparePeriodNote</c>): se deriva como una factura y cambia el tipo; no consulta ni asocia ningún original.</summary>
    /// <exception cref="ArcaValidationException">El período o la factura son inválidos.</exception>
    internal static DerivedInvoice DerivePeriod(StoreOperation kind, PeriodNoteRequest note, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(note);
        ArgumentNullException.ThrowIfNull(note.Invoice);
        ArgumentNullException.ThrowIfNull(note.Period);
        var period = note.Period;
        if (period.From > period.To)
        {
            throw new ArcaValidationException(ArcaValidationCodes.InvalidValue, "Associated period starts after its end", Associated);
        }

        // TODO(Fase 9): el original deriva primero la factura (sus errores ganan) y recién después rechaza la familia FCE.
        if (note.Invoice.Family == InvoiceFamily.Fce)
        {
            throw new ArcaValidationException(ArcaValidationCodes.InvalidValue, "FCE notes require an associated invoice", Associated);
        }

        var invoice = WsfeDerivation.Derive(note.Invoice, today);
        var triad = FamilyOf(invoice.Voucher.VoucherType);
        var voucher = invoice.Voucher with
        {
            VoucherType = (int)(kind == StoreOperation.CreditNote ? triad.Credit : triad.Debit),
            AssociatedPeriod = new WsfePeriod(period.From, period.To),
        };
        return Finish(voucher, invoice.VoucherClass, invoice.Amounts);
    }

    private static DerivedInvoice Finish(WsfeVoucher voucher, VoucherClass voucherClass, IssueAmounts amounts)
    {
        WsfeVoucherValidator.Validate(voucher);
        WsfeDerivation.ValidateFiscalHeader(voucher, voucherClass);
        return new DerivedInvoice(voucher, voucherClass, amounts);
    }

    private static WsfeVoucher Compose(
        Prepared prepared,
        NoteInput note,
        long total,
        long net,
        long vat,
        long untaxed,
        long exempt,
        long tax,
        List<WsfeVatRate>? vatRates,
        List<WsfeTax>? taxes)
    {
        var h = prepared.Header;
        return new WsfeVoucher
        {
            SalesPoint = h.SalesPoint,
            VoucherType = h.VoucherType,
            Concept = h.Concept,
            DocumentType = h.DocumentType,
            DocumentNumber = h.DocumentNumber,
            VoucherNumber = 0,
            VoucherDate = h.VoucherDate,
            TotalAmount = total,
            NonTaxableAmount = untaxed,
            NetAmount = net,
            ExemptAmount = exempt,
            TaxAmount = tax,
            VatAmount = vat,
            CurrencyId = h.CurrencyId,
            ReceiverVatConditionId = h.ReceiverVatConditionId,
            ExchangeRate = h.ExchangeRate,
            SameCurrencyForeignCancellation = h.SameCurrencyForeignCancellation,
            ServiceStartDate = h.ServiceStartDate,
            ServiceEndDate = h.ServiceEndDate,
            PaymentDueDate = h.PaymentDueDate,
            AssociatedVouchers = prepared.Associations,
            Taxes = taxes,
            VatRates = vatRates,
            OptionalFields = note.OptionalFields?.ToList(),
            Buyers = h.Buyers?.ToList(),
            Activities = h.Activities?.ToList(),
        };
    }

    // Cada original deriva su propia cabecera y deben salir idénticas: la nota tiene un único valor por cada campo heredado. Solo las asociaciones se acumulan.
    private static Prepared Prepare(IReadOnlyList<WsfeVoucherInfo> originals, NoteInput note, DateOnly today)
    {
        var derived = originals.Select(original => PrepareOne(original, note, today)).ToList();
        if (derived.Count == 0)
        {
            throw NoteValidation.Invalid("for must name at least one original");
        }

        var first = derived[0];
        foreach (var other in derived.Skip(1))
        {
            foreach (var ((name, left), (_, right)) in first.Header.Inherited().Zip(other.Header.Inherited()))
            {
                if (left != right)
                {
                    throw NoteValidation.Invalid($"the originals disagree on {char.ToLowerInvariant(name[0])}{name[1..]}, which the note inherits from them");
                }
            }
        }

        return first with { Associations = [.. derived.Select(d => d.Header.Association)] };
    }

    private static Prepared PrepareOne(WsfeVoucherInfo original, NoteInput note, DateOnly today)
    {
        AssertExtensions(original);
        var type = original.VoucherType ?? 0;
        var triad = FamilyOf(type);
        if (type == (int)triad.Credit && !(!note.IsCredit && _ordinaryCreditNotes.Contains(type)))
        {
            throw NoteValidation.Invalid("original must be an invoice or debit note");
        }

        if (triad.Fce)
        {
            // TODO(Fase 9): la familia FCE (anulación, opcional 22, CUIT en CbtesAsoc) llega con sus notas.
            throw ValidationErrors.InvalidValue("input.for.voucherType", "an ordinary or retention-legend invoice or debit note (FCE notes are not supported yet)");
        }

        var noteType = (int)(note.IsCredit ? triad.Credit : triad.Debit);
        if (original.Result is not (WsfeResult.Approved or WsfeResult.ApprovedWithObservations) || string.IsNullOrWhiteSpace(original.Cae) || original.CaeExpiry is null)
        {
            throw NoteValidation.Invalid("original is not authorized");
        }

        var voucherDate = note.Date ?? today;
        var originalDate = Required(original.VoucherDate, nameof(WsfeVoucherInfo.VoucherDate));
        if (originalDate > voucherDate && (originalDate.Year, originalDate.Month) != (voucherDate.Year, voucherDate.Month))
        {
            throw NoteValidation.Invalid("original date is later than the note and outside its month (10210)");
        }

        var salesPoint = Required(original.SalesPoint, nameof(WsfeVoucherInfo.SalesPoint));
        var concept = Required(original.Concept, nameof(WsfeVoucherInfo.Concept));
        var (documentType, documentNumber) = ReceiverDocument(original);
        var header = new Header(
            note.SalesPoint ?? salesPoint,
            noteType,
            concept,
            documentType,
            documentNumber,
            ReceiverCondition(original, note),
            Required(original.CurrencyId, nameof(WsfeVoucherInfo.CurrencyId)),
            original.SameCurrencyForeignCancellation,
            original.Buyers,
            original.Activities,
            note.OptionalFields,
            Required(original.ExchangeRate, nameof(WsfeVoucherInfo.ExchangeRate)),
            voucherDate,
            null,
            null,
            null,
            new WsfeAssociatedVoucher(type, salesPoint, original.VoucherNumber, null, originalDate));
        return new Prepared(noteType, triad.Class, WithServiceDates(original, header), [header.Association]);
    }

    private static Header WithServiceDates(WsfeVoucherInfo original, Header header)
    {
        if (header.Concept is not ((int)Facturas.Net.Concept.Services or (int)Facturas.Net.Concept.ProductsAndServices))
        {
            return header;
        }

        var start = Required(original.ServiceStartDate, nameof(WsfeVoucherInfo.ServiceStartDate));
        var end = Required(original.ServiceEndDate, nameof(WsfeVoucherInfo.ServiceEndDate));
        var due = Required(original.PaymentDueDate, nameof(WsfeVoucherInfo.PaymentDueDate));

        // El vencimiento nunca puede ser anterior a la fecha de la nota.
        return header with { ServiceStartDate = start, ServiceEndDate = end, PaymentDueDate = due < header.VoucherDate ? header.VoucherDate : due };
    }

    // WSMTXCA omite el documento de un receptor sin identificar, o repite parte del 99/0 de ARCA: un original sin ambos campos o con 99/0 es ese receptor.
    private static (int Type, long Number) ReceiverDocument(WsfeVoucherInfo original)
    {
        var unidentifiedType = original.DocumentType is null or (int)Facturas.Net.DocumentType.FinalConsumer;
        var unidentifiedNumber = original.DocumentNumber is null || original.DocumentNumber == "0";
        if (unidentifiedType && unidentifiedNumber)
        {
            return ((int)Facturas.Net.DocumentType.FinalConsumer, 0);
        }

        var type = Required(original.DocumentType, nameof(WsfeVoucherInfo.DocumentType));
        var text = original.DocumentNumber ?? throw MissingOriginalField(nameof(WsfeVoucherInfo.DocumentNumber));
        return long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            ? (type, number)
            : throw MissingOriginalField(nameof(WsfeVoucherInfo.DocumentNumber));
    }

    // La condición que informa el original manda; la del llamador solo la reemplaza si ARCA no la informó (comprobantes anteriores al campo).
    private static int ReceiverCondition(WsfeVoucherInfo original, NoteInput note)
    {
        var supplied = note.To is { } condition ? (int)condition : (int?)null;
        if (original.ReceiverVatConditionId is not { } reported)
        {
            return supplied ?? throw NoteValidation.Invalid("original is missing receiverVatConditionId; pass to.condition with the receiver's condition");
        }

        return supplied is { } given && given != reported
            ? throw NoteValidation.Invalid($"to.condition ({given.ToString(CultureInfo.InvariantCulture)}) does not match the original's receiver condition ({reported.ToString(CultureInfo.InvariantCulture)})")
            : reported;
    }

    private static void AssertExtensions(WsfeVoucherInfo original)
    {
        foreach (var field in OriginalExtensions.All.Where(field => original.Undecoded?.Contains(field) == true))
        {
            throw NoteValidation.Invalid($"original {field} could not be decoded");
        }

        try
        {
            IssuanceValidation.ValidateTaxes(original.Taxes?.Select(t => new Tribute(t.Id, t.BaseAmount, t.Rate, t.Amount) { Description = t.Description }).ToList());
            IssuanceValidation.ValidateOptionalFields(original.OptionalFields);
            IssuanceValidation.ValidateBuyers(original.Buyers);
            IssuanceValidation.ValidateActivities(original.Activities);
        }
        catch (ArcaValidationException)
        {
            throw NoteValidation.Invalid("original extension fields are incomplete or malformed");
        }
    }

    private static Triad FamilyOf(int voucherType) =>
        _triads.FirstOrDefault(triad => triad.Contains(voucherType))
        ?? throw new ArcaValidationException(ArcaValidationCodes.InvalidValue, "Unsupported invoice or note type.", "voucherType", "an invoice or note type the SDK issues");

    private static ArcaValidationException MissingOriginalField(string field) => NoteValidation.Invalid($"original is missing {char.ToLowerInvariant(field[0])}{field[1..]}");

    private static long Required(long? value, string field) => value ?? throw MissingOriginalField(field);

    private static int Required(int? value, string field) => value ?? throw MissingOriginalField(field);

    private static decimal Required(decimal? value, string field) => value ?? throw MissingOriginalField(field);

    private static DateOnly Required(DateOnly? value, string field) => value ?? throw MissingOriginalField(field);

    private static string Required(string? value, string field) => value ?? throw MissingOriginalField(field);
}
