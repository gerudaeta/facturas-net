using System.Text.Json;
using System.Text.Json.Serialization;

namespace Facturas.Net.Internal;

/// <summary>
/// Enum como su nombre exacto. Rechaza números, listas separadas por coma y cualquier valor no definido, que el convertidor estándar acepta
/// (por ejemplo <c>"Issue, CreditNote"</c> se leería como un valor válido).
/// </summary>
/// <typeparam name="T">Tipo del enum.</typeparam>
internal sealed class StrictEnumConverter<T> : JsonConverter<T>
    where T : struct, Enum
{
    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var text = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
        if (text is null || text.Length == 0 || !char.IsAsciiLetter(text[0]) || text.Contains(',', StringComparison.Ordinal)
            || !Enum.TryParse<T>(text, ignoreCase: false, out var value) || !Enum.IsDefined(value))
        {
            throw new JsonException($"Invalid {typeof(T).Name} value.");
        }

        return value;
    }

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString());
}

/// <summary>
/// Metadatos de System.Text.Json generados en compilación (compatibles con trimming y AOT) para los registros del store.
/// Los campos obligatorios y los no nulos se exigen al leer; los enums se guardan como su nombre y se leen de forma estricta.
/// </summary>
[JsonSourceGenerationOptions(
    Converters = [typeof(StrictEnumConverter<StoreOperation>), typeof(StrictEnumConverter<SettledKind>), typeof(StrictEnumConverter<WsfeResult>), typeof(StrictEnumConverter<IssuanceService>)],
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    RespectNullableAnnotations = true,
    RespectRequiredConstructorParameters = true,
    AllowTrailingCommas = false)]
[JsonSerializable(typeof(AttemptRecord))]
[JsonSerializable(typeof(SequenceRecord))]
[JsonSerializable(typeof(SettledRecord))]
[JsonSerializable(typeof(ExportAttemptRecord))]
[JsonSerializable(typeof(RequestIdMarker))]
internal sealed partial class StoreJsonContext : JsonSerializerContext;
