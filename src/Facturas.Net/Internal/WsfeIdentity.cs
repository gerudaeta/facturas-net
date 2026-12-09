using System.Globalization;
using System.Numerics;

namespace Facturas.Net.Internal;

/// <summary>Veredicto de comparar el comprobante enviado con el hallado en ARCA.</summary>
internal enum IdentityVerdict
{
    /// <summary>Coinciden todos los campos comparables y la autorización es explícita.</summary>
    Match,

    /// <summary>Un campo difiere: el comprobante hallado no es el enviado.</summary>
    Conflict,

    /// <summary>Faltan campos para probarlo; la ausencia nunca es prueba.</summary>
    Incomplete,
}

/// <summary>Resultado de <see cref="WsfeIdentity.Match"/>.</summary>
/// <param name="Verdict">Veredicto.</param>
/// <param name="Reason">Qué difiere o qué no se pudo verificar; <see langword="null"/> si coinciden.</param>
internal readonly record struct IdentityMatch(IdentityVerdict Verdict, string? Reason = null);

/// <summary>
/// Compara el comprobante enviado con el consultado (<c>matchWsfeVoucherIdentity</c> del SDK original) y proyecta la evidencia
/// (<c>toVoucherSummary</c>). Prueba consistencia, no autoría: para reintentos se usa una clave de idempotencia.
/// </summary>
internal static class WsfeIdentity
{
    private const long MaxVoucherNumber = 99_999_999;

    // Nombres de campo del SDK original, que aparecen en las razones.
    private const string Number = "number";
    private const string VatRatesField = "vatRates";
    private const string AssociatedVouchersField = "associatedVouchers";

    private static readonly IdentityMatch _match = new(IdentityVerdict.Match);

    /// <summary>Compara <paramref name="sent"/> (con el número <paramref name="number"/>) con lo que ARCA devolvió.</summary>
    internal static IdentityMatch Match(WsfeVoucher sent, long number, WsfeVoucherInfo found)
    {
        ArgumentNullException.ThrowIfNull(sent);
        ArgumentNullException.ThrowIfNull(found);
        var comparison = new Comparison();
        foreach (var check in Checks(comparison, sent, number, found))
        {
            if (check is { } conflict)
            {
                return conflict;
            }
        }

        var details = CompareDetails(sent, found);
        if (details.Verdict == IdentityVerdict.Conflict)
        {
            return details;
        }

        if (details.Verdict == IdentityVerdict.Incomplete)
        {
            comparison.Missing ??= details.Reason;
        }

        comparison.Missing ??= IncompleteAuthorization(sent, found);
        return comparison.Missing is null ? _match : new IdentityMatch(IdentityVerdict.Incomplete, $"Cannot verify {comparison.Missing}");
    }

    // Campos en el orden del original; un conflicto corta, un campo ausente se anota y la búsqueda sigue.
    private static IEnumerable<IdentityMatch?> Checks(Comparison comparison, WsfeVoucher sent, long number, WsfeVoucherInfo found)
    {
        yield return comparison.Compare("voucherType", sent.VoucherType, found.VoucherType);
        yield return comparison.Compare("salesPoint", sent.SalesPoint, found.SalesPoint);
        yield return comparison.Compare(Number, VoucherNumber(number), VoucherNumber(found.VoucherNumber));
        yield return comparison.Compare("date", sent.VoucherDate, found.VoucherDate);
        yield return comparison.Compare("concept", sent.Concept, found.Concept);
        yield return comparison.Compare("documentType", sent.DocumentType, found.DocumentType);
        yield return comparison.Compare("documentNumber", new BigInteger(sent.DocumentNumber), DocumentNumber(found.DocumentNumber));
        yield return comparison.Compare("receiverVatConditionId", sent.ReceiverVatConditionId, found.ReceiverVatConditionId);
        yield return comparison.CompareText("currencyId", sent.CurrencyId, found.CurrencyId);
        yield return comparison.Compare("exchangeRate", sent.ExchangeRate ?? (sent.CurrencyId == Currency.PesoId ? 1m : null), found.ExchangeRate);
        yield return comparison.Compare("totalAmount", sent.TotalAmount, found.TotalAmount);
        yield return comparison.Compare("netAmount", sent.NetAmount, found.NetAmount);
        yield return comparison.Compare("vatAmount", sent.VatAmount, found.VatAmount);
        yield return comparison.Compare("exemptAmount", sent.ExemptAmount, found.ExemptAmount);
        yield return comparison.Compare("nonTaxableAmount", sent.NonTaxableAmount, found.NonTaxableAmount);
        yield return comparison.Compare("taxAmount", sent.TaxAmount, found.TaxAmount);
        if (sent.Concept is (int)Concept.Services or (int)Concept.ProductsAndServices)
        {
            yield return comparison.Compare("serviceStartDate", sent.ServiceStartDate, found.ServiceStartDate);
            yield return comparison.Compare("serviceEndDate", sent.ServiceEndDate, found.ServiceEndDate);
            yield return comparison.Compare("paymentDueDate", sent.PaymentDueDate, found.PaymentDueDate);
        }
        else if (sent.Concept == (int)Concept.Products && sent.PaymentDueDate is not null)
        {
            yield return comparison.Compare("paymentDueDate", sent.PaymentDueDate, found.PaymentDueDate);
        }
    }

    /// <summary>Proyecta la evidencia de una consulta a las unidades del SDK; las listas se copian.</summary>
    internal static VoucherSummary ToSummary(WsfeVoucherInfo found)
    {
        ArgumentNullException.ThrowIfNull(found);
        return new VoucherSummary(found.VoucherNumber)
        {
            SalesPoint = found.SalesPoint,
            VoucherType = found.VoucherType,
            Date = found.VoucherDate,
            Concept = found.Concept,
            DocumentType = found.DocumentType,
            DocumentNumber = found.DocumentNumber,
            ReceiverVatConditionId = found.ReceiverVatConditionId,
            CurrencyId = found.CurrencyId,
            ExchangeRate = found.ExchangeRate,
            TotalAmount = found.TotalAmount,
            NetAmount = found.NetAmount,
            VatAmount = found.VatAmount,
            ExemptAmount = found.ExemptAmount,
            NonTaxableAmount = found.NonTaxableAmount,
            TaxAmount = found.TaxAmount,
            VatRates = found.VatRates is null ? null : [.. found.VatRates],
            ServiceStartDate = found.ServiceStartDate,
            ServiceEndDate = found.ServiceEndDate,
            PaymentDueDate = found.PaymentDueDate,
            Result = found.Result,
            Cae = found.Cae,
            CaeExpiry = found.CaeExpiry,
        };
    }

    // El mapeo de la consulta deja 0 o un valor fuera de rango cuando el número falta o está mal formado: no prueba que haya otro comprobante.
    private static long? VoucherNumber(long value) => value is >= 1 and <= MaxVoucherNumber ? value : null;

    // Solo dígitos: "000" y "0" son el mismo documento.
    private static BigInteger? DocumentNumber(string? value) =>
        !string.IsNullOrEmpty(value) && value.All(char.IsAsciiDigit) ? BigInteger.Parse(value, NumberStyles.None, CultureInfo.InvariantCulture) : null;

    private static string? IncompleteAuthorization(WsfeVoucher sent, WsfeVoucherInfo found)
    {
        // La autorización debe ser explícita aunque todos los campos fiscales coincidan.
        if (sent.Concept is not ((int)Concept.Products or (int)Concept.Services or (int)Concept.ProductsAndServices))
        {
            return "unsupported concept";
        }

        if (found.Result is not (WsfeResult.Approved or WsfeResult.ApprovedWithObservations))
        {
            return "authorized result";
        }

        if (string.IsNullOrWhiteSpace(found.Cae))
        {
            return "cae";
        }

        return found.CaeExpiry is null ? "caeExpiry" : null;
    }

    private static IdentityMatch CompareDetails(WsfeVoucher sent, WsfeVoucherInfo found)
    {
        IdentityMatch? incomplete = null;
        foreach (var result in new[] { CompareVatRates(sent.VatRates ?? [], found.VatRates), CompareAssociations(sent, found), CompareExtensions(sent, found) })
        {
            if (result.Verdict == IdentityVerdict.Conflict)
            {
                return result;
            }

            if (result.Verdict == IdentityVerdict.Incomplete)
            {
                incomplete ??= result;
            }
        }

        return incomplete ?? _match;
    }

    private static IdentityMatch CompareVatRates(IReadOnlyList<WsfeVatRate> expected, IReadOnlyList<WsfeVatRate>? actual)
    {
        if (actual is null)
        {
            return expected.Count == 0 ? _match : Incomplete(VatRatesField);
        }

        if (actual.Count != expected.Count || actual.Select(r => r.Id).Distinct().Count() != actual.Count)
        {
            return Conflict($"{VatRatesField} ids differ from the sent input");
        }

        foreach (var rate in expected)
        {
            if (actual.FirstOrDefault(r => r.Id == rate.Id) is not { } match)
            {
                return Conflict($"{VatRatesField} id {rate.Id} differs from the sent input");
            }

            if (match.BaseAmount != rate.BaseAmount)
            {
                return Conflict($"{VatRatesField}[{rate.Id}].baseAmount differs from the sent input");
            }

            if (match.Amount != rate.Amount)
            {
                return Conflict($"{VatRatesField}[{rate.Id}].amount differs from the sent input");
            }
        }

        return _match;
    }

    private static IdentityMatch CompareAssociations(WsfeVoucher sent, WsfeVoucherInfo found)
    {
        var expected = sent.AssociatedVouchers ?? [];
        if (found.AssociatedVouchers is not { } actual)
        {
            return expected.Count == 0 ? _match : Incomplete(AssociatedVouchersField);
        }

        if (expected.Count != actual.Count)
        {
            return Conflict($"{AssociatedVouchersField} count differs");
        }

        foreach (var association in expected)
        {
            var match = actual.FirstOrDefault(v => v.Type == association.Type && v.SalesPoint == association.SalesPoint && v.Number == association.Number);
            if (match is null)
            {
                return Conflict($"{AssociatedVouchersField} differ from the sent input");
            }

            var metadata = CompareAssociationMetadata(association, match);
            if (metadata.Verdict != IdentityVerdict.Match)
            {
                return metadata;
            }
        }

        return _match;
    }

    private static IdentityMatch CompareAssociationMetadata(WsfeAssociatedVoucher expected, WsfeAssociatedVoucher actual)
    {
        const string taxId = "taxId";
        const string voucherDate = "voucherDate";
        if (expected.TaxId is not null)
        {
            if (actual.TaxId is null)
            {
                return Incomplete($"{AssociatedVouchersField}.{taxId}");
            }

            if (DocumentNumber(expected.TaxId) is not { } left || DocumentNumber(actual.TaxId) is not { } right)
            {
                return Incomplete($"{AssociatedVouchersField}.{taxId}");
            }

            if (left != right)
            {
                return Conflict($"{AssociatedVouchersField}.{taxId} differs");
            }
        }

        if (expected.VoucherDate is { } date)
        {
            if (actual.VoucherDate is not { } other)
            {
                return Incomplete($"{AssociatedVouchersField}.{voucherDate}");
            }

            if (date != other)
            {
                return Conflict($"{AssociatedVouchersField}.{voucherDate} differs");
            }
        }

        return _match;
    }

    private static IdentityMatch CompareExtensions(WsfeVoucher sent, WsfeVoucherInfo found)
    {
        string? missing = null;
        var results = new (string Field, bool Empty, bool Missing, bool Same)[]
        {
            Extension("taxes", sent.Taxes?.Select(t => (t.Id, t.BaseAmount, t.Rate, t.Amount)).ToList(), found.Taxes?.Select(t => (t.Id, t.BaseAmount, t.Rate, t.Amount)).ToList()),
            Extension("optionalFields", sent.OptionalFields?.Select(o => (o.Id, o.Value)).ToList(), found.OptionalFields?.Select(o => (o.Id, o.Value)).ToList()),
            Extension("buyers", sent.Buyers?.Select(b => (b.DocumentType, b.DocumentNumber, b.Percentage)).ToList(), found.Buyers?.Select(b => (b.DocumentType, b.DocumentNumber, b.Percentage)).ToList()),
            Extension("activities", sent.Activities?.Select(a => a.Id).ToList(), found.Activities?.Select(a => a.Id).ToList()),
            Extension("associatedPeriod", Wrap(sent.AssociatedPeriod), Wrap(found.AssociatedPeriod)),
            Extension("sameCurrencyForeignCancellation", Wrap(sent.SameCurrencyForeignCancellation), Wrap(found.SameCurrencyForeignCancellation)),
        };
        foreach (var (field, empty, absent, same) in results)
        {
            if (empty)
            {
                continue;
            }

            if (absent)
            {
                missing ??= field;
                continue;
            }

            if (!same)
            {
                return Conflict($"{field} differs from the sent input");
            }
        }

        return missing is null ? _match : Incomplete(missing);
    }

    // Una extensión que ARCA no devolvió (null) no se puede comparar; una lista se compara sin importar el orden.
    private static (string Field, bool Empty, bool Missing, bool Same) Extension<T>(string field, List<T>? expected, List<T>? actual)
    {
        var expectedEmpty = expected is null or { Count: 0 };
        var actualEmpty = actual is null or { Count: 0 };
        if (expectedEmpty && actualEmpty)
        {
            return (field, true, false, true);
        }

        return actual is null ? (field, false, true, false) : (field, false, false, SameElements(expected ?? [], actual));
    }

    private static List<T>? Wrap<T>(T? value)
        where T : struct => value is { } present ? [present] : null;

    private static List<WsfePeriod>? Wrap(WsfePeriod? value) => value is null ? null : [value];

    private static bool SameElements<T>(List<T> expected, List<T> actual)
    {
        if (expected.Count != actual.Count)
        {
            return false;
        }

        var remaining = new List<T>(actual);
        foreach (var item in expected)
        {
            var index = remaining.FindIndex(other => EqualityComparer<T>.Default.Equals(item, other));
            if (index < 0)
            {
                return false;
            }

            remaining.RemoveAt(index);
        }

        return true;
    }

    private static IdentityMatch Conflict(string reason) => new(IdentityVerdict.Conflict, reason);

    private static IdentityMatch Incomplete(string reason) => new(IdentityVerdict.Incomplete, reason);

    private sealed class Comparison
    {
        internal string? Missing { get; set; }

        // Un campo ausente o inválido (null) en cualquiera de los lados no prueba nada: se anota el primero y se sigue buscando conflictos.
        internal IdentityMatch? Compare<T>(string field, T? expected, T? actual)
            where T : struct
        {
            if (expected is not { } left || actual is not { } right)
            {
                Missing ??= field;
                return null;
            }

            return EqualityComparer<T>.Default.Equals(left, right) ? null : Conflict($"{field} differs from the sent input");
        }

        internal IdentityMatch? CompareText(string field, string? expected, string? actual)
        {
            if (expected is null || actual is null)
            {
                Missing ??= field;
                return null;
            }

            return string.Equals(expected, actual, StringComparison.Ordinal) ? null : Conflict($"{field} differs from the sent input");
        }
    }
}
