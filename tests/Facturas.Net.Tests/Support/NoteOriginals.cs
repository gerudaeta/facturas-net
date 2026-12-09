using Facturas.Net.Internal;

namespace Facturas.Net.Tests.Support;

/// <summary>Originales de una nota tal como los devolvería <c>FECompConsultar</c>, derivados de un <see cref="IssueRequest"/> (el equivalente del helper <c>original()</c> del SDK original).</summary>
internal static class NoteOriginals
{
    internal static readonly DateOnly OriginalDate = new(2026, 9, 4);
    internal static readonly DateOnly NoteDay = new(2026, 9, 5);

    /// <summary>Receptor consumidor final, responsable inscripto: factura B con IVA 21 %, 10,5 %, exento y no gravado.</summary>
    internal static WsfeVoucherInfo Invoice() => From(new IssueRequest
    {
        Issuer = IssuerCondition.RegisteredTaxpayer,
        SalesPoint = 1,
        Date = OriginalDate,
        To = Receiver.FinalConsumer(),
        Items =
        [
            LineItem.NetWithVat(10_000, VatRate.TwentyOne),
            LineItem.NetWithVat(10_000, VatRate.TenAndHalf),
            LineItem.NetWithVat(200, VatRate.Exempt),
            LineItem.NetWithVat(300, VatRate.Untaxed),
        ],
    });

    /// <summary>Factura A: responsable inscripto a responsable inscripto, neto 100 al 21 %.</summary>
    internal static WsfeVoucherInfo ClassA() => From(new IssueRequest
    {
        Issuer = IssuerCondition.RegisteredTaxpayer,
        SalesPoint = 1,
        Date = OriginalDate,
        To = Receiver.Registered(RegisteredCondition.RegisteredTaxpayer, 20_123_456_789),
        Items = [LineItem.NetWithVat(10_000, VatRate.TwentyOne)],
    });

    /// <summary>Factura C: monotributo a consumidor final, 1,00.</summary>
    internal static WsfeVoucherInfo ClassC() => From(new IssueRequest
    {
        Issuer = IssuerCondition.Monotributo,
        SalesPoint = 1,
        Date = OriginalDate,
        To = Receiver.FinalConsumer(),
        Items = [LineItem.Plain(100)],
    });

    /// <summary>La consulta de <paramref name="request"/> ya autorizado, con el número, el CAE y su vencimiento de los fixtures.</summary>
    internal static WsfeVoucherInfo From(IssueRequest request, long number = 1, string cae = "74123456789012", DateOnly? caeExpiry = null)
    {
        var v = WsfeDerivation.Derive(request, OriginalDate).Voucher;
        return new WsfeVoucherInfo(
            number,
            v.VoucherDate,
            v.SalesPoint,
            v.VoucherType,
            v.Concept,
            v.DocumentType,
            v.DocumentNumber.ToString(System.Globalization.CultureInfo.InvariantCulture),
            v.ReceiverVatConditionId,
            v.TotalAmount,
            v.NonTaxableAmount,
            v.NetAmount,
            v.ExemptAmount,
            v.TaxAmount,
            v.VatAmount,
            v.CurrencyId,
            v.ExchangeRate,
            WsfeResult.Approved,
            cae,
            caeExpiry ?? new DateOnly(2026, 9, 14),
            v.ServiceStartDate,
            v.ServiceEndDate,
            v.PaymentDueDate,
            v.VatRates,
            v.Taxes,
            v.AssociatedVouchers,
            v.AssociatedPeriod,
            v.SameCurrencyForeignCancellation,
            v.OptionalFields,
            v.Buyers,
            v.Activities);
    }
}
