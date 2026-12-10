namespace Facturas.Net.Internal;

/// <summary>Resultado de la derivación: el comprobante WSFE que se enviaría (con <see cref="WsfeVoucher.VoucherNumber"/> en 0), su clase y los importes.</summary>
/// <param name="Voucher">Comprobante listo para <c>FECAESolicitar</c>, salvo el número, que se asigna al emitir.</param>
/// <param name="VoucherClass">Clase derivada.</param>
/// <param name="Amounts">Total calculado, enviado y ajuste de IVA.</param>
internal sealed record DerivedInvoice(WsfeVoucher Voucher, VoucherClass VoucherClass, IssueAmounts Amounts)
{
    /// <summary>Servicio por el que se emite.</summary>
    internal IssuanceService Service { get; init; }

    /// <summary>Líneas de WSMTXCA; <see langword="null"/> con WSFE.</summary>
    internal IReadOnlyList<WsmtxcaItem>? Lines { get; init; }

    /// <summary>
    /// El <c>comprobanteCAERequest</c> de este comprobante, o <see langword="null"/> con WSFE. Admite la tolerancia de un centavo entre las líneas y la
    /// cabecera: las líneas recién derivadas ya se validaron exactas al prepararlas, y las espejadas de ARCA o reservadas pueden traer la diferencia histórica.
    /// </summary>
    /// <param name="number">Número reservado; <see langword="null"/> si todavía no se conoce.</param>
    internal WsmtxcaVoucher? ToWsmtxca(long? number = null) =>
        Service == IssuanceService.Wsmtxca ? WsmtxcaTranslation.ToRequest(Voucher, Lines ?? [], number, allowItemTolerance: true) : null;
}

/// <summary>
/// Derivación pura (sin I/O) de un <see cref="IssueRequest"/> a un <see cref="WsfeVoucher"/> (<c>deriveWsfeInvoice</c> del SDK original),
/// con las validaciones en el mismo orden. Toda la validación del llamador termina antes de leer el próximo número.
/// </summary>
internal static class WsfeDerivation
{
    private const int MaxSalesPoint = 99_999;
    private const int CuitDigits = 11;
    private const int MaxDocumentDigits = 11;
    private const int MaxDocumentType = 99;
    private const long ExchangeRateScale = 1_000_000;

    /// <summary>Deriva el comprobante.</summary>
    /// <param name="request">Pedido de emisión.</param>
    /// <param name="today">Hoy en la zona fiscal (<see cref="FiscalClock.Today(TimeProvider)"/>); es la fecha por defecto.</param>
    /// <exception cref="ArcaValidationException">El input es inválido.</exception>
    /// <exception cref="ArcaInvariantException">El comprobante derivado no supera la validación de WSFE (defecto del SDK).</exception>
    internal static DerivedInvoice Derive(IssueRequest request, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateFields(request);
        if (request.Amounts is not null && request.Items is not null)
        {
            throw ValidationErrors.InvalidValue("amounts", "used instead of items, never with items");
        }

        var issuer = request.Issuer;
        if (!Enum.IsDefined(issuer))
        {
            throw ValidationErrors.InvalidValue("issuer", "responsable_inscripto, monotributo, exento, no_alcanzado, or their ARCA ids 1, 6, 4, 15");
        }

        if (request.SalesPoint is < 1 or > MaxSalesPoint)
        {
            throw ValidationErrors.InvalidValue("salesPoint", "an integer from 1 through 99999");
        }

        var receiver = DeriveReceiver(request.To);
        var voucherClass = ResolveClass(issuer, receiver.ConditionId);
        var header = WsfeAmounts.Derive(voucherClass, request.Items, request.Amounts, request.Taxes, request.Total);
        var (currencyId, exchangeRate) = DeriveCurrency(request);
        var date = request.Date ?? today;
        var type = ResolveType(request.Family, voucherClass);
        var concept = request.Concept ?? (request.Service is null ? Concept.Products : Concept.Services);

        var voucher = new WsfeVoucher
        {
            SalesPoint = request.SalesPoint,
            VoucherType = (int)type,
            Concept = (int)concept,
            DocumentType = receiver.DocumentType,
            DocumentNumber = receiver.DocumentNumber,
            VoucherNumber = 0,
            VoucherDate = date,
            TotalAmount = header.Total,
            NonTaxableAmount = header.Untaxed,
            NetAmount = header.Net,
            ExemptAmount = header.Exempt,
            TaxAmount = header.Tax,
            VatAmount = header.Vat,
            CurrencyId = currencyId,
            ReceiverVatConditionId = receiver.ConditionId,
            ExchangeRate = exchangeRate,
            SameCurrencyForeignCancellation = request.PaidInForeignCurrency,
            ServiceStartDate = request.Service?.From,
            ServiceEndDate = request.Service?.To,
            PaymentDueDate = request.DueDate ?? request.Service?.DueDate,
            Taxes = request.Taxes?.Select(t => new WsfeTax(t.Id, t.Description, t.Base, t.Rate, t.Amount)).ToList(),
            VatRates = header.VatRates,
            OptionalFields = request.OptionalFields?.ToList(),
            Buyers = request.Buyers?.ToList(),
            Activities = request.Activities?.ToList(),
        };

        if (request.Service is { } service)
        {
            ValidateService(service, date);
        }

        voucher = voucher with { OptionalFields = FceFields.Apply(voucher.VoucherType, request.Fce, voucher.OptionalFields)?.ToList() };

        AssertFinalConsumerIdentified(voucher, header.Amounts.SentTotal);
        ValidateFiscalHeader(voucher, voucherClass);
        try
        {
            WsfeVoucherValidator.Validate(voucher);
        }
        catch (Exception ex) when (ex is not ArcaValidationException)
        {
            throw new ArcaInvariantException("The derived invoice failed WSFE validation. This is an SDK invariant failure.", ex);
        }

        return new DerivedInvoice(voucher, voucherClass, header.Amounts);
    }

    private static void ValidateFields(IssueRequest request)
    {
        IssuanceValidation.ValidateTaxes(request.Taxes);
        if (request.Amounts is not null)
        {
            IssuanceValidation.ValidateReviewed(request.Amounts);
        }

        IssuanceValidation.ValidateOptionalFields(request.OptionalFields);
        IssuanceValidation.ValidateBuyers(request.Buyers);
        IssuanceValidation.ValidateActivities(request.Activities);
        if (request.Concept is { } concept && !Enum.IsDefined(concept))
        {
            throw ValidationErrors.Bad("concept");
        }

        FceFields.Validate(request.Fce, request.OptionalFields);
    }

    /// <summary>
    /// Clase: el emisor fija la clase y, para un responsable inscripto, la condición del receptor decide entre A (inscripto, monotributo
    /// y monotributo social o promovido) y B. Es la misma tabla para los receptores con nombre y los numéricos.
    /// </summary>
    private static VoucherClass ResolveClass(IssuerCondition issuer, int receiverCondition)
    {
        if (issuer != IssuerCondition.RegisteredTaxpayer)
        {
            return VoucherClass.C;
        }

        return (ReceiverVatCondition)receiverCondition is
            ReceiverVatCondition.RegisteredTaxpayer or ReceiverVatCondition.Monotributo
            or ReceiverVatCondition.SocialMonotributo or ReceiverVatCondition.PromotedIndependentMonotributo
            ? VoucherClass.A
            : VoucherClass.B;
    }

    private static VoucherType ResolveType(InvoiceFamily family, VoucherClass voucherClass)
    {
        switch (family)
        {
            case InvoiceFamily.Ordinary:
                return voucherClass switch
                {
                    VoucherClass.A => VoucherType.InvoiceA,
                    VoucherClass.B => VoucherType.InvoiceB,
                    _ => VoucherType.InvoiceC,
                };
            case InvoiceFamily.RetentionLegend when voucherClass == VoucherClass.A:
                return VoucherType.InvoiceARetentionLegend;
            case InvoiceFamily.RetentionLegend:
                throw new ArcaValidationException(ArcaValidationCodes.InvalidValue, "Invoice family does not support this class.", "family");
            case InvoiceFamily.Fce:
                return VoucherFamilies.OfFce(voucherClass).Invoice;
            default:
                throw new ArcaValidationException(ArcaValidationCodes.InvalidValue, "Invoice family does not support this class.", "family");
        }
    }

    private static (int DocumentType, long DocumentNumber, int ConditionId) DeriveReceiver(Receiver to)
    {
        ArgumentNullException.ThrowIfNull(to);
        return to.IsNamed ? DeriveNamedReceiver(to) : DeriveNumericReceiver(to);
    }

    // Condiciones con nombre: las registradas exigen CUIT; el consumidor final admite CUIT, DNI o ninguno.
    private static (int, long, int) DeriveNamedReceiver(Receiver to)
    {
        var condition = to.Condition;
        if (condition is not (ReceiverVatCondition.RegisteredTaxpayer or ReceiverVatCondition.Monotributo or ReceiverVatCondition.Exempt
            or ReceiverVatCondition.FinalConsumer or ReceiverVatCondition.NotSubjectToVat))
        {
            throw ValidationErrors.InvalidValue("to.condition", "one of the five supported receiver conditions");
        }

        if (to.Document is not null)
        {
            throw ValidationErrors.InvalidValue("to", "a receiver without an explicit document type");
        }

        if (to.Cuit is not null && to.Dni is not null)
        {
            throw ValidationErrors.InvalidValue("to", "either cuit or dni, never both");
        }

        if (condition != ReceiverVatCondition.FinalConsumer && to.Cuit is null)
        {
            throw ValidationErrors.Missing("to.cuit is required for this receiver (WSFE 10063 for class A).", "to.cuit", "an 11-digit CUIT");
        }

        if (to.Cuit is { } cuit)
        {
            return ((int)DocumentType.Cuit, DocumentNumber(cuit, "to.cuit", CuitDigits), (int)condition);
        }

        // DocNro de WSFE es Long(11): no se impone un ancho propio del DNI.
        return to.Dni is { } dni
            ? ((int)DocumentType.Dni, DocumentNumber(dni, "to.dni", 1), (int)condition)
            : ((int)DocumentType.FinalConsumer, 0, (int)condition);
    }

    // Condición numérica: cualquier id de ARCA, siempre con un documento explícito.
    private static (int, long, int) DeriveNumericReceiver(Receiver to)
    {
        if (!Enum.IsDefined(to.Condition))
        {
            throw ValidationErrors.InvalidValue("to.condition", "an ARCA receiver condition");
        }

        var conditionId = (int)to.Condition;
        if (to.Document is { } document)
        {
            if (to.Cuit is not null || to.Dni is not null)
            {
                throw ValidationErrors.InvalidValue("to", "one document identity");
            }

            var digits = document.Number.ToString(System.Globalization.CultureInfo.InvariantCulture).Length;
            if (document.Type is < 0 or > MaxDocumentType || document.Number < 0 || digits > MaxDocumentDigits)
            {
                throw ValidationErrors.InvalidValue("to.document", "a valid document type and number");
            }

            if (document.Type == (int)DocumentType.Cuit && digits != CuitDigits)
            {
                throw ValidationErrors.InvalidValue("to.document.number", "an 11-digit CUIT");
            }

            return (document.Type, document.Number, conditionId);
        }

        if (to.Cuit is null && to.Dni is null)
        {
            throw ValidationErrors.InvalidValue("to", "an explicit document");
        }

        if (to.Cuit is not null && to.Dni is not null)
        {
            throw ValidationErrors.InvalidValue("to", "one document identity");
        }

        return to.Cuit is { } cuit
            ? ((int)DocumentType.Cuit, DocumentNumber(cuit, "to.document", CuitDigits), conditionId)
            : ((int)DocumentType.Dni, DocumentNumber(to.Dni!.Value, "to.document", 1), conditionId);
    }

    private static long DocumentNumber(long value, string field, int minDigits)
    {
        var digits = value.ToString(System.Globalization.CultureInfo.InvariantCulture).Length;
        return value > 0 && digits >= minDigits && digits <= MaxDocumentDigits
            ? value
            : throw ValidationErrors.InvalidValue(field, $"a positive document number with {minDigits} to {MaxDocumentDigits} digits");
    }

    private static (string CurrencyId, decimal ExchangeRate) DeriveCurrency(IssueRequest request)
    {
        var currency = request.Currency;
        if (currency.IsPeso)
        {
            var peso = request.ExchangeRate is { } given ? ArcaDecimal.NormalizeExchangeRate(given, "exchangeRate") : 1m;
            return peso == 1m
                ? (currency.Id, 1m)
                : throw new ArcaValidationException(
                    ArcaValidationCodes.InvalidExchangeRate, "exchangeRate must be 1 for ARS.", "exchangeRate", "1 for ARS");
        }

        if (request.ExchangeRate is not { } rate)
        {
            throw currency == Currency.Usd
                ? ValidationErrors.Missing("exchangeRate is required for USD.", "exchangeRate", "a positive decimal string")
                : ValidationErrors.InvalidValue("exchangeRate", "an explicit rate for this currency");
        }

        return (currency.Id, ArcaDecimal.NormalizeExchangeRate(rate, "exchangeRate"));
    }

    private static void ValidateService(ServicePeriod service, DateOnly date)
    {
        if (service.To < service.From)
        {
            throw ValidationErrors.InvalidValue("service.to", "a date on or after service.from");
        }

        if (service.DueDate < date)
        {
            throw ValidationErrors.InvalidValue("service.dueDate", "a date on or after date");
        }
    }

    // RG 5866: un consumidor final sin identificar no puede operar desde ARS 10.000.000. Se compara el equivalente exacto en pesos.
    private static void AssertFinalConsumerIdentified(WsfeVoucher voucher, long sentTotal)
    {
        if (voucher.ReceiverVatConditionId != (int)ReceiverVatCondition.FinalConsumer || voucher.DocumentType != (int)DocumentType.FinalConsumer)
        {
            return;
        }

        var scaledRate = (Int128)(voucher.ExchangeRate!.Value * ExchangeRateScale);
        if ((Int128)sentTotal * scaledRate >= (Int128)FinalConsumerIdentification.ThresholdCents * ExchangeRateScale)
        {
            throw ValidationErrors.Missing(
                "The final consumer must be identified for this amount.",
                "to",
                "cuit or dni for operations at or above ARS 10,000,000 (RG 5866)");
        }
    }

    // validateFiscalHeader del original.
    internal static void ValidateFiscalHeader(WsfeVoucher voucher, VoucherClass voucherClass)
    {
        FceFields.ValidateHeader(voucher);
        if (voucherClass == VoucherClass.C
            && (voucher.VatAmount != 0 || voucher.VatRates is { Count: > 0 } || voucher.ExemptAmount != 0 || voucher.NonTaxableAmount != 0))
        {
            throw ValidationErrors.Bad("amounts");
        }

        var hasServiceDates = voucher.ServiceStartDate is not null || voucher.ServiceEndDate is not null;
        if (voucher.Concept == (int)Concept.Products)
        {
            if (hasServiceDates)
            {
                throw ValidationErrors.Bad("service");
            }
        }
        else
        {
            if (voucher.ServiceStartDate is not { } start || voucher.ServiceEndDate is not { } end
                || (voucher.PaymentDueDate is null && !FceFields.IsNonAnnulmentNote(voucher.VoucherType, voucher.OptionalFields)))
            {
                throw ValidationErrors.Bad("service");
            }

            if (start > end)
            {
                throw ValidationErrors.Bad("service.to");
            }
        }

        if (voucher.PaymentDueDate is { } due && due < voucher.VoucherDate)
        {
            throw ValidationErrors.Bad("dueDate");
        }

        if (voucher.CurrencyId == Currency.PesoId && voucher.SameCurrencyForeignCancellation is not null)
        {
            throw ValidationErrors.Bad("paidInForeignCurrency");
        }
    }
}
