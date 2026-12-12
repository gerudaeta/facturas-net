using System.Globalization;
using System.Text;
using System.Xml.Linq;

namespace Facturas.Net.Internal;

/// <summary>
/// Interpreta las respuestas del padrón. Como el original, un elemento sin hijos es un valor de texto y uno con hijos es un objeto;
/// un valor repetido o único se lee siempre como lista.
/// </summary>
internal static partial class PadronParser
{
    internal const string TaxpayerResultName = "personaReturn";
    internal const string TaxIdListResultName = "idPersonaListReturn";
    private const string ActiveState = "AC";
    private const int PeriodLength = 6;
    private const int ActivityIdLength = 6;
    private const int VatTaxId = 30;
    private const int MonotributoTaxId = 20;
    private const int ExemptTaxId = 32;
    private const int NotSubjectToVatTaxId = 34;

    private static readonly Dictionary<int, ReceiverVatCondition> _vatTaxConditions = new()
    {
        [VatTaxId] = ReceiverVatCondition.RegisteredTaxpayer,
        [MonotributoTaxId] = ReceiverVatCondition.Monotributo,
        [ExemptTaxId] = ReceiverVatCondition.Exempt,
        [NotSubjectToVatTaxId] = ReceiverVatCondition.NotSubjectToVat,
    };

    // La constancia responde un CUIT inexistente dentro de errorConstancia, no como fault. Frases sin tildes y en minúsculas.
    private static readonly string[] _notFoundPhrases =
    [
        "la clave solicitada no existe",
        "no existe persona con ese id",
        "no existe persona con esa clave",
        "persona no encontrada",
        "no se encontro informacion para la clave",
    ];

    private static readonly (PadronRegime Regime, string Bucket)[] _taxBuckets =
    [
        (PadronRegime.General, "datosRegimenGeneral"),
        (PadronRegime.Monotributo, "datosMonotributo"),
    ];

    private static readonly (PadronRegime Regime, string Bucket, string Key)[] _activitySources =
    [
        (PadronRegime.General, "datosRegimenGeneral", "actividad"),
        (PadronRegime.Monotributo, "datosMonotributo", "actividad"),
        (PadronRegime.Monotributo, "datosMonotributo", "actividadMonotributista"),
    ];

    /// <summary>El resultado de la operación (<paramref name="resultName"/>) dentro del elemento del <c>Body</c>; <see langword="null"/> si falta o está vacío.</summary>
    internal static XElement? Result(XElement bodyEntry, string resultName) => Objects(bodyEntry, resultName).FirstOrDefault();

    /// <summary>Interpreta <c>personaReturn</c>; <see langword="null"/> si la constancia dice que el contribuyente no existe.</summary>
    internal static PadronTaxpayer? Taxpayer(XElement record, long requestedTaxId)
    {
        var errors = ConstanciaErrors(record);
        if (errors.Any(IsNotFound))
        {
            return null;
        }

        var general = Objects(record, "datosGenerales").FirstOrDefault();
        var taxes = Taxes(record);
        return new PadronTaxpayer(
            Text(record, "idPersona") ?? Text(general, "idPersona") ?? requestedTaxId.ToString(CultureInfo.InvariantCulture),
            Text(record, "tipoPersona") ?? Text(general, "tipoPersona"),
            Name(general),
            Address(Objects(general, "domicilioFiscal").FirstOrDefault()),
            // Una constancia con un error sin resolver puede no traer todas las inscripciones: su ausencia no prueba nada.
            errors.Count > 0 ? null : DeriveCondition(taxes),
            taxes,
            Activities(record),
            errors);
    }

    /// <summary>Interpreta <c>idPersonaListReturn</c>.</summary>
    internal static PadronTaxIdLookup TaxIds(XElement list) =>
        new([.. Children(list, "idPersona").Select(e => e.Value.Trim())]);

    private static List<string> ConstanciaErrors(XElement record) =>
        [.. Objects(record, "errorConstancia").SelectMany(c => Children(c, "error")).Where(e => !e.HasElements).Select(e => e.Value.Trim()).Where(m => m.Length > 0)];

    private static bool IsNotFound(string message)
    {
        var plain = PlainText(message);
        return _notFoundPhrases.Any(phrase => plain.Contains(phrase, StringComparison.Ordinal));
    }

    private static string PlainText(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var c in value.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                builder.Append(char.ToLowerInvariant(c));
            }
        }

        return builder.ToString();
    }

    private static List<PadronTax> Taxes(XElement record)
    {
        var taxes = new List<PadronTax>();
        foreach (var (regime, bucketName) in _taxBuckets)
        {
            foreach (var bucket in Objects(record, bucketName))
            {
                foreach (var row in Objects(bucket, "impuesto"))
                {
                    if (Integer(Text(row, "idImpuesto")) is { } id)
                    {
                        taxes.Add(new PadronTax(id, Text(row, "descripcionImpuesto"), Text(row, "estadoImpuesto")?.ToUpperInvariant(), regime));
                    }
                }
            }
        }

        return taxes;
    }

    private static List<PadronActivity> Activities(XElement record)
    {
        var activities = new List<PadronActivity>();
        var seen = new HashSet<(PadronRegime, string)>();
        foreach (var (regime, bucketName, key) in _activitySources)
        {
            foreach (var bucket in Objects(record, bucketName))
            {
                foreach (var row in Objects(bucket, key))
                {
                    if (Activity(row, regime) is { } activity && seen.Add((regime, activity.Id)))
                    {
                        activities.Add(activity);
                    }
                }
            }
        }

        return activities;
    }

    // ARCA responde el código NAES como número, que pierde el cero a la izquierda.
    private static PadronActivity? Activity(XElement row, PadronRegime regime)
    {
        var digits = new string([.. (Text(row, "idActividad") ?? "").Where(char.IsAsciiDigit)]);
        if (digits.Length == 0 || digits.All(c => c == '0'))
        {
            return null;
        }

        var period = Text(row, "periodo");
        return new PadronActivity(
            digits.PadLeft(ActivityIdLength, '0'),
            Text(row, "descripcionActividad"),
            Integer(Text(row, "orden")),
            period is { Length: PeriodLength } && period.All(char.IsAsciiDigit) ? $"{period[..4]}-{period[4..]}" : null,
            regime);
    }

    private static PadronAddress? Address(XElement? domicile)
    {
        if (domicile is null)
        {
            return null;
        }

        var address = new PadronAddress(
            NonEmpty(domicile, "direccion"),
            NonEmpty(domicile, "localidad"),
            NonEmpty(domicile, "codPostal"),
            Integer(Text(domicile, "idProvincia")),
            NonEmpty(domicile, "descripcionProvincia"));
        return address == new PadronAddress(null, null, null, null, null) ? null : address;
    }

    private static string? Name(XElement? general)
    {
        if (Text(general, "razonSocial") is { } legalName)
        {
            return legalName;
        }

        var first = Text(general, "nombre");
        var last = Text(general, "apellido");
        return (last, first) switch
        {
            (not null, not null) => $"{last} {first}".Trim(),
            (not null, null) => last,
            _ => first,
        };
    }

    // Una inscripción IVA activa decide; ninguna es consumidor final; dos distintas no las decide nadie.
    private static ReceiverVatCondition? DeriveCondition(IReadOnlyList<PadronTax> taxes)
    {
        var conditions = new HashSet<ReceiverVatCondition>();
        foreach (var tax in taxes)
        {
            if (_vatTaxConditions.TryGetValue(tax.Id, out var condition) && (tax.State is null || tax.State == ActiveState))
            {
                conditions.Add(condition);
            }
        }

        return conditions.Count switch
        {
            0 => ReceiverVatCondition.FinalConsumer,
            1 => conditions.Single(),
            _ => null,
        };
    }

    private static int? Integer(string? value) =>
        int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) ? number : null;

    private static IEnumerable<XElement> Children(XElement? parent, string name) =>
        parent?.Elements().Where(e => e.Name.LocalName == name) ?? [];

    // Hijos con nombre y con hijos propios (un "objeto" del árbol del original).
    private static IEnumerable<XElement> Objects(XElement? parent, string name) => Children(parent, name).Where(e => e.HasElements);

    // Valor de texto recortado de un hijo sin hijos propios; null si falta.
    private static string? Text(XElement? parent, string name) =>
        Children(parent, name).FirstOrDefault(e => !e.HasElements)?.Value.Trim();

    private static string? NonEmpty(XElement? parent, string name) => Text(parent, name) is { Length: > 0 } text ? text : null;
}
