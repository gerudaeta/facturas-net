namespace Facturas.Net;

/// <summary>URLs de los servicios web de ARCA.</summary>
public static class ArcaEndpoints
{
    /// <summary>URL base a la que apunta el QR de todo comprobante impreso, según la especificación v1 de ARCA.</summary>
    public const string QrUrl = "https://www.arca.gob.ar/fe/qr/";

    /// <summary>Página donde el contribuyente ingresa a ARCA con su clave fiscal.</summary>
    public const string TaxpayerLoginUrl = "https://auth.afip.gob.ar/contribuyente_/login.xhtml";

    /// <summary>Devuelve la URL del servicio indicado para el entorno indicado.</summary>
    /// <param name="service">Servicio de ARCA.</param>
    /// <param name="environment">Entorno de ARCA.</param>
    /// <returns>La URL absoluta del endpoint SOAP.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Si el servicio o el entorno no están definidos.</exception>
    public static Uri GetUrl(ArcaService service, ArcaEnvironment environment)
    {
        var production = environment switch
        {
            ArcaEnvironment.Production => true,
            ArcaEnvironment.Test => false,
            _ => throw new ArgumentOutOfRangeException(nameof(environment), environment, null),
        };

        var url = service switch
        {
            ArcaService.Wsaa => production
                ? "https://wsaa.afip.gov.ar/ws/services/LoginCms"
                : "https://wsaahomo.afip.gov.ar/ws/services/LoginCms",
            ArcaService.Wsfe => production
                ? "https://servicios1.afip.gov.ar/wsfev1/service.asmx"
                : "https://wswhomo.afip.gov.ar/wsfev1/service.asmx",
            ArcaService.Wsmtxca => production
                ? "https://serviciosjava.afip.gov.ar/wsmtxca/services/MTXCAService"
                : "https://fwshomo.afip.gov.ar/wsmtxca/services/MTXCAService",
            ArcaService.Wsfex => production
                ? "https://servicios1.afip.gov.ar/wsfexv1/service.asmx"
                : "https://wswhomo.afip.gov.ar/wsfexv1/service.asmx",
            ArcaService.PadronA5 => production
                ? "https://aws.afip.gov.ar/sr-padron/webservices/personaServiceA5"
                : "https://awshomo.afip.gov.ar/sr-padron/webservices/personaServiceA5",
            ArcaService.PadronA13 => production
                ? "https://aws.afip.gov.ar/sr-padron/webservices/personaServiceA13"
                : "https://awshomo.afip.gov.ar/sr-padron/webservices/personaServiceA13",
            ArcaService.PadronA4 => production
                ? "https://aws.afip.gov.ar/sr-padron/webservices/personaServiceA4"
                : "https://awshomo.afip.gov.ar/sr-padron/webservices/personaServiceA4",
            ArcaService.PadronA10 => production
                ? "https://aws.afip.gov.ar/sr-padron/webservices/personaServiceA10"
                : "https://awshomo.afip.gov.ar/sr-padron/webservices/personaServiceA10",
            ArcaService.PadronA100 => production
                ? "https://aws.afip.gov.ar/sr-parametros/webservices/parameterServiceA100"
                : "https://awshomo.afip.gov.ar/sr-parametros/webservices/parameterServiceA100",
            _ => throw new ArgumentOutOfRangeException(nameof(service), service, null),
        };

        return new Uri(url);
    }
}
