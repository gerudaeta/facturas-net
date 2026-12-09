namespace Facturas.Net.Internal;

/// <summary>
/// Campos y reglas de cabecera de la factura de crédito electrónica MiPyME (<c>applyFceFields</c>, <c>normalizedFceAnnulment</c>, <c>validateFceHeader</c> y
/// <c>validateFceOptions</c> del SDK original). Un CBU es un dato financiero personal: ningún mensaje de error lo incluye.
/// </summary>
internal static class FceFields
{
    internal const string CbuId = "2101";
    internal const string AliasId = "2102";
    internal const string TransferId = "27";
    internal const string AnnulmentId = "22";
    internal const string ReferenceId = "23";

    private const string Yes = "S";
    private const string No = "N";
    private const string Adc = "ADC";
    private const string Sca = "SCA";
    private const int CbuDigits = 22;
    private const int AliasMinLength = 6;
    private const int AliasMaxLength = 20;
    private const string FceField = "fce";
    private const string CbuField = "fce.cbu";
    private const string AnnulmentField = "fce.annulment";

    /// <summary>Valida las opciones y la anulación (la parte FCE de <c>validateIssuanceFields</c>).</summary>
    /// <exception cref="ArcaValidationException">Alguna opción es inválida, o la anulación está repetida o contradice al opcional 22.</exception>
    internal static void Validate(FceOptions? fce, IReadOnlyList<WsfeOptionalField>? optionalFields)
    {
        if (fce is not null)
        {
            ValidateOptions(fce);
        }

        Annulment(fce, optionalFields);
    }

    /// <summary>Lee las dos formas aceptadas de la anulación (<see cref="FceOptions.Annulment"/> y el opcional 22) y rechaza la ambigüedad.</summary>
    internal static bool? Annulment(FceOptions? fce, IReadOnlyList<WsfeOptionalField>? optionalFields)
    {
        var encoded = (optionalFields ?? []).Where(f => f.Id == AnnulmentId).ToList();
        if (encoded.Count > 1)
        {
            throw ValidationErrors.Bad("optionalFields");
        }

        var encodedValue = encoded.Count == 0 ? null : encoded[0].Value;
        if (encodedValue is not null && encodedValue is not (Yes or No))
        {
            throw ValidationErrors.Bad(AnnulmentField);
        }

        var direct = fce?.Annulment;
        if (direct is { } given && encodedValue is not null)
        {
            throw new ArcaValidationException(
                ArcaValidationCodes.InvalidValue,
                given == (encodedValue == Yes)
                    ? "FCE annulment is duplicated in fce and optionalFields."
                    : "FCE annulment conflicts between fce and optionalFields.",
                AnnulmentField);
        }

        return direct ?? (encodedValue is null ? null : encodedValue == Yes);
    }

    /// <summary>
    /// Anexa los opcionales de <paramref name="fce"/> después de los del pedido (2101, 2102, 27, 22, 23). Un mismo id por las dos vías, o repetido, es un error
    /// de <c>fce</c>; <see cref="FceOptions"/> en un comprobante que no es FCE también.
    /// </summary>
    internal static IReadOnlyList<WsfeOptionalField>? Apply(int voucherType, FceOptions? fce, IReadOnlyList<WsfeOptionalField>? optionalFields)
    {
        if (fce is null)
        {
            return optionalFields;
        }

        if (VoucherFamilies.Of(voucherType).Family != InvoiceFamily.Fce)
        {
            throw ValidationErrors.Bad(FceField);
        }

        List<WsfeOptionalField> options = [.. optionalFields ?? []];
        if (fce.Cbu is { } cbu)
        {
            options.Add(new WsfeOptionalField(CbuId, cbu));
        }

        if (fce.Alias is { } alias)
        {
            options.Add(new WsfeOptionalField(AliasId, alias));
        }

        if (fce.Transfer is { } transfer)
        {
            options.Add(new WsfeOptionalField(TransferId, transfer == FceTransfer.Adc ? Adc : Sca));
        }

        if (fce.Annulment is { } annulment)
        {
            options.Add(new WsfeOptionalField(AnnulmentId, annulment ? Yes : No));
        }

        if (fce.Reference is { } reference)
        {
            options.Add(new WsfeOptionalField(ReferenceId, reference));
        }

        return options.Select(o => o.Id).Distinct().Count() == options.Count ? options : throw ValidationErrors.Bad(FceField);
    }

    /// <summary>Una nota FCE con anulación explícitamente <c>N</c>: WSFE 10175 prohíbe su vencimiento de pago.</summary>
    internal static bool IsNonAnnulmentNote(int voucherType, IReadOnlyList<WsfeOptionalField>? optionalFields) =>
        VoucherFamilies.Find(voucherType) is { IsFce: true } triad
        && voucherType != (int)triad.Invoice
        && Annulment(null, optionalFields) == false;

    /// <summary>Cabecera FCE (<c>validateFceHeader</c>): la factura exige CBU y vencimiento y no lleva anulación; la nota exige anulación y no lleva CBU, alias ni modalidad.</summary>
    internal static void ValidateHeader(WsfeVoucher voucher)
    {
        if (VoucherFamilies.Find(voucher.VoucherType) is not { IsFce: true } triad)
        {
            return;
        }

        var options = new Dictionary<string, string>();
        foreach (var field in voucher.OptionalFields ?? [])
        {
            options[field.Id] = field.Value;
        }

        if (voucher.VoucherType == (int)triad.Invoice)
        {
            if (!(options.TryGetValue(CbuId, out var cbu) && IsCbu(cbu)) || options.ContainsKey(AnnulmentId))
            {
                throw ValidationErrors.Bad(CbuField);
            }

            if (voucher.PaymentDueDate is null)
            {
                throw ValidationErrors.Bad("dueDate");
            }
        }
        else if (!(options.TryGetValue(AnnulmentId, out var annulment) && annulment is Yes or No)
            || options.ContainsKey(CbuId) || options.ContainsKey(AliasId) || options.ContainsKey(TransferId))
        {
            throw ValidationErrors.Bad(AnnulmentField);
        }

        if (IsNonAnnulmentNote(voucher.VoucherType, voucher.OptionalFields) && voucher.PaymentDueDate is not null)
        {
            throw ValidationErrors.Bad("dueDate");
        }
    }

    private static void ValidateOptions(FceOptions fce)
    {
        if (fce.Cbu is { } cbu && !IsCbu(cbu))
        {
            throw ValidationErrors.Bad(CbuField);
        }

        if (fce.Alias is { } alias && !IsAlias(alias))
        {
            throw ValidationErrors.Bad("fce.alias");
        }

        if (fce.Transfer is { } transfer && !Enum.IsDefined(transfer))
        {
            throw ValidationErrors.Bad("fce.transfer");
        }

        if (fce.Reference is { } reference && string.IsNullOrWhiteSpace(reference))
        {
            throw ValidationErrors.Bad("fce.reference");
        }
    }

    private static bool IsCbu(string value) => value.Length == CbuDigits && value.All(char.IsAsciiDigit);

    private static bool IsAlias(string value) =>
        value.Length is >= AliasMinLength and <= AliasMaxLength && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-');
}
