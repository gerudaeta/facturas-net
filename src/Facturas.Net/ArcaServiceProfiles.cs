namespace Facturas.Net;

/// <summary>Versión de SOAP que habla un servicio de ARCA.</summary>
internal enum SoapVersion
{
    /// <summary>SOAP 1.1 (<c>text/xml</c> y cabecera <c>SOAPAction</c>).</summary>
    Soap11,

    /// <summary>SOAP 1.2 (<c>application/soap+xml</c> con <c>action</c> en el Content-Type).</summary>
    Soap12,
}

/// <summary>Cómo se arma el request SOAP de un servicio.</summary>
/// <param name="LogName">Nombre del servicio para logs.</param>
/// <param name="Namespace">Namespace del elemento de la operación.</param>
/// <param name="Version">Versión de SOAP.</param>
/// <param name="ActionBase">Prefijo de la acción (se le agrega el nombre de la operación); <see langword="null"/> si la acción es vacía.</param>
internal sealed record ArcaServiceProfile(string LogName, string Namespace, SoapVersion Version, string? ActionBase);

/// <summary>Tabla única de la configuración SOAP por servicio (las URLs viven en <see cref="ArcaEndpoints"/>).</summary>
internal static class ArcaServiceProfiles
{
    private static readonly ArcaServiceProfile _wsaa = new(
        "wsaa", "http://wsaa.view.sua.dvadac.desein.afip.gov", SoapVersion.Soap11, null);

    private static readonly ArcaServiceProfile _wsfe = new(
        "wsfe", "http://ar.gov.afip.dif.FEV1/", SoapVersion.Soap12, "http://ar.gov.afip.dif.FEV1/");

    private static readonly ArcaServiceProfile _wsmtxca = new(
        "wsmtxca", "http://impl.service.wsmtxca.afip.gov.ar/service/", SoapVersion.Soap11, "http://impl.service.wsmtxca.afip.gov.ar/service/");

    private static readonly ArcaServiceProfile _wsfex = new(
        "wsfex", "http://ar.gov.afip.dif.fexv1/", SoapVersion.Soap11, "http://ar.gov.afip.dif.fexv1/");

    private static readonly ArcaServiceProfile _padronA5 = new(
        "padron-a5", "http://a5.soap.ws.server.puc.sr/", SoapVersion.Soap11, null);

    private static readonly ArcaServiceProfile _padronA13 = new(
        "padron-a13", "http://a13.soap.ws.server.puc.sr/", SoapVersion.Soap11, null);

    private static readonly ArcaServiceProfile _padronA4 = new(
        "padron-a4", "http://a4.soap.ws.server.puc.sr/", SoapVersion.Soap11, null);

    private static readonly ArcaServiceProfile _padronA10 = new(
        "padron-a10", "http://a10.soap.ws.server.puc.sr/", SoapVersion.Soap11, null);

    private static readonly ArcaServiceProfile _padronA100 = new(
        "padron-a100", "http://a100.soap.ws.server.pucParam.sr/", SoapVersion.Soap11, null);

    /// <summary>Devuelve el perfil SOAP del servicio.</summary>
    /// <param name="service">Servicio de ARCA.</param>
    /// <returns>El perfil.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Si el servicio todavía no tiene transporte SOAP.</exception>
    internal static ArcaServiceProfile Get(ArcaService service) => service switch
    {
        ArcaService.Wsaa => _wsaa,
        ArcaService.Wsfe => _wsfe,
        ArcaService.Wsmtxca => _wsmtxca,
        ArcaService.Wsfex => _wsfex,
        ArcaService.PadronA5 => _padronA5,
        ArcaService.PadronA13 => _padronA13,
        ArcaService.PadronA4 => _padronA4,
        ArcaService.PadronA10 => _padronA10,
        ArcaService.PadronA100 => _padronA100,
        _ => throw new ArgumentOutOfRangeException(nameof(service), service, "The service has no SOAP profile yet."),
    };
}
