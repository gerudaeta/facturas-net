using System.Globalization;
using System.Xml.Linq;

namespace Facturas.Net.Internal;

/// <summary>
/// Interpreta las respuestas de los padrones A4, A10 y A100. Mapeo fiel al WSDL: un elemento que no viene es <see langword="null"/>, uno
/// repetido es una lista y el texto vacío cuenta como ausente. Los nombres se leen sin mirar el namespace.
/// </summary>
internal static partial class PadronParser
{
    internal const string ParameterCollectionResultName = "parameterCollectionReturn";
    private const int DatePartLength = 10;
    private const string DateFormat = "yyyy-MM-dd";

    /// <summary>Interpreta <c>personaReturn</c> de A10; <see langword="null"/> si no trae <c>persona</c>.</summary>
    internal static PadronTaxpayerSummary? Summary(XElement record)
    {
        if (Objects(record, "persona").FirstOrDefault() is not { } persona)
        {
            return null;
        }

        return new PadronTaxpayerSummary(
            Metadata(record),
            NonEmpty(persona, "idPersona"),
            NonEmpty(persona, "tipoPersona"),
            NonEmpty(persona, "tipoClave"),
            NonEmpty(persona, "estadoClave"),
            NonEmpty(persona, "nombre"),
            NonEmpty(persona, "apellido"),
            NonEmpty(persona, "razonSocial"),
            NonEmpty(persona, "tipoDocumento"),
            NonEmpty(persona, "numeroDocumento"),
            Long(Text(persona, "idActividadPrincipal")),
            NonEmpty(persona, "descripcionActividadPrincipal"),
            Dependency(persona),
            [.. Objects(persona, "domicilio").Select(SummaryAddress)],
            LongList(persona, "claveInactivaAsociada"));
    }

    /// <summary>Interpreta <c>personaReturn</c> de A4; <see langword="null"/> si no trae <c>persona</c>.</summary>
    internal static PadronTaxpayerRecord? TaxpayerRecord(XElement record)
    {
        if (Objects(record, "persona").FirstOrDefault() is not { } persona)
        {
            return null;
        }

        return new PadronTaxpayerRecord(
            Metadata(record),
            NonEmpty(persona, "idPersona"),
            NonEmpty(persona, "tipoPersona"),
            NonEmpty(persona, "tipoClave"),
            NonEmpty(persona, "estadoClave"),
            NonEmpty(persona, "nombre"),
            NonEmpty(persona, "apellido"),
            NonEmpty(persona, "razonSocial"),
            NonEmpty(persona, "tipoDocumento"),
            NonEmpty(persona, "numeroDocumento"),
            NonEmpty(persona, "sexo"),
            NonEmpty(persona, "formaJuridica"),
            Integer(Text(persona, "mesCierre")),
            Date(Text(persona, "fechaInscripcion")),
            Date(Text(persona, "fechaContratoSocial")),
            Date(Text(persona, "fechaFallecimiento")),
            Date(Text(persona, "fechaNacimiento")),
            Date(Text(persona, "fechaJubilado")),
            Date(Text(persona, "fechaVencimientoMigracion")),
            Decimal(Text(persona, "porcentajeCapitalNacional")),
            Integer(Text(persona, "leyJubilacion")),
            NonEmpty(persona, "numeroInscripcion"),
            NonEmpty(persona, "organismoInscripcion"),
            NonEmpty(persona, "localidadInscripcion"),
            NonEmpty(persona, "provinciaInscripcion"),
            NonEmpty(persona, "tipoResidencia"),
            Integer(Text(persona, "cantidadSociosEmpresaMono")),
            NonEmpty(persona, "tipoOrganismoOriginante"),
            NonEmpty(persona, "organismoOriginante"),
            Dependency(persona),
            [.. Objects(persona, "actividad").Select(RecordActivity)],
            [.. Objects(persona, "domicilio").Select(RecordAddress)],
            [.. Objects(persona, "impuesto").Select(RecordTax)],
            [.. Objects(persona, "categoria").Select(RecordCategory)],
            [.. Objects(persona, "regimen").Select(RecordRegime)],
            [.. Objects(persona, "relacion").Select(RecordRelation)],
            [.. Objects(persona, "telefono").Select(RecordPhone)],
            [.. Objects(persona, "email").Select(RecordEmail)],
            LongList(persona, "claveInactivaAsociada"));
    }

    private static PadronRecordActivity RecordActivity(XElement row) => new(
        Long(Text(row, "idActividad")),
        NonEmpty(row, "descripcionActividad"),
        Integer(Text(row, "nomenclador")),
        Integer(Text(row, "orden")),
        Integer(Text(row, "periodo")));

    private static PadronRecordAddress RecordAddress(XElement row) => new(
        NonEmpty(row, "tipoDomicilio"),
        NonEmpty(row, "direccion"),
        NonEmpty(row, "localidad"),
        NonEmpty(row, "codPostal"),
        Integer(Text(row, "idProvincia")),
        NonEmpty(row, "descripcionProvincia"),
        Integer(Text(row, "orden")),
        NonEmpty(row, "tipoDatoAdicional"),
        NonEmpty(row, "datoAdicional"));

    private static PadronRecordTax RecordTax(XElement row) => new(
        Integer(Text(row, "idImpuesto")),
        NonEmpty(row, "descripcionImpuesto"),
        NonEmpty(row, "estado"),
        Date(Text(row, "ffInscripcion")),
        Integer(Text(row, "periodo")),
        Integer(Text(row, "diaPeriodo")));

    private static PadronRecordCategory RecordCategory(XElement row) => new(
        NonEmpty(row, "descripcionCategoria"),
        NonEmpty(row, "estado"),
        Integer(Text(row, "idCategoria")),
        Integer(Text(row, "idImpuesto")),
        Integer(Text(row, "periodo")));

    private static PadronRecordRegime RecordRegime(XElement row) => new(
        NonEmpty(row, "descripcionRegimen"),
        NonEmpty(row, "estado"),
        Integer(Text(row, "idImpuesto")),
        Integer(Text(row, "idRegimen")),
        Integer(Text(row, "periodo")),
        Integer(Text(row, "diaPeriodo")),
        NonEmpty(row, "tipoRegimen"));

    private static PadronRecordRelation RecordRelation(XElement row) => new(
        Date(Text(row, "ffRelacion")),
        Date(Text(row, "ffVencimiento")),
        NonEmpty(row, "idPersona"),
        NonEmpty(row, "idPersonaAsociada"),
        NonEmpty(row, "subtipoRelacion"),
        NonEmpty(row, "tipoRelacion"));

    private static PadronRecordPhone RecordPhone(XElement row) => new(
        Long(Text(row, "numero")),
        NonEmpty(row, "tipoLinea"),
        NonEmpty(row, "tipoTelefono"));

    private static PadronRecordEmail RecordEmail(XElement row) => new(
        NonEmpty(row, "direccion"),
        NonEmpty(row, "estado"),
        NonEmpty(row, "tipoEmail"));

    /// <summary>Interpreta <c>parameterCollectionReturn</c> de A100; sin él, una colección vacía con el nombre pedido.</summary>
    internal static PadronParameterCollection ParameterCollection(XElement? record, string requestedName)
    {
        var collection = Objects(record, "parameterCollection").FirstOrDefault();
        return new PadronParameterCollection(
            NonEmpty(collection, "name") ?? requestedName,
            [.. Objects(collection, "parameterList").Select(Parameter)],
            record is null ? null : Metadata(record));
    }

    // El ejemplo del manual escribe "decription"; el WSDL dice "description". Se acepta la del WSDL y, si falta, la otra.
    private static PadronParameter Parameter(XElement row) => new(
        NonEmpty(row, "id"),
        NonEmpty(row, "description") ?? NonEmpty(row, "decription"),
        [.. Objects(row, "attributeList").Select(a => new PadronParameterAttribute(NonEmpty(a, "name"), NonEmpty(a, "value")))]);

    private static PadronResponseMetadata? Metadata(XElement record) =>
        Objects(record, "metadata").FirstOrDefault() is { } metadata
            ? new PadronResponseMetadata(Timestamp(Text(metadata, "fechaHora")), NonEmpty(metadata, "servidor"))
            : null;

    private static PadronDependency? Dependency(XElement persona) =>
        Objects(persona, "dependencia").FirstOrDefault() is { } dependency
            ? new PadronDependency(Integer(Text(dependency, "idDependencia")), NonEmpty(dependency, "descripcionDependencia"))
            : null;

    private static PadronSummaryAddress SummaryAddress(XElement domicile) => new(
        NonEmpty(domicile, "tipoDomicilio"),
        NonEmpty(domicile, "direccion"),
        NonEmpty(domicile, "localidad"),
        NonEmpty(domicile, "codPostal"),
        Integer(Text(domicile, "idProvincia")),
        NonEmpty(domicile, "descripcionProvincia"),
        NonEmpty(domicile, "tipoDatoAdicional"),
        NonEmpty(domicile, "datoAdicional"));

    private static List<long> LongList(XElement parent, string name) =>
        [.. Children(parent, name).Where(e => !e.HasElements).Select(e => Long(e.Value.Trim())).OfType<long>()];

    private static long? Long(string? value) =>
        long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) ? number : null;

    private static decimal? Decimal(string? value) =>
        decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : null;

    // xs:dateTime con offset: se toma la fecha tal como viene escrita, sin convertir de zona.
    private static DateOnly? Date(string? value) =>
        value is { Length: >= DatePartLength } && DateOnly.TryParseExact(value[..DatePartLength], DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;

    private static DateTimeOffset? Timestamp(string? value) =>
        DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var timestamp) ? timestamp : null;
}
