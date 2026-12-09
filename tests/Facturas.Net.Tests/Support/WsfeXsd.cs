using System.Xml.Linq;
using System.Xml.Schema;

namespace Facturas.Net.Tests.Support;

/// <summary>XSD embebido en el WSDL oficial de WSFEv1: valida la forma y el orden de cada request generado.</summary>
internal static class WsfeXsd
{
    private static readonly Lazy<XmlSchemaSet> _schemas = new(Load);

    /// <summary>Valida el elemento de la operación; devuelve los errores (vacío si es válido).</summary>
    public static IReadOnlyList<string> Validate(XElement operation)
    {
        var errors = new List<string>();
        new XDocument(new XElement(operation)).Validate(_schemas.Value, (_, e) => errors.Add(e.Message));
        return errors;
    }

    private static XmlSchemaSet Load()
    {
        var wsdl = XDocument.Parse(Fixtures.Read("Wsfe/wsfev1.wsdl"));
        var schemaElement = wsdl.Descendants(XName.Get("schema", "http://www.w3.org/2001/XMLSchema")).Single();
        // El schema usa los prefijos s: y tns: declarados en wsdl:definitions: se copian para que sea autocontenido.
        var copy = new XElement(schemaElement);
        copy.SetAttributeValue(XNamespace.Xmlns + "s", "http://www.w3.org/2001/XMLSchema");
        copy.SetAttributeValue(XNamespace.Xmlns + "tns", WsfeHarness.Namespace);
        var set = new XmlSchemaSet();
        using var reader = copy.CreateReader();
        set.Add(XmlSchema.Read(reader, (_, e) => throw new InvalidOperationException(e.Message))!);
        set.Compile();
        return set;
    }
}
