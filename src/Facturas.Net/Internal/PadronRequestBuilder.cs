using System.Xml.Linq;

namespace Facturas.Net.Internal;

/// <summary>
/// Arma los requests del padrón: el elemento se llama como la operación, declara el namespace del servicio con el prefijo <c>tns</c> y
/// sus hijos van sin namespace.
/// </summary>
internal static class PadronRequestBuilder
{
    internal const string TaxpayerOperation = "getPersona_v2";
    internal const string TaxIdByDocumentOperation = "getIdPersonaListByDocumento";
    private const string NamespacePrefix = "tns";

    internal static XElement Taxpayer(WsaaTicket ticket, long representedTaxId, long taxId) =>
        Operation(ArcaService.PadronA5, TaxpayerOperation, ticket, representedTaxId, Child("idPersona", taxId));

    internal static XElement TaxIdByDocument(WsaaTicket ticket, long representedTaxId, long documentNumber) =>
        Operation(ArcaService.PadronA13, TaxIdByDocumentOperation, ticket, representedTaxId, Child("documento", documentNumber.ToString(System.Globalization.CultureInfo.InvariantCulture)));

    private static XElement Child(string name, object value) => new(XNamespace.None + name, value);

    private static XElement Operation(ArcaService service, string name, WsaaTicket ticket, long representedTaxId, XElement last)
    {
        var ns = XNamespace.Get(ArcaServiceProfiles.Get(service).Namespace);
        return new XElement(
            ns + name,
            new XAttribute(XNamespace.Xmlns + NamespacePrefix, ns),
            Child("token", ticket.Token),
            Child("sign", ticket.Sign),
            Child("cuitRepresentada", representedTaxId),
            last);
    }
}
