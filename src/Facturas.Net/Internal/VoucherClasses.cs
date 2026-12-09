namespace Facturas.Net.Internal;

/// <summary>Clase (A, B o C) de un tipo de comprobante WSFE, para reconstruir el resultado de una reserva guardada.</summary>
internal static class VoucherClasses
{
    private const string InvalidReservation = "Invalid ARCA reservation record; preserve it for reconciliation.";

    /// <summary>Clase del tipo de comprobante.</summary>
    /// <exception cref="ArcaConfigurationException">El tipo no es uno que el SDK emita por WSFE.</exception>
    internal static VoucherClass Of(int voucherType) => (VoucherType)voucherType switch
    {
        VoucherType.InvoiceA or VoucherType.DebitNoteA or VoucherType.CreditNoteA
            or VoucherType.InvoiceARetentionLegend or VoucherType.DebitNoteARetentionLegend or VoucherType.CreditNoteARetentionLegend
            or VoucherType.FceInvoiceA or VoucherType.FceDebitNoteA or VoucherType.FceCreditNoteA => VoucherClass.A,
        VoucherType.InvoiceB or VoucherType.DebitNoteB or VoucherType.CreditNoteB
            or VoucherType.FceInvoiceB or VoucherType.FceDebitNoteB or VoucherType.FceCreditNoteB => VoucherClass.B,
        VoucherType.InvoiceC or VoucherType.DebitNoteC or VoucherType.CreditNoteC
            or VoucherType.FceInvoiceC or VoucherType.FceDebitNoteC or VoucherType.FceCreditNoteC => VoucherClass.C,
        _ => throw new ArcaConfigurationException(InvalidReservation),
    };
}
