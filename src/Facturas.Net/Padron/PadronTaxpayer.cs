namespace Facturas.Net;

/// <summary>Régimen bajo el que ARCA informa un impuesto o una actividad.</summary>
public enum PadronRegime
{
    /// <summary>Régimen general.</summary>
    General,

    /// <summary>Monotributo.</summary>
    Monotributo,
}

/// <summary>Un impuesto en el que está inscripto el contribuyente.</summary>
/// <param name="Id">Id de impuesto de ARCA (por ejemplo 30 es IVA).</param>
/// <param name="Description">Descripción; <see langword="null"/> si ARCA no la informa.</param>
/// <param name="State">Código de estado de ARCA en mayúsculas (<c>AC</c> es activo); <see langword="null"/> si ARCA no lo informa.</param>
/// <param name="Regime">Régimen en el que se informó.</param>
public sealed record PadronTax(int Id, string? Description, string? State, PadronRegime Regime);

/// <summary>Domicilio fiscal. Un campo que ARCA no informa queda en <see langword="null"/>.</summary>
/// <param name="Street">Dirección.</param>
/// <param name="City">Localidad.</param>
/// <param name="PostalCode">Código postal.</param>
/// <param name="ProvinceId">Código de provincia de ARCA (el de facturas e IIBB).</param>
/// <param name="Province">Nombre de la provincia.</param>
public sealed record PadronAddress(string? Street, string? City, string? PostalCode, int? ProvinceId, string? Province);

/// <summary>Una actividad económica registrada en un régimen.</summary>
/// <param name="Id">Código NAES de seis dígitos, con ceros a la izquierda (por ejemplo <c>011211</c>).</param>
/// <param name="Description">Descripción.</param>
/// <param name="Order">Orden de ARCA; <c>1</c> es la actividad principal.</param>
/// <param name="Since">Período de inicio, con formato <c>AAAA-MM</c>.</param>
/// <param name="Regime">Régimen en el que se informó.</param>
public sealed record PadronActivity(string Id, string? Description, int? Order, string? Since, PadronRegime Regime);

/// <summary>Resultado de consultar un contribuyente en el padrón A5.</summary>
/// <param name="TaxId">CUIT del contribuyente.</param>
/// <param name="PersonType">Tipo de persona de ARCA (por ejemplo <c>FISICA</c> o <c>JURIDICA</c>).</param>
/// <param name="Name">Razón social, o "apellido nombre".</param>
/// <param name="Address">Domicilio fiscal; <see langword="null"/> si ARCA no informa ninguno de sus campos.</param>
/// <param name="Condition">
/// Condición frente al IVA con la que conviene facturarle, derivada de sus inscripciones activas: 30 es responsable inscripto,
/// 20 monotributo, 32 exento y 34 no alcanzado; sin ninguna es consumidor final. <see langword="null"/> si las inscripciones se
/// contradicen o si la constancia informa errores, porque entonces pueden faltar inscripciones.
/// </param>
/// <param name="Taxes">Impuestos de ambos regímenes.</param>
/// <param name="Activities">Actividades de ambos regímenes, sin repetidas.</param>
/// <param name="Errors">Errores de la propia constancia (por ejemplo un domicilio sin resolver); vacío si no hay. Con errores no hay <paramref name="Condition"/>.</param>
public sealed record PadronTaxpayer(
    string TaxId,
    string? PersonType,
    string? Name,
    PadronAddress? Address,
    ReceiverVatCondition? Condition,
    IReadOnlyList<PadronTax> Taxes,
    IReadOnlyList<PadronActivity> Activities,
    IReadOnlyList<string> Errors)
{
    /// <summary>
    /// Arma el receptor para <see cref="ArcaClient.IssueAsync(IssueRequest, IssueOptions?, CancellationToken)"/> con el camino con nombre: <see cref="Receiver.Registered"/> para
    /// inscripto, monotributo, exento y no alcanzado, o <see cref="Receiver.FinalConsumerWithCuit"/> para consumidor final.
    /// </summary>
    /// <returns>El receptor, o <see langword="null"/> si <see cref="Condition"/> es indeterminada o el CUIT no es numérico.</returns>
    public Receiver? ToReceiver() =>
        Condition is { } condition && long.TryParse(TaxId, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var cuit)
            ? condition == ReceiverVatCondition.FinalConsumer
                ? Receiver.FinalConsumerWithCuit(cuit)
                : Receiver.Registered((RegisteredCondition)(int)condition, cuit)
            : null;
}

/// <summary>Resultado de buscar CUITs por número de documento en el padrón A13.</summary>
/// <param name="TaxIds">CUITs asociados al documento; puede estar vacío.</param>
public sealed record PadronTaxIdLookup(IReadOnlyList<string> TaxIds);
