using System.Globalization;

namespace Facturas.Net.Internal;

/// <summary>Arma el TRA (<c>loginTicketRequest</c>) con el mismo texto que el SDK original.</summary>
internal static class LoginTicketRequest
{
    private const int MarginMinutes = 5;
    private const string TimestampFormat = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";
    private const string ZeroMilliseconds = ".000Z";
    private const string WholeSecondSuffix = "Z";

    /// <summary>Identificador del servicio en WSAA para un servicio del SDK.</summary>
    /// <param name="service">Servicio de destino del ticket.</param>
    /// <returns>El valor del elemento <c>service</c> del TRA.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Si el servicio no se autentica contra WSAA.</exception>
    internal static string ServiceId(ArcaService service) => service switch
    {
        ArcaService.Wsfe => "wsfe",
        ArcaService.Wsmtxca => "wsmtxca",
        ArcaService.Wsfex => "wsfex",
        ArcaService.PadronA5 => "ws_sr_constancia_inscripcion",
        ArcaService.PadronA13 => "ws_sr_padron_a13",
        ArcaService.PadronA4 => "ws_sr_padron_a4",
        ArcaService.PadronA10 => "ws_sr_padron_a10",
        ArcaService.PadronA100 => "ws_sr_padron_a100",
        _ => throw new ArgumentOutOfRangeException(nameof(service), service, "The service does not use a WSAA ticket."),
    };

    /// <summary>Genera el XML del TRA: generación 5 minutos atrás y expiración 5 minutos adelante, en UTC.</summary>
    /// <param name="service">Servicio de destino del ticket.</param>
    /// <param name="now">Instante actual.</param>
    /// <returns>El texto XML del TRA.</returns>
    internal static string Build(ArcaService service, DateTimeOffset now)
    {
        var uniqueId = now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        var generation = Format(now.AddMinutes(-MarginMinutes));
        var expiration = Format(now.AddMinutes(MarginMinutes));
        return $"<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<loginTicketRequest version=\"1.0\">\n  <header>\n    <uniqueId>{uniqueId}</uniqueId>\n    <generationTime>{generation}</generationTime>\n    <expirationTime>{expiration}</expirationTime>\n  </header>\n  <service>{ServiceId(service)}</service>\n</loginTicketRequest>";
    }

    // Igual que toISOString().replace(".000Z", "Z") del original.
    private static string Format(DateTimeOffset value)
    {
        var text = value.UtcDateTime.ToString(TimestampFormat, CultureInfo.InvariantCulture);
        return text.EndsWith(ZeroMilliseconds, StringComparison.Ordinal)
            ? string.Concat(text.AsSpan(0, text.Length - ZeroMilliseconds.Length), WholeSecondSuffix)
            : text;
    }
}
