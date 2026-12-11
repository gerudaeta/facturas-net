using System.Text.RegularExpressions;

namespace Facturas.Net.Internal;

/// <summary>El comprobante de cable de una exportación y sus importes, listos para enviar (sin id de request ni número).</summary>
/// <param name="Voucher">Comprobante para <see cref="WsfexClient.AuthorizeAsync"/>.</param>
/// <param name="Amounts">Importes en centavos; el IVA no se ajusta nunca.</param>
internal sealed record ExportPrepared(WsfexVoucher Voucher, IssueAmounts Amounts);

/// <summary>
/// Deriva una factura E de un <see cref="ExportIssueRequest"/> con las reglas del original: toda validación lanza antes de cualquier I/O. La
/// ventana de fechas no forma parte de la derivación (<see cref="AssertWindow"/>): solo se comprueba donde se enviaría un comprobante nuevo,
/// nunca al repetir uno guardado.
/// </summary>
internal static partial class ExportDerivation
{
    private const int ExportInvoiceType = 19;
    private const int MaxSalesPoint = 99_998;
    private const int MaxItems = 9999;
    private const int MaxCountry = 999;
    private const int MaxUnit = 99;
    private const int DiscountUnit = 99;
    private const int AdvanceUnit = 97;
    private const int GenericUnit = 0;
    private const int MaxTextReceiverName = 200;
    private const int MaxTextAddress = 300;
    private const int MaxTextTaxId = 50;
    private const int MaxTextPaymentTerms = 50;
    private const int MaxTextObservations = 1000;
    private const int MaxTextCommercialObservations = 4000;
    private const int MaxTextDescription = 4000;
    private const int MaxTextCode = 50;
    private const int MaxTextIncotermsDetail = 20;
    private const decimal Scale6 = 1_000_000m;
    private const decimal MaxItemDecimal = 1_000_000_000_000m;
    private const long TenToTheTenth = 10_000_000_000L; // un centavo, a la escala de cantidad x precio (10^12)
    private const long TenToTheSeventh = 10_000_000L; // 10^12 a 10^5 decimales
    private const long SubCentScale = 1000L; // un centavo a 5 decimales

    /// <summary>Deriva el comprobante de <paramref name="request"/> con <paramref name="today"/> como fecha por defecto.</summary>
    /// <exception cref="ArcaValidationException">Si algún campo es inválido; el campo y el código son los del original.</exception>
    internal static ExportPrepared Derive(ExportIssueRequest request, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(request);
        SalesPoint(request.SalesPoint);
        var receiver = request.To ?? throw ValidationErrors.Missing("to is required.", "to", "the receiver abroad");
        var (receiverName, receiverAddress, receiverTaxId) = ValidateReceiver(receiver);
        var exported = DeriveScope(request.Export);
        var voucherDate = request.Date ?? today;
        if (exported.PaymentDate is { } paymentDate && paymentDate < voucherDate)
        {
            throw ValidationErrors.InvalidValue("export.paymentDate", "on or after the voucher date");
        }

        var (currencyId, exchangeRate) = DeriveCurrency(request.Currency, request.ExchangeRate);
        if (request.PaidInForeignCurrency is not null && request.Currency.IsPeso)
        {
            throw ValidationErrors.InvalidValue("paidInForeignCurrency", "absent for an invoice in pesos");
        }

        var (items, total) = DeriveItems(request.Items, "items");
        var reviewed = ReviewedTotal(request.Total, total);
        var voucher = new WsfexVoucher
        {
            VoucherType = ExportInvoiceType,
            SalesPoint = request.SalesPoint,
            VoucherDate = voucherDate,
            ExportType = (int)exported.Type,
            PermitExists = exported.PermitExists,
            Permits = exported.Permits,
            Destination = receiver.Country,
            ReceiverName = receiverName,
            ReceiverCountryTaxId = receiver.CountryTaxId,
            ReceiverAddress = receiverAddress,
            ReceiverTaxId = receiverTaxId,
            CurrencyId = currencyId,
            ExchangeRate = exchangeRate,
            SameCurrencyForeignCancellation = request.PaidInForeignCurrency,
            CommercialObservations = OptionalText(request.CommercialObservations, "commercialObservations", MaxTextCommercialObservations),
            TotalAmount = reviewed,
            Observations = OptionalText(request.Observations, "observations", MaxTextObservations),
            PaymentTerms = Text(request.PaymentTerms, "paymentTerms", MaxTextPaymentTerms),
            Incoterms = exported.Incoterms,
            IncotermsDetail = exported.IncotermsDetail,
            Language = Language(request.Language),
            Items = items,
            PaymentDate = exported.PaymentDate,
        };
        WsfexCmpBuilder.Validate(voucher);
        return new ExportPrepared(voucher, new IssueAmounts(total, reviewed, 0));
    }

    /// <summary>
    /// Falla con <see cref="ArcaValidationCodes.DateOutsideWindow"/> si la fecha del comprobante (hoy si no la trae) cae fuera de la ventana de
    /// exportación. Se llama solo en un envío nuevo, nunca al repetir una reserva guardada.
    /// </summary>
    internal static void AssertWindow(WsfexVoucher voucher, DateOnly today) =>
        VoucherDateWindow.AssertExport(voucher.VoucherDate ?? today, voucher.ExportType == (int)ExportType.Services, today);

    /// <summary>Sale de la validación de la clave <c>text()</c> del original: obligatorio, no vacío y con tope de largo.</summary>
    internal static string Text(string? value, string field, int max)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw ValidationErrors.Missing($"{field} is required.", field, $"a non-empty string of at most {max} characters");
        }

        return value.Length > max ? throw ValidationErrors.InvalidValue(field, $"at most {max} characters") : value;
    }

    /// <summary>Como <see cref="Text"/>, pero ausente es válido.</summary>
    internal static string? OptionalText(string? value, string field, int max) => value is null ? null : Text(value, field, max);

    internal static void SalesPoint(int value)
    {
        if (value is < 1 or > MaxSalesPoint)
        {
            throw ValidationErrors.InvalidValue("salesPoint", "an integer from 1 through 99998");
        }
    }

    private static int Language(ExportLanguage language) =>
        Enum.IsDefined(language) ? (int)language : throw ValidationErrors.InvalidValue("language", "es, en or pt");

    private static (string Name, string Address, string? TaxId) ValidateReceiver(ExportReceiver receiver)
    {
        if (receiver.Country is < 1 or > MaxCountry)
        {
            throw ValidationErrors.InvalidValue("to.country", "an ARCA destination country code");
        }

        if (receiver.TaxId is null && receiver.CountryTaxId is null)
        {
            throw ValidationErrors.Missing("to.taxId or to.countryTaxId is required.", "to.taxId", "the receiver's tax ID abroad, ARCA's country CUIT, or both");
        }

        if (receiver.CountryTaxId is not null && !(receiver.CountryTaxId.Length == 11 && receiver.CountryTaxId.All(char.IsAsciiDigit)))
        {
            throw ValidationErrors.InvalidValue("to.countryTaxId", "an 11-digit string");
        }

        return (
            Text(receiver.Name, "to.name", MaxTextReceiverName),
            Text(receiver.Address, "to.address", MaxTextAddress),
            OptionalText(receiver.TaxId, "to.taxId", MaxTextTaxId));
    }

    private sealed record Scope(ExportType Type, bool? PermitExists, IReadOnlyList<WsfexPermit>? Permits, string? Incoterms, string? IncotermsDetail, DateOnly? PaymentDate);

    private static Scope DeriveScope(ExportScope? scope) => scope switch
    {
        ExportOfGoods goods => DeriveGoods(goods),
        ExportOfServices services => new Scope(ExportType.Services, null, null, null, null, services.PaymentDate),
        ExportOfOther other => new Scope(ExportType.Other, null, null, null, null, other.PaymentDate),
        null => throw ValidationErrors.Missing("export is required.", "export", "goods, services or other"),
        _ => throw ValidationErrors.InvalidValue("export.kind", "goods, services or other"),
    };

    private static Scope DeriveGoods(ExportOfGoods goods)
    {
        if (goods.Incoterms is null || !IncotermPattern().IsMatch(goods.Incoterms))
        {
            throw ValidationErrors.InvalidValue("export.incoterms", "a three-letter Incoterm such as FOB");
        }

        IReadOnlyList<WsfexPermit>? permits = null;
        if (goods.Permits is { } given)
        {
            if (given.Count == 0)
            {
                throw ValidationErrors.InvalidValue("export.permits", "a non-empty list, or absent while pending");
            }

            var seen = new HashSet<(string, int)>();
            for (var i = 0; i < given.Count; i++)
            {
                ValidatePermit(given[i], $"export.permits[{i}]");
                if (!seen.Add((given[i].Id, given[i].Destination)))
                {
                    throw ValidationErrors.InvalidValue("export.permits", "a permit and destination listed once");
                }
            }

            permits = given;
        }

        return new Scope(
            ExportType.Goods,
            permits is not null,
            permits,
            goods.Incoterms,
            OptionalText(goods.IncotermsDetail, "export.incotermsDetail", MaxTextIncotermsDetail),
            null);
    }

    private static void ValidatePermit(WsfexPermit? permit, string field)
    {
        if (permit is null)
        {
            throw ValidationErrors.InvalidValue(field, "a permit with its destination");
        }

        if (permit.Id is null || !PermitPattern().IsMatch(permit.Id))
        {
            throw ValidationErrors.InvalidValue($"{field}.id", "a shipping permit such as 09052EC01006154G");
        }

        if (permit.Destination is < 1 or > MaxCountry)
        {
            throw ValidationErrors.InvalidValue($"{field}.destination", "an ARCA destination country code");
        }
    }

    private static (string CurrencyId, decimal ExchangeRate) DeriveCurrency(Currency currency, decimal? rate)
    {
        ArgumentNullException.ThrowIfNull(currency);
        if (currency.IsPeso)
        {
            var peso = rate is { } given ? ArcaDecimal.NormalizeExchangeRate(given, "exchangeRate") : 1m;
            return peso == 1m ? (currency.Id, 1m) : throw ValidationErrors.InvalidValue("exchangeRate", "1 for pesos");
        }

        return rate is { } value
            ? (currency.Id, ArcaDecimal.NormalizeExchangeRate(value, "exchangeRate"))
            : throw ValidationErrors.Missing("exchangeRate is required for this currency.", "exchangeRate", "ARCA's rate, from GetExchangeRateAsync()");
    }

    private static (IReadOnlyList<WsfexItem> Items, long Total) DeriveItems(IReadOnlyList<ExportItem>? source, string path)
    {
        if (source is null || source.Count < 1 || source.Count > MaxItems)
        {
            throw ValidationErrors.InvalidValue(path, "a list of 1 to 9999 items");
        }

        Int128 total = 0;
        var items = new List<WsfexItem>(source.Count);
        for (var i = 0; i < source.Count; i++)
        {
            var item = source[i] ?? throw ValidationErrors.InvalidValue($"{path}[{i}]", "an item");
            items.Add(DeriveItem(item, $"{path}[{i}]"));
            total += item.Amount;
        }

        if (total < 0)
        {
            throw ValidationErrors.InvalidValue(path, "lines whose total is zero or positive");
        }

        return (items, ArcaDecimal.FitAmount(total, "totalAmount"));
    }

    private static WsfexItem DeriveItem(ExportItem item, string field)
    {
        if (item.Unit is < 0 or > MaxUnit)
        {
            throw ValidationErrors.InvalidValue($"{field}.unit", "an ARCA unit of measure");
        }

        AssertItemAmount(item, field);
        var code = OptionalText(item.Code, $"{field}.code", MaxTextCode);
        var description = Text(item.Description, $"{field}.description", MaxTextDescription);
        if (item.Unit is not (GenericUnit or AdvanceUnit or DiscountUnit))
        {
            var (quantity, unitPrice, discount) = PricedLine(item, field);
            return new WsfexItem { Code = code, Description = description, Unit = item.Unit, Amount = item.Amount, Quantity = quantity, UnitPrice = unitPrice, Discount = discount };
        }

        // Regla 1775: estas unidades no llevan cantidad, precio ni bonificación.
        RejectPresent(item.Quantity, $"{field}.quantity", item.Unit);
        RejectPresent(item.UnitPrice, $"{field}.unitPrice", item.Unit);
        RejectPresent(item.Discount, $"{field}.discount", item.Unit);
        return new WsfexItem { Code = code, Description = description, Unit = item.Unit, Amount = item.Amount };
    }

    private static void RejectPresent(decimal? value, string field, int unit)
    {
        if (value is { } number && number != 0)
        {
            throw ValidationErrors.InvalidValue(field, $"absent for unit {unit}");
        }
    }

    // Regla 1810: la unidad 99 bonifica, la 97 admite anticipos de cualquier signo y el resto no puede ser negativo.
    private static void AssertItemAmount(ExportItem item, string field)
    {
        var name = $"{field}.amount";
        if (item.Unit == DiscountUnit && item.Amount >= 0)
        {
            throw ValidationErrors.InvalidValue(name, "negative for a discount line");
        }

        if (item.Unit is not (AdvanceUnit or DiscountUnit) && item.Amount < 0)
        {
            throw ValidationErrors.InvalidValue(name, "zero or positive for this unit");
        }

        if (Int128.Abs(item.Amount) > ArcaDecimal.MaxAmount)
        {
            throw ValidationErrors.InvalidValue(name, "at most 13 integer digits");
        }
    }

    // Regla 1815: la línea es cantidad x precio menos su bonificación.
    private static (decimal Quantity, decimal UnitPrice, decimal? Discount) PricedLine(ExportItem item, string field)
    {
        var quantity = ScaledQuantity(item.Quantity, $"{field}.quantity");
        var price = ScaledPrice(item.UnitPrice, $"{field}.unitPrice");
        var discount = item.Discount ?? 0;
        if (discount < 0)
        {
            throw ValidationErrors.InvalidValue($"{field}.discount", "a non-negative amount in minor units");
        }

        // cantidad x precio está a escala 10^12 y un centavo vale 10^10 de esa escala.
        var exact = (Int128)quantity * price - (Int128)discount * TenToTheTenth;
        if (exact < 0)
        {
            throw ValidationErrors.InvalidValue($"{field}.discount", "at most the line's quantity × unitPrice");
        }

        if (!WithinLineTolerance(exact, item.Amount))
        {
            throw ValidationErrors.AmountMismatch(
                $"{field}.amount must equal quantity × unitPrice less discount.",
                $"{field}.amount",
                ArcaDecimal.RoundHalfEven(exact, TenToTheTenth).ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        return (item.Quantity!.Value, item.UnitPrice!.Value, discount > 0 ? ArcaDecimal.CentsToMajor(discount) : null);
    }

    /// <summary>
    /// Regla 1815 y sección 2.18 de WSFEX: ARCA redondea cantidad x precio menos bonificación half-even a 5 decimales y acepta la línea si difiere
    /// del importe en a lo sumo 0,01 o en a lo sumo 0,01 % de él. La cota relativa usa el menor de los dos, así que nunca acepta una línea que ARCA rechaza.
    /// </summary>
    private static bool WithinLineTolerance(Int128 exact, long amountCents)
    {
        var computed = ArcaDecimal.RoundHalfEven(exact, TenToTheSeventh);
        var amount = (Int128)amountCents * SubCentScale;
        var error = Int128.Abs(computed - amount);
        if (error <= SubCentScale)
        {
            return true;
        }

        var basis = computed < amount ? computed : amount;
        return basis > 0 && error * 10_000 <= basis;
    }

    private static Int128 ScaledQuantity(decimal? value, string field)
    {
        if (value is not { } number || number <= 0)
        {
            throw ValidationErrors.InvalidValue(field, "a positive number");
        }

        return Scaled(number, field, "at most 12 integer digits and 6 decimals");
    }

    private static Int128 ScaledPrice(decimal? value, string field)
    {
        if (value is not { } number || number < 0)
        {
            throw ValidationErrors.InvalidValue(field, "a decimal with at most 6 decimals");
        }

        return Scaled(number, field, "a decimal with at most 12 integer digits and 6 decimals");
    }

    private static Int128 Scaled(decimal number, string field, string expected)
    {
        var scaled = number * Scale6;
        return number >= MaxItemDecimal || scaled != decimal.Truncate(scaled)
            ? throw ValidationErrors.InvalidValue(field, expected)
            : (Int128)scaled;
    }

    private static long ReviewedTotal(long? total, long computed)
    {
        if (total is not { } given)
        {
            return computed;
        }

        if (given < 0)
        {
            throw ValidationErrors.InvalidValue("total", "a non-negative integer amount in minor units");
        }

        return given == computed
            ? computed
            : throw ValidationErrors.AmountMismatch("total must equal the sum of items.", "total", computed.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [GeneratedRegex("^[A-Z]{3}$")]
    private static partial Regex IncotermPattern();

    [GeneratedRegex(@"^\d{5}[A-Z0-9]{4}\d{6}[A-Z]$")]
    private static partial Regex PermitPattern();
}
