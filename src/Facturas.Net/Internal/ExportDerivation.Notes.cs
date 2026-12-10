namespace Facturas.Net.Internal;

/// <summary>
/// Una nota E ya normalizada, sea de crédito o de débito. Las listas se copian al construirla: el pedido, la lectura del original y la huella de la
/// reserva parten todos de lo que el llamador pasó, aunque después cambie su lista.
/// </summary>
/// <param name="Kind"><see cref="StoreOperation.CreditNote"/> o <see cref="StoreOperation.DebitNote"/>.</param>
/// <param name="For">El comprobante de exportación que la nota ajusta.</param>
/// <param name="Items">Líneas elegidas; <see langword="null"/> si <paramref name="All"/>.</param>
/// <param name="All">Si acredita todas las líneas del original (solo una nota de crédito).</param>
/// <param name="SalesPoint">Punto de venta de la nota, si no es el del original.</param>
/// <param name="Date">Fecha de la nota, si no es hoy.</param>
/// <param name="ExchangeRate">Cotización que reemplaza la del original.</param>
/// <param name="Observations">Observaciones.</param>
/// <param name="CommercialObservations">Observaciones comerciales.</param>
internal sealed record ExportNoteInput(
    StoreOperation Kind,
    VoucherCoordinates For,
    IReadOnlyList<ExportItem>? Items,
    bool All,
    int? SalesPoint,
    DateOnly? Date,
    decimal? ExchangeRate,
    string? Observations,
    string? CommercialObservations)
{
    internal static ExportNoteInput From(ExportCreditNoteRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return new(StoreOperation.CreditNote, request.For, request.Items?.ToArray(), request.All, request.SalesPoint, request.Date, request.ExchangeRate, request.Observations, request.CommercialObservations);
    }

    internal static ExportNoteInput From(ExportDebitNoteRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return new(StoreOperation.DebitNote, request.For, request.Items?.ToArray(), false, request.SalesPoint, request.Date, request.ExchangeRate, request.Observations, request.CommercialObservations);
    }

    internal bool IsCredit => Kind == StoreOperation.CreditNote;
}

// Nota de crédito o de débito E: hereda del original todo salvo las líneas, el punto de venta, la fecha, la cotización y las observaciones.
internal static partial class ExportDerivation
{
    private const string AuthorizedResult = "A";
    private const string ExactlyOneModeMessage = "A credit note needs exactly one mode: Items for a partial note, or All = true for the whole original.";
    private const string NoOriginalLinesMessage = "ARCA reports no lines for the original, so All = true has nothing to credit; list the items instead.";

    /// <summary>Falla con <c>for.voucherType</c> si <paramref name="type"/> no puede ser el original de la nota: ni siquiera es de exportación.</summary>
    internal static void AssertNoteTarget(VoucherType type, bool credit)
    {
        if (!ExportEngine.IsExportType((int)type))
        {
            throw ValidationErrors.InvalidValue("for.voucherType", NoteTargetExpected(credit));
        }
    }

    /// <summary>Deriva la nota de <paramref name="input"/> a partir de <paramref name="original"/>, tal como la consultó ARCA. Sin I/O.</summary>
    /// <exception cref="ArcaValidationException">Si el original no admite la nota o algún campo es inválido.</exception>
    /// <exception cref="ArcaConfigurationException">Si el original no informa su tipo de exportación.</exception>
    internal static ExportPrepared DeriveNote(WsfexVoucherInfo original, ExportNoteInput input, DateOnly today)
    {
        var exportType = NoteExportType(original, input.IsCredit);
        var salesPoint = input.SalesPoint ?? original.SalesPoint;
        SalesPoint(salesPoint);
        var voucherDate = input.Date ?? today;
        if (exportType == (int)ExportType.Services && original.VoucherDate is { } originalDate && voucherDate < originalDate)
        {
            throw ValidationErrors.InvalidValue("date", "on or after the original's date for services");
        }

        var exchangeRate = NoteRate(original, input.ExchangeRate, exportType);
        var (items, total) = NoteLines(original, input);
        var voucher = new WsfexVoucher
        {
            VoucherType = input.IsCredit ? (int)VoucherType.ExportCreditNoteE : (int)VoucherType.ExportDebitNoteE,
            SalesPoint = salesPoint,
            VoucherDate = voucherDate,
            ExportType = exportType,
            Destination = original.Destination,
            ReceiverName = original.ReceiverName,
            ReceiverCountryTaxId = original.ReceiverCountryTaxId,
            ReceiverAddress = original.ReceiverAddress,
            ReceiverTaxId = original.ReceiverTaxId,
            CurrencyId = original.CurrencyId,
            ExchangeRate = exchangeRate,
            CommercialObservations = OptionalText(input.CommercialObservations, "commercialObservations", MaxTextCommercialObservations),
            TotalAmount = total,
            Observations = OptionalText(input.Observations, "observations", MaxTextObservations),
            AssociatedVouchers = [new WsfexAssociatedVoucher(original.VoucherType, original.SalesPoint, original.Number, null)],
            Incoterms = original.Incoterms,
            Language = original.Language is (int)ExportLanguage.English or (int)ExportLanguage.Portuguese ? original.Language.Value : (int)ExportLanguage.Spanish,
            Items = items,
        };

        // Una línea heredada que ARCA informó raro falla acá, antes de cualquier reserva.
        WsfexCmpBuilder.Validate(voucher);
        return new ExportPrepared(voucher, new IssueAmounts(total, total, 0));
    }

    private static string NoteTargetExpected(bool credit) => credit ? "19 or 20" : "19, a Factura E";

    // Una nota de crédito ajusta una factura o una nota de débito; una nota de débito, una factura.
    private static int NoteExportType(WsfexVoucherInfo original, bool credit)
    {
        if (original.Result is not null && original.Result != AuthorizedResult)
        {
            throw ValidationErrors.InvalidValue("for", "an authorized voucher");
        }

        var allowed = original.VoucherType == (int)VoucherType.ExportInvoiceE || (credit && original.VoucherType == (int)VoucherType.ExportDebitNoteE);
        if (!allowed)
        {
            throw ValidationErrors.InvalidValue("for.voucherType", NoteTargetExpected(credit));
        }

        return original.ExportType is (int)ExportType.Goods or (int)ExportType.Services or (int)ExportType.Other
            ? original.ExportType.Value
            : throw new ArcaConfigurationException("The original voucher reports no export type.");
    }

    // Las notas de servicios conservan la cotización del original (regla 2053); las demás pueden fijar otra.
    private static decimal? NoteRate(WsfexVoucherInfo original, decimal? rate, int exportType)
    {
        if (rate is not { } given)
        {
            return original.ExchangeRate;
        }

        return exportType == (int)ExportType.Services
            ? throw ValidationErrors.InvalidValue("exchangeRate", "absent: services notes keep the original's")
            : DeriveCurrency(Currency.FromId(original.CurrencyId), given).ExchangeRate;
    }

    private static (IReadOnlyList<WsfexItem> Items, long Total) NoteLines(WsfexVoucherInfo original, ExportNoteInput input)
    {
        if (!input.IsCredit)
        {
            return DeriveItems(input.Items, "items");
        }

        if ((input.Items is null) == !input.All)
        {
            throw new ArcaValidationException(ArcaValidationCodes.InvalidValue, ExactlyOneModeMessage, input.Items is null ? "items" : "all", "exactly one of Items or All = true");
        }

        if (!input.All)
        {
            return DeriveItems(input.Items, "items");
        }

        return original.Items.Count == 0
            ? throw new ArcaValidationException(ArcaValidationCodes.InvalidValue, NoOriginalLinesMessage, "all", "items, since the original reports no lines")
            : (original.Items, original.TotalAmount);
    }
}
