using System.Text.Json;

namespace Facturas.Net.Internal;

/// <summary>Operación que originó una reserva.</summary>
internal enum StoreOperation
{
    /// <summary>Factura.</summary>
    Issue,

    /// <summary>Nota de crédito.</summary>
    CreditNote,

    /// <summary>Nota de débito.</summary>
    DebitNote,
}

/// <summary>Cómo se resolvió una reserva.</summary>
internal enum SettledKind
{
    /// <summary>Otro comprobante ocupa el número reservado.</summary>
    Conflict,

    /// <summary>La numeración pasó de largo: el sucesor tomó el número.</summary>
    Superseded,
}

/// <summary>
/// Reserva de una clave de idempotencia (<c>ArcaAttemptRecord</c>): el comprobante exacto que se envía y el número que se le asignó.
/// <see cref="RejectedAt"/> marca que todos los envíos fueron rechazados, así que esta clave nunca escribió ese número.
/// </summary>
internal sealed record AttemptRecord
{
    /// <summary>Versión del formato.</summary>
    public required int V { get; init; }

    /// <summary>Operación.</summary>
    public required StoreOperation Operation { get; init; }

    /// <summary>CUIT representado, si lo hubo.</summary>
    public string? RepresentedTaxId { get; init; }

    /// <summary>Punto de venta.</summary>
    public required int SalesPoint { get; init; }

    /// <summary>Tipo de comprobante.</summary>
    public required int VoucherType { get; init; }

    /// <summary>Número reservado (1 a 99.999.999).</summary>
    public required long Number { get; init; }

    /// <summary>Huella del input (ver <see cref="InputFingerprint"/>).</summary>
    public required string InputHash { get; init; }

    /// <summary>Servicio de la reserva; solo en los registros v2 (WSMTXCA). Ausente significa WSFE.</summary>
    public IssuanceService? Service { get; init; }

    /// <summary>Líneas que se envían con WSMTXCA; obligatorias en un registro de WSMTXCA y ausentes en uno de WSFE.</summary>
    public IReadOnlyList<WsmtxcaItem>? Lines { get; init; }

    /// <summary>Comprobante tal como se envía; su <see cref="WsfeVoucher.VoucherNumber"/> es <see cref="Number"/>.</summary>
    public required WsfeVoucher Sent { get; init; }

    /// <summary>Cuándo se creó la reserva.</summary>
    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>Cuándo se marcó como rechazada.</summary>
    public DateTimeOffset? RejectedAt { get; init; }
}

/// <summary>
/// Última reserva reclamada sobre una numeración (<c>ArcaSequenceRecord</c>), escrita con <c>SetAsync</c> bajo el lock y antes de la reserva
/// que nombra. <see cref="ResolvedAt"/> indica que ARCA ya informó el destino de esa reserva.
/// </summary>
internal sealed record SequenceRecord
{
    /// <summary>Versión del formato.</summary>
    public required int V { get; init; }

    /// <summary>Clave de idempotencia de la reserva.</summary>
    public required string Key { get; init; }

    /// <summary>CUIT del emisor bajo el que está <see cref="Key"/>; sin él, es una reserva del propio llamador.</summary>
    public string? IssuerTaxId { get; init; }

    /// <summary>Número reclamado.</summary>
    public required long Number { get; init; }

    /// <summary>Cuándo se reclamó.</summary>
    public required DateTimeOffset ClaimedAt { get; init; }

    /// <summary>Cuándo se resolvió.</summary>
    public DateTimeOffset? ResolvedAt { get; init; }
}

/// <summary>Resolución inmutable de una reserva, creada una vez con <c>AddAsync</c> (<c>ArcaSettledRecord</c>).</summary>
internal sealed record SettledRecord
{
    /// <summary>Versión del formato.</summary>
    public required int V { get; init; }

    /// <summary>Tipo de resolución.</summary>
    public required SettledKind Kind { get; init; }

    /// <summary>Número reservado.</summary>
    public required long Number { get; init; }

    /// <summary>Comprobante hallado en ese número; obligatorio si <see cref="Kind"/> es <see cref="SettledKind.Conflict"/>.</summary>
    public VoucherSummary? Found { get; init; }

    /// <summary>Clave que tomó el número; obligatoria si <see cref="Kind"/> es <see cref="SettledKind.Superseded"/>.</summary>
    public string? By { get; init; }

    /// <summary>CUIT bajo el que se reclamó <see cref="By"/>; sin él, <see cref="By"/> comparte el emisor.</summary>
    public string? ByTaxId { get; init; }

    /// <summary>Cuándo se resolvió.</summary>
    public required DateTimeOffset SettledAt { get; init; }
}

/// <summary>
/// Serialización de los registros del store con System.Text.Json (generado en compilación) y su validación al leer. Un registro corrupto
/// nunca se interpreta ni se reemplaza: se informa como <see cref="ArcaConfigurationException"/> para que se reconcilie a mano.
/// </summary>
internal static class StoreRecords
{
    /// <summary>Versión de las reservas de WSFE y de los marcadores y resoluciones.</summary>
    internal const int CurrentVersion = 1;

    /// <summary>Versión de las reservas de WSMTXCA: un lector anterior las rechaza en lugar de reenviarlas por WSFE sin sus líneas.</summary>
    internal const int WsmtxcaVersion = 2;

    private const long MaxVoucherNumber = 99_999_999;

    internal static string Serialize(AttemptRecord record) => JsonSerializer.Serialize(record, StoreJsonContext.Default.AttemptRecord);

    internal static string Serialize(SequenceRecord record) => JsonSerializer.Serialize(record, StoreJsonContext.Default.SequenceRecord);

    internal static string Serialize(SettledRecord record) => JsonSerializer.Serialize(record, StoreJsonContext.Default.SettledRecord);

    /// <summary>Lee una reserva; valida versión, operación, rango del número, coherencia con el comprobante enviado y la validación de WSFE.</summary>
    /// <exception cref="ArcaConfigurationException">El registro está corrupto.</exception>
    internal static AttemptRecord ReadAttempt(string json) => Read(
        json,
        StoreJsonContext.Default.AttemptRecord,
        "Invalid ARCA reservation record; preserve it for reconciliation.",
        record =>
        {
            RequireShape(record);
            Require(Enum.IsDefined(record.Operation));
            Require(record.Number is >= 1 and <= MaxVoucherNumber);
            Require(record.InputHash.Length > 0);
            Require(record.Sent.SalesPoint == record.SalesPoint && record.Sent.VoucherType == record.VoucherType);
            Require(record.Sent.VoucherNumber == record.Number);
            WsfeVoucherValidator.Validate(record.Sent);
        });

    /// <summary>Lee el marcador de una numeración.</summary>
    /// <exception cref="ArcaConfigurationException">El registro está corrupto.</exception>
    internal static SequenceRecord ReadSequence(string json) => Read(
        json,
        StoreJsonContext.Default.SequenceRecord,
        "Invalid ARCA sequence record; delete the sequence key to resume.",
        record => Require(record.V == CurrentVersion));

    /// <summary>Lee una resolución; un <c>kind</c> desconocido (de una versión futura) se rechaza en lugar de adivinarlo.</summary>
    /// <exception cref="ArcaConfigurationException">El registro está corrupto.</exception>
    internal static SettledRecord ReadSettled(string json) => Read(
        json,
        StoreJsonContext.Default.SettledRecord,
        "Invalid ARCA settled record; preserve it for reconciliation.",
        record =>
        {
            Require(record.V == CurrentVersion);
            Require(Enum.IsDefined(record.Kind));
            Require(record.Kind == SettledKind.Conflict ? record.Found is not null : record.By is not null);
        });

    // v1: WSFE sin servicio ni líneas. v2: WSMTXCA con ambos; las líneas tienen que reconstruir el comprobante enviado (con la tolerancia histórica de un centavo).
    private static void RequireShape(AttemptRecord record)
    {
        if (record.V == CurrentVersion)
        {
            Require(record.Service is null && record.Lines is null);
            return;
        }

        Require(record.V == WsmtxcaVersion && record.Service == IssuanceService.Wsmtxca);
        var lines = record.Lines;
        Require(lines is { Count: > 0 });
        WsmtxcaTranslation.ToRequest(record.Sent, lines!, record.Number, allowItemTolerance: true);
    }

    private static T Read<T>(string json, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> typeInfo, string message, Action<T> validate)
        where T : class
    {
        try
        {
            var record = JsonSerializer.Deserialize(json, typeInfo) ?? throw new FormatException("The record is not an object.");
            validate(record);
            return record;
        }
        catch (Exception ex) when (ex is JsonException or FormatException or InvalidDataException or ArcaValidationException or ArcaInvariantException or ArgumentException)
        {
            throw new ArcaConfigurationException(message, ex);
        }
    }

    private static void Require(bool condition)
    {
        if (!condition)
        {
            throw new InvalidDataException("Invalid record structure.");
        }
    }
}
