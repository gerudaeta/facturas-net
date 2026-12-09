using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Facturas.Net.Internal;

/// <summary>Lo que entra en la huella: la operación, el CUIT representado, el número que fijó el llamador y el pedido tal como se llamó.</summary>
internal sealed record FingerprintInput(StoreOperation Operation, string? RepresentedTaxId, long? Number, IssueRequest Request, IssuanceService? Service = null);

/// <summary>Lo que entra en la huella de una nota sobre originales: sus tres modos quedan planos para que la serialización no dependa de la jerarquía.</summary>
internal sealed record NoteFingerprintInput(
    StoreOperation Operation,
    string? RepresentedTaxId,
    long? Number,
    IReadOnlyList<VoucherCoordinates> For,
    int? SalesPoint,
    DateOnly? Date,
    ReceiverVatCondition? To,
    IReadOnlyList<Tribute>? Taxes,
    IReadOnlyList<WsfeOptionalField>? OptionalFields,
    bool Full,
    IReadOnlyList<LineItem>? Items,
    VoucherAmounts? Amounts,
    long? Total,
    IssuanceService? Service = null,
    FceOptions? Fce = null);

/// <summary>Lo que entra en la huella de una nota por período.</summary>
internal sealed record PeriodFingerprintInput(StoreOperation Operation, string? RepresentedTaxId, long? Number, PeriodNoteRequest Note, IssuanceService? Service = null);

/// <summary>Escribe los decimales sin ceros de relleno: <c>1</c> y <c>1.000000</c> son el mismo valor y dan la misma huella.</summary>
internal sealed class NormalizedDecimalConverter : JsonConverter<decimal>
{
    // Dividir por 1 con 28 decimales descarta los ceros finales sin cambiar el valor.
    private const decimal ScaleStripper = 1.0000000000000000000000000000m;

    public override decimal Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.GetDecimal();

    public override void Write(Utf8JsonWriter writer, decimal value, JsonSerializerOptions options) => writer.WriteNumberValue(value / ScaleStripper);
}

/// <summary>Metadatos generados en compilación (AOT) para serializar la huella: enums como número (el id de ARCA no cambia aunque cambie el nombre) y sin nulos.</summary>
[JsonSourceGenerationOptions(
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    Converters = [typeof(NormalizedDecimalConverter)])]
[JsonSerializable(typeof(FingerprintInput))]
[JsonSerializable(typeof(NoteFingerprintInput))]
[JsonSerializable(typeof(PeriodFingerprintInput))]
internal sealed partial class FingerprintJsonContext : JsonSerializerContext;

/// <summary>
/// Huella del input de una emisión con clave de idempotencia (D12): SHA-256 en hexadecimal minúscula sobre una serialización JSON estable del
/// <see cref="IssueRequest"/> y la operación. Es propia del port (no coincide con la del SDK original). Detecta que una clave se reusó con otro
/// payload; no incluye la clave, <c>ForceRefresh</c> ni <c>IncludeRequest</c>, ni el comprobante derivado (fecha por defecto, número).
/// </summary>
internal static class InputFingerprint
{
    /// <summary>Calcula la huella.</summary>
    /// <param name="operation">Operación.</param>
    /// <param name="request">Pedido tal como lo recibió el llamador.</param>
    /// <param name="representedTaxId">CUIT representado, si lo hay.</param>
    /// <param name="number">Número que fijó el llamador, si lo hizo.</param>
    /// <param name="service">Servicio; WSFE no entra en la huella, así que las huellas anteriores a WSMTXCA siguen valiendo.</param>
    internal static string Compute(StoreOperation operation, IssueRequest request, string? representedTaxId, long? number, IssuanceService service = IssuanceService.Wsfe)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Hash(JsonSerializer.SerializeToUtf8Bytes(new FingerprintInput(operation, representedTaxId, number, request, Marked(service)), FingerprintJsonContext.Default.FingerprintInput));
    }

    /// <summary>Huella de una nota sobre originales (ver <see cref="Compute(StoreOperation, IssueRequest, string?, long?, IssuanceService)"/>).</summary>
    internal static string Compute(NoteInput note, string? representedTaxId, long? number, IssuanceService service = IssuanceService.Wsfe)
    {
        ArgumentNullException.ThrowIfNull(note);
        var input = new NoteFingerprintInput(
            note.Kind,
            representedTaxId,
            number,
            note.For,
            note.SalesPoint,
            note.Date,
            note.To,
            note.Taxes,
            note.OptionalFields,
            note.Lines is null,
            (note.Lines as NoteLines.ByItems)?.Items,
            (note.Lines as NoteLines.ByAmounts)?.Amounts,
            note.Lines switch
            {
                NoteLines.ByItems items => items.Total,
                NoteLines.ByAmounts amounts => amounts.Total,
                _ => null,
            },
            Marked(service),
            note.Fce);
        return Hash(JsonSerializer.SerializeToUtf8Bytes(input, FingerprintJsonContext.Default.NoteFingerprintInput));
    }

    /// <summary>Huella de una nota por período.</summary>
    internal static string Compute(StoreOperation operation, PeriodNoteRequest note, string? representedTaxId, long? number, IssuanceService service = IssuanceService.Wsfe)
    {
        ArgumentNullException.ThrowIfNull(note);
        return Hash(JsonSerializer.SerializeToUtf8Bytes(new PeriodFingerprintInput(operation, representedTaxId, number, note, Marked(service)), FingerprintJsonContext.Default.PeriodFingerprintInput));
    }

    private static IssuanceService? Marked(IssuanceService service) => service == IssuanceService.Wsfe ? null : service;

    private static string Hash(byte[] json) => Convert.ToHexStringLower(SHA256.HashData(json));
}
