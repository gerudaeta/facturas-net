using Facturas.Net.Internal;

namespace Facturas.Net;

/// <summary>Papel de un tipo de comprobante dentro de su familia.</summary>
public enum VoucherKind
{
    /// <summary>Factura.</summary>
    Invoice = 0,

    /// <summary>Nota de débito.</summary>
    DebitNote = 1,

    /// <summary>Nota de crédito.</summary>
    CreditNote = 2,
}

/// <summary>Qué es un tipo de comprobante que el SDK emite: su familia, su clase y si es factura, nota de débito o nota de crédito.</summary>
/// <param name="Family">Familia (ordinaria, con leyenda de retención o FCE).</param>
/// <param name="Class">Clase A, B o C.</param>
/// <param name="Kind">Factura, nota de débito o nota de crédito.</param>
public sealed record VoucherTypeInfo(InvoiceFamily Family, VoucherClass Class, VoucherKind Kind)
{
    /// <summary>Describe un tipo de comprobante. Es puro.</summary>
    /// <param name="voucherType">Tipo de comprobante.</param>
    /// <exception cref="ArcaValidationException">El SDK no emite ese tipo por WSFE o WSMTXCA (por ejemplo, los de exportación); campo <c>voucherType</c>.</exception>
    public static VoucherTypeInfo Of(VoucherType voucherType)
    {
        var triad = VoucherFamilies.Of((int)voucherType);
        return new VoucherTypeInfo(triad.Family, triad.Class, triad.KindOf((int)voucherType));
    }
}
