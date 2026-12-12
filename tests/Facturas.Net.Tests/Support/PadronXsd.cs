using System.Collections.Concurrent;
using System.Xml.Linq;
using System.Xml.Schema;

namespace Facturas.Net.Tests.Support;

/// <summary>XSD embebido en los WSDL oficiales del padrón (A4, A10 y A100): valida la forma y el orden de cada request generado.</summary>
internal static class PadronXsd
{
    internal const string A4 = "Padron/padron-a4.wsdl";
    internal const string A10 = "Padron/padron-a10.wsdl";
    internal const string A100 = "Padron/padron-a100.wsdl";

    private static readonly ConcurrentDictionary<string, XmlSchemaSet> _schemas = new();

    /// <summary>Valida el elemento de la operación contra el WSDL indicado; devuelve los errores (vacío si es válido).</summary>
    public static IReadOnlyList<string> Validate(string wsdl, XElement operation)
    {
        var errors = new List<string>();
        new XDocument(new XElement(operation)).Validate(_schemas.GetOrAdd(wsdl, Load), (_, e) => errors.Add(e.Message));
        return errors;
    }

    private static XmlSchemaSet Load(string wsdlPath)
    {
        // El schema de estos WSDL declara sus propios prefijos (tns, xs): es autocontenido.
        var wsdl = XDocument.Parse(Fixtures.Read(wsdlPath));
        var schemaElement = wsdl.Descendants(XName.Get("schema", "http://www.w3.org/2001/XMLSchema")).Single();
        var set = new XmlSchemaSet();
        using var reader = schemaElement.CreateReader();
        set.Add(XmlSchema.Read(reader, (_, e) => throw new InvalidOperationException(e.Message))!);
        set.Compile();
        return set;
    }
}
