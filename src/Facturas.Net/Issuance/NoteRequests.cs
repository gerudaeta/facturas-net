namespace Facturas.Net;

/// <summary>
/// Qué acredita una nota: los ítems elegidos, un desglose ya revisado o, solo en una nota de crédito, el original completo (<see cref="All"/>).
/// El modo se elige con una de las fábricas, así que no puede haber dos a la vez; un olvido nunca acredita la factura entera.
/// </summary>
public abstract record NoteMode
{
    private protected NoteMode()
    {
    }

    /// <summary>Nota total: espeja importes, alícuotas y tributos del original, que debe ser uno solo. No admite <see cref="CreditNoteRequest.Taxes"/>.</summary>
    public static NoteMode All { get; } = new Full();

    /// <summary>Nota parcial por ítems: el SDK calcula neto, IVA y total con el mismo cálculo que una factura, con la clase del original.</summary>
    /// <param name="items">Ítems a acreditar o debitar; deben tener la forma que corresponde a la clase del original.</param>
    /// <param name="total">Total afirmado, incluidos los tributos; se valida contra el calculado con la tolerancia de IVA.</param>
    public static NoteLines FromItems(IReadOnlyList<LineItem> items, long? total = null) => new NoteLines.ByItems(items, total);

    /// <summary>Nota parcial por importes ya revisados: el SDK no recalcula el IVA.</summary>
    /// <param name="amounts">Desglose revisado.</param>
    /// <param name="total">Total revisado, incluidos los tributos; se envía sin reescribir.</param>
    public static NoteLines FromAmounts(VoucherAmounts amounts, long? total = null) => new NoteLines.ByAmounts(amounts, total);

    /// <summary>Modo de la nota total (ver <see cref="NoteMode.All"/>).</summary>
    public sealed record Full : NoteMode
    {
        internal Full()
        {
        }
    }
}

/// <summary>Modo de una nota parcial (ítems o importes revisados): el único que admite una nota de débito.</summary>
public abstract record NoteLines : NoteMode
{
    private protected NoteLines()
    {
    }

    /// <summary>Nota parcial por ítems.</summary>
    /// <param name="Items">Ítems a acreditar o debitar.</param>
    /// <param name="Total">Total afirmado, incluidos los tributos.</param>
    public sealed record ByItems(IReadOnlyList<LineItem> Items, long? Total = null) : NoteLines;

    /// <summary>Nota parcial por importes revisados.</summary>
    /// <param name="Amounts">Desglose revisado.</param>
    /// <param name="Total">Total revisado, incluidos los tributos.</param>
    public sealed record ByAmounts(VoucherAmounts Amounts, long? Total = null) : NoteLines;
}

/// <summary>
/// Nota de crédito sobre uno o varios comprobantes autorizados (<see cref="For"/>). La clase, el receptor, la moneda, el concepto y las fechas de
/// servicio se heredan de los originales, que deben coincidir en todo lo que la nota hereda. El SDK no lleva la cuenta de las notas anteriores
/// contra un original: el tope es el total del original (o la suma de los totales), y respetarlo entre notas es del llamador.
/// </summary>
public sealed record CreditNoteRequest
{
    /// <summary>Los originales que la nota corrige: facturas o notas de débito autorizadas, sin repetir; al menos uno. Todos quedan asociados a la nota.</summary>
    public required IReadOnlyList<VoucherCoordinates> For { get; init; }

    /// <summary>Qué acredita la nota.</summary>
    public required NoteMode Mode { get; init; }

    /// <summary>Punto de venta de la nota; por defecto, el del original (entre varios originales con distinto punto de venta es obligatorio).</summary>
    public int? SalesPoint { get; init; }

    /// <summary>Fecha de la nota; por defecto, hoy en <c>America/Argentina/Buenos_Aires</c>.</summary>
    public DateOnly? Date { get; init; }

    /// <summary>Condición frente al IVA del receptor. Solo se usa si el original no la informa; si la informa, deben coincidir.</summary>
    public ReceiverVatCondition? To { get; init; }

    /// <summary>Tributos de una nota parcial. Nunca se prorratean los del original.</summary>
    public IReadOnlyList<Tribute>? Taxes { get; init; }

    /// <summary>Campos opcionales de ARCA. Solo los de la nota: no se copian los del original.</summary>
    public IReadOnlyList<WsfeOptionalField>? OptionalFields { get; init; }

    /// <summary>
    /// Datos FCE de una nota sobre una factura FCE: <see cref="FceOptions.Annulment"/> es obligatorio (aquí o como opcional 22) y no se infiere de <see cref="NoteMode.All"/>.
    /// Una nota que no anula (<c>false</c>) lleva un único original, que debe ser la factura FCE, y no tiene vencimiento de pago.
    /// </summary>
    public FceOptions? Fce { get; init; }
}

/// <summary>
/// Nota de débito sobre uno o varios comprobantes autorizados. Igual que <see cref="CreditNoteRequest"/> pero sin nota total ni tope de importe, y
/// admite también notas de crédito ordinarias (tipos 3, 8 y 13) como originales.
/// </summary>
public sealed record DebitNoteRequest
{
    /// <summary>Los originales que la nota ajusta: facturas, notas de débito o notas de crédito ordinarias autorizadas, sin repetir; al menos uno.</summary>
    public required IReadOnlyList<VoucherCoordinates> For { get; init; }

    /// <summary>Qué debita la nota: ítems o importes revisados.</summary>
    public required NoteLines Mode { get; init; }

    /// <summary>Punto de venta de la nota; por defecto, el del original.</summary>
    public int? SalesPoint { get; init; }

    /// <summary>Fecha de la nota; por defecto, hoy en <c>America/Argentina/Buenos_Aires</c>.</summary>
    public DateOnly? Date { get; init; }

    /// <summary>Condición frente al IVA del receptor. Solo se usa si el original no la informa; si la informa, deben coincidir.</summary>
    public ReceiverVatCondition? To { get; init; }

    /// <summary>Tributos de la nota.</summary>
    public IReadOnlyList<Tribute>? Taxes { get; init; }

    /// <summary>Campos opcionales de ARCA.</summary>
    public IReadOnlyList<WsfeOptionalField>? OptionalFields { get; init; }

    /// <summary>Datos FCE de una nota sobre una factura o nota de débito FCE; mismas reglas que en <see cref="CreditNoteRequest.Fce"/>.</summary>
    public FceOptions? Fce { get; init; }
}

/// <summary>Período al que se asocia una nota que no corrige un comprobante puntual.</summary>
/// <param name="From">Primer día del período.</param>
/// <param name="To">Último día del período; no puede ser anterior a <paramref name="From"/>.</param>
public sealed record AssociatedPeriod(DateOnly From, DateOnly To);

/// <summary>
/// Nota asociada a un período en lugar de a un comprobante: se deriva como una factura (<see cref="Invoice"/>) y cambia el tipo al de nota de crédito
/// o de débito. No consulta ningún original ni tiene tope de importe.
/// </summary>
public sealed record PeriodNoteRequest
{
    /// <summary>La factura de la que se deriva la nota: emisor, receptor, ítems o importes, moneda, etc. Con la familia FCE se rechaza: una nota FCE necesita una factura asociada.</summary>
    public required IssueRequest Invoice { get; init; }

    /// <summary>El período asociado.</summary>
    public required AssociatedPeriod Period { get; init; }
}
