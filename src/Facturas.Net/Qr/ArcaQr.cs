using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Facturas.Net;

/// <summary>Tipo de código de autorización que codifica el QR.</summary>
public enum ArcaQrAuthorization
{
    /// <summary>Código de Autorización Electrónico (<c>tipoCodAut</c> = <c>E</c>).</summary>
    Cae,

    /// <summary>Código de Autorización Electrónico Anticipado (<c>tipoCodAut</c> = <c>A</c>).</summary>
    Caea,
}

/// <summary>Documento del receptor tal como se envió a ARCA.</summary>
/// <param name="Type">Tipo de documento, de 0 a 99 (99 con número 0 es un consumidor final sin identificar).</param>
/// <param name="Number">Número de documento, de 0 a 20 dígitos.</param>
public sealed record ArcaQrDocument(int Type, long Number);

/// <summary>Lo que codifica el QR de un comprobante impreso. Los importes están en centavos.</summary>
public sealed record ArcaQrInput
{
    /// <summary>CUIT del emisor, de exactamente 11 dígitos.</summary>
    public required long TaxId { get; init; }

    /// <summary>Punto de venta, de 1 a 99999.</summary>
    public required int SalesPoint { get; init; }

    /// <summary>Tipo de comprobante, de 1 a 999.</summary>
    public required int VoucherType { get; init; }

    /// <summary>Número de comprobante, de 1 a 99999999.</summary>
    public required long Number { get; init; }

    /// <summary>Fecha del comprobante.</summary>
    public required DateOnly Date { get; init; }

    /// <summary>Total en la moneda del comprobante, en centavos.</summary>
    public required long Total { get; init; }

    /// <summary>Id de moneda de ARCA de tres caracteres; <c>PES</c> por defecto.</summary>
    public string Currency { get; init; } = Facturas.Net.Currency.PesoId;

    /// <summary>Pesos por unidad de <see cref="Currency"/>; obligatoria y mayor que cero si la moneda no es <c>PES</c>, ignorada si lo es.</summary>
    public decimal? ExchangeRate { get; init; }

    /// <summary>CAE, o CAEA si <see cref="Authorization"/> es <see cref="ArcaQrAuthorization.Caea"/>; exactamente 14 dígitos.</summary>
    public required string Cae { get; init; }

    /// <summary>Tipo de código de autorización.</summary>
    public ArcaQrAuthorization Authorization { get; init; }

    /// <summary>Documento del receptor tal como se envió a ARCA; si falta, el QR no nombra receptor.</summary>
    public ArcaQrDocument? Document { get; init; }
}

/// <summary>El QR de un comprobante: la URL que debe codificar la imagen y el JSON que lleva dentro.</summary>
/// <param name="Url">URL <c>https://www.arca.gob.ar/fe/qr/?p=…</c> con el JSON en Base64 estándar, sin percent-encoding.</param>
/// <param name="Json">JSON del QR, con los campos en el orden de la especificación de ARCA y sin espacios.</param>
public sealed record ArcaQrCode(string Url, string Json);

/// <summary>Generador puro (sin I/O) del QR de ARCA para comprobantes impresos.</summary>
public static class ArcaQr
{
    private const int TaxIdDigits = 11;
    private const int CaeDigits = 14;
    private const int MaxSalesPoint = 99_999;
    private const int MaxVoucherType = 999;
    private const long MaxNumber = 99_999_999;
    private const int CurrencyLength = 3;
    private const int MaxDocumentType = 99;
    private const int MaxDocumentDigits = 20;
    private const string CaeCode = "E";
    private const string CaeaCode = "A";
    private const string FieldPrefix = "qr.";
    private const string TotalField = "total";

    /// <summary>Construye la URL y el JSON del QR.</summary>
    /// <param name="input">Datos del comprobante.</param>
    /// <returns>La URL y el JSON.</returns>
    /// <exception cref="ArcaValidationException">Algún dato no cumple la especificación (código <c>ARCA_INPUT_INVALID_VALUE</c>, o <c>ARCA_INPUT_INVALID_AMOUNT</c> para el total).</exception>
    public static ArcaQrCode Build(ArcaQrInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (input.TaxId is < 10_000_000_000 or > 99_999_999_999)
        {
            throw Invalid("taxId", $"{TaxIdDigits} digits");
        }

        RequireRange("salesPoint", input.SalesPoint, MaxSalesPoint);
        RequireRange("voucherType", input.VoucherType, MaxVoucherType);
        RequireRange("number", input.Number, MaxNumber);
        if (input.Total < 0)
        {
            throw new ArcaValidationException(
                ArcaValidationCodes.InvalidAmount,
                $"{TotalField} must be a non-negative safe integer in currency minor units.",
                TotalField,
                "a non-negative safe integer in currency minor units");
        }

        var currency = (input.Currency ?? Currency.PesoId).Trim().ToUpperInvariant();
        if (currency.Length != CurrencyLength || !currency.All(c => c is (>= 'A' and <= 'Z') or (>= '0' and <= '9')))
        {
            throw Invalid("currency", "a three-character ARCA currency id");
        }

        var rate = currency == Currency.PesoId ? 1m : input.ExchangeRate switch
        {
            null => throw Invalid("exchangeRate", "a positive exchange rate for a non-peso currency"),
            <= 0 => throw Invalid("exchangeRate", "a positive number"),
            { } value => value,
        };

        if (input.Cae is not { Length: CaeDigits } cae || !cae.All(char.IsAsciiDigit))
        {
            throw Invalid("cae", $"{CaeDigits} digits");
        }

        if (input.Document is { } document)
        {
            if (document.Type is < 0 or > MaxDocumentType)
            {
                throw Invalid("document.type", "an ARCA document type");
            }

            if (document.Number < 0)
            {
                throw Invalid("document.number", $"0 to {MaxDocumentDigits} digits");
            }
        }

        var json = Serialize(input, currency, rate, long.Parse(cae, CultureInfo.InvariantCulture));
        return new ArcaQrCode($"{ArcaEndpoints.QrUrl}?p={Convert.ToBase64String(Encoding.UTF8.GetBytes(json))}", json);
    }

    private static string Serialize(ArcaQrInput input, string currency, decimal rate, long cae)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteNumber("ver", 1);
            writer.WriteString("fecha", input.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            writer.WriteNumber("cuit", input.TaxId);
            writer.WriteNumber("ptoVta", input.SalesPoint);
            writer.WriteNumber("tipoCmp", input.VoucherType);
            writer.WriteNumber("nroCmp", input.Number);
            writer.WriteNumber("importe", Minimal(input.Total / 100m));
            writer.WriteString("moneda", currency);
            writer.WriteNumber("ctz", Minimal(rate));
            if (input.Document is { } document)
            {
                writer.WriteNumber("tipoDocRec", document.Type);
                writer.WriteNumber("nroDocRec", document.Number);
            }

            writer.WriteString("tipoCodAut", input.Authorization == ArcaQrAuthorization.Caea ? CaeaCode : CaeCode);
            writer.WriteNumber("codAut", cae);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>Quita los ceros finales (<c>121.50</c> se escribe <c>121.5</c>), como el número mínimo del original.</summary>
    private static decimal Minimal(decimal value) => value / 1.0000000000000000000000000000m;

    private static void RequireRange(string field, long value, long max)
    {
        if (value < 1 || value > max)
        {
            throw Invalid(field, $"an integer from 1 through {max.ToString(CultureInfo.InvariantCulture)}");
        }
    }

    private static ArcaValidationException Invalid(string field, string expected) =>
        new(ArcaValidationCodes.InvalidValue, $"{FieldPrefix}{field} must be {expected}.", field, expected);
}
