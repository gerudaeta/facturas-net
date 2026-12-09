using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Facturas.Net.Internal;

/// <summary>Lo que entra en la huella: la operación, el CUIT representado, el número que fijó el llamador y el pedido tal como se llamó.</summary>
internal sealed record FingerprintInput(StoreOperation Operation, string? RepresentedTaxId, long? Number, IssueRequest Request);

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
    internal static string Compute(StoreOperation operation, IssueRequest request, string? representedTaxId, long? number)
    {
        ArgumentNullException.ThrowIfNull(request);
        var json = JsonSerializer.SerializeToUtf8Bytes(new FingerprintInput(operation, representedTaxId, number, request), FingerprintJsonContext.Default.FingerprintInput);
        return Convert.ToHexStringLower(SHA256.HashData(json));
    }
}
