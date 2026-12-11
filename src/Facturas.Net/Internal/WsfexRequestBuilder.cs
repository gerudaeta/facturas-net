using System.Globalization;
using System.Xml.Linq;

namespace Facturas.Net.Internal;

/// <summary>
/// Arma los requests de WSFEX. Todos los elementos van en el namespace del servicio y <c>Auth</c> (<c>Token</c>, <c>Sign</c>, <c>Cuit</c>) es siempre el primer
/// hijo de la operación. La capitalización de cada elemento se copia literal del original (por ejemplo <c>Cbte_tipo</c> en <c>FEXGetCMP</c> pero <c>Cbte_Tipo</c> dentro
/// de <c>Auth</c> en <c>FEXGetLast_CMP</c>).
/// </summary>
internal static class WsfexRequestBuilder
{
    internal const string LastRequestIdOperation = "FEXGetLast_ID";
    internal const string LastVoucherOperation = "FEXGetLast_CMP";
    internal const string VoucherQueryOperation = "FEXGetCMP";
    internal const string SalesPointsOperation = "FEXGetPARAM_PtoVenta";
    internal const string CountriesOperation = "FEXGetPARAM_DST_pais";
    internal const string CountryTaxIdsOperation = "FEXGetPARAM_DST_CUIT";
    internal const string CurrenciesOperation = "FEXGetPARAM_MON";
    internal const string IncotermsOperation = "FEXGetPARAM_Incoterms";
    internal const string UnitsOperation = "FEXGetPARAM_UMed";
    internal const string LanguagesOperation = "FEXGetPARAM_Idiomas";
    internal const string VoucherTypesOperation = "FEXGetPARAM_Cbte_Tipo";
    internal const string ExportTypesOperation = "FEXGetPARAM_Tipo_Expo";
    internal const string ActivitiesOperation = "FEXGetPARAM_Actividades";
    internal const string ExchangeRateOperation = "FEXGetPARAM_Ctz";
    internal const string PermitCheckOperation = "FEXCheck_Permiso";
    private const string QuotationDateFormat = "yyyy-MM-dd";
    private static readonly XNamespace _ns = ArcaServiceProfiles.Get(ArcaService.Wsfex).Namespace;

    /// <summary>Elemento hijo de una operación, en el namespace del servicio.</summary>
    internal static XElement Element(string name, params object?[] content) => new(_ns + name, content);

    /// <summary>
    /// El elemento de la operación con <c>Auth</c> primero. <paramref name="authExtras"/> viaja dentro de <c>Auth</c> después del <c>Cuit</c>
    /// (solo <c>FEXGetLast_CMP</c> lo usa); el contenido nulo se ignora.
    /// </summary>
    internal static XElement Operation(string name, WsaaTicket ticket, long taxId, XElement[] authExtras, params object?[] content) =>
        new(
            _ns + name,
            new XElement(_ns + "Auth", Element("Token", ticket.Token), Element("Sign", ticket.Sign), Element("Cuit", taxId), authExtras),
            content);

    /// <summary>El punto de venta y el tipo viajan dentro de <c>Auth</c>, no como hijos de la operación.</summary>
    internal static XElement[] LastVoucherAuthExtras(int salesPoint, int voucherType) =>
        [Element("Pto_venta", salesPoint), Element("Cbte_Tipo", voucherType)];

    /// <summary><c>ClsFEXGetCMP</c> escribe <c>Cbte_tipo</c> en minúscula; la <c>Cbte_Tipo</c> del manual el servidor la descarta y consulta el tipo 0.</summary>
    internal static XElement VoucherQuery(int salesPoint, int voucherType, long number) =>
        Element("Cmp", Element("Cbte_tipo", voucherType), Element("Punto_vta", salesPoint), Element("Cbte_nro", number));

    /// <summary><c>FchCotiz</c> es la única fecha de WSFEX en formato <c>AAAA-MM-DD</c> (error 1003).</summary>
    internal static object?[] ExchangeRate(string currencyId, DateOnly? date) =>
        [Element("Mon_id", currencyId), date is { } day ? Element("FchCotiz", day.ToString(QuotationDateFormat, CultureInfo.InvariantCulture)) : null];

    internal static object?[] PermitCheck(string permitId, int destination) =>
        [Element("ID_Permiso", permitId), Element("Dst_merc", destination)];
}
