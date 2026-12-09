namespace Facturas.Net.Internal;

/// <summary>Terna de tipos de una familia y una clase: factura, nota de débito y nota de crédito (los índices 0, 1 y 2 de <c>FAMILIES</c> del SDK original).</summary>
/// <param name="Family">Familia.</param>
/// <param name="Invoice">Tipo de la factura.</param>
/// <param name="Debit">Tipo de la nota de débito.</param>
/// <param name="Credit">Tipo de la nota de crédito.</param>
/// <param name="Class">Clase.</param>
internal sealed record VoucherTriad(InvoiceFamily Family, VoucherType Invoice, VoucherType Debit, VoucherType Credit, VoucherClass Class)
{
    /// <summary>Es de la familia FCE.</summary>
    internal bool IsFce => Family == InvoiceFamily.Fce;

    /// <summary>El tipo pertenece a la terna.</summary>
    internal bool Contains(int type) => type == (int)Invoice || type == (int)Debit || type == (int)Credit;

    /// <summary>Papel del tipo dentro de la terna.</summary>
    internal VoucherKind KindOf(int type) =>
        type == (int)Invoice ? VoucherKind.Invoice : type == (int)Debit ? VoucherKind.DebitNote : VoucherKind.CreditNote;
}

/// <summary>Las ternas de tipos que el SDK emite, compartidas por las notas, la ventana de fechas y <see cref="VoucherTypeInfo"/>.</summary>
internal static class VoucherFamilies
{
    private static readonly VoucherTriad[] _triads =
    [
        new(InvoiceFamily.Ordinary, VoucherType.InvoiceA, VoucherType.DebitNoteA, VoucherType.CreditNoteA, VoucherClass.A),
        new(InvoiceFamily.Ordinary, VoucherType.InvoiceB, VoucherType.DebitNoteB, VoucherType.CreditNoteB, VoucherClass.B),
        new(InvoiceFamily.Ordinary, VoucherType.InvoiceC, VoucherType.DebitNoteC, VoucherType.CreditNoteC, VoucherClass.C),
        new(InvoiceFamily.RetentionLegend, VoucherType.InvoiceARetentionLegend, VoucherType.DebitNoteARetentionLegend, VoucherType.CreditNoteARetentionLegend, VoucherClass.A),
        new(InvoiceFamily.Fce, VoucherType.FceInvoiceA, VoucherType.FceDebitNoteA, VoucherType.FceCreditNoteA, VoucherClass.A),
        new(InvoiceFamily.Fce, VoucherType.FceInvoiceB, VoucherType.FceDebitNoteB, VoucherType.FceCreditNoteB, VoucherClass.B),
        new(InvoiceFamily.Fce, VoucherType.FceInvoiceC, VoucherType.FceDebitNoteC, VoucherType.FceCreditNoteC, VoucherClass.C),
    ];

    /// <summary>La terna del tipo, o <see langword="null"/> si el SDK no lo emite (por ejemplo, los de exportación).</summary>
    internal static VoucherTriad? Find(int voucherType) => _triads.FirstOrDefault(triad => triad.Contains(voucherType));

    /// <summary>La terna del tipo.</summary>
    /// <exception cref="ArcaValidationException">El SDK no emite ese tipo; campo <c>voucherType</c>.</exception>
    internal static VoucherTriad Of(int voucherType) =>
        Find(voucherType) ?? throw new ArcaValidationException(
            ArcaValidationCodes.InvalidValue, "Unsupported invoice or note type.", "voucherType", "an invoice or note type the SDK issues");

    /// <summary>La terna FCE de una clase, para derivar el tipo de la factura.</summary>
    internal static VoucherTriad OfFce(VoucherClass voucherClass) => _triads.First(triad => triad.IsFce && triad.Class == voucherClass);
}
