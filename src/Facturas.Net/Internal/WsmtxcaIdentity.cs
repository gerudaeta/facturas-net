using System.Globalization;
using System.Xml.Linq;

namespace Facturas.Net.Internal;

/// <summary>
/// Compara el <c>comprobanteCAERequest</c> que se envió con el comprobante que WSMTXCA consultó (<c>matchWsmtxcaDetails</c> del SDK original). Compara
/// evidencia de la red, nunca inyecta lo esperado en la consulta: lo que ARCA no informó es <see cref="IdentityVerdict.Incomplete"/>, lo que informa
/// distinto o de más es <see cref="IdentityVerdict.Conflict"/>. Las listas de un solo elemento, las claves de texto y los números como texto se normalizan.
/// </summary>
internal static class WsmtxcaIdentity
{
    /// <summary>Razón de un veredicto distinto de <see cref="IdentityVerdict.Match"/>.</summary>
    internal const string Reason = "WSMTXCA consultation does not match the complete reserved request";

    private const string DocumentTypeKey = "codigoTipoDocumento";
    private const string DocumentNumberKey = "numeroDocumento";
    private const string UnidentifiedNumber = "0";

    // Claves del request que el original deja en el objeto aunque no tengan valor: lo que ARCA devuelva en ellas tiene que estar vacío.
    private static readonly string[] _optionalKeys =
    [
        DocumentTypeKey, DocumentNumberKey, "cotizacionMoneda", "fechaServicioDesde", "fechaServicioHasta", "fechaVencimientoPago",
        "arrayComprobantesAsociados", "periodoComprobantesAsociados", "arrayCompradores", "arraySubtotalesIVA", "arrayDatosAdicionales", "arrayActividades",
    ];

    private static readonly HashSet<string> _listKeys = ["item", "comprobanteAsociado", "otroTributo", "subtotalIVA", "datoAdicional", "actividad", "comprador"];

    private static readonly HashSet<string> _textKeys = ["codigo", "descripcion", "codigoMtx", "c1", "c2", "c3", "c4", "c5", "c6", "codigoMoneda", "cancelaEnMismaMonedaExtranjera"];

    private static readonly IdentityMatch _match = new(IdentityVerdict.Match);
    private static readonly IdentityMatch _conflict = new(IdentityVerdict.Conflict, Reason);
    private static readonly IdentityMatch _incomplete = new(IdentityVerdict.Incomplete, Reason);

    /// <summary>Compara el request (con su número) con el comprobante consultado.</summary>
    /// <param name="sent">El request que se envió, con su número.</param>
    /// <param name="raw">El elemento del comprobante tal como lo informó ARCA.</param>
    internal static IdentityMatch Match(WsmtxcaVoucher sent, XElement? raw)
    {
        ArgumentNullException.ThrowIfNull(sent);
        if (raw is null)
        {
            return _incomplete;
        }

        var request = WsmtxcaRequestBuilder.Voucher(sent);
        var incomplete = false;
        foreach (var key in request.Elements().Select(e => e.Name.LocalName).Concat(_optionalKeys.Where(k => Of(request, k) is null)))
        {
            var actual = Of(raw, key);
            if (Of(request, key) is not { } expected)
            {
                if (!(IsEmpty(actual) || UnidentifiedEcho(sent, key, actual)))
                {
                    return _conflict;
                }

                continue;
            }

            switch (Compare(expected, actual))
            {
                case IdentityVerdict.Conflict:
                    return _conflict;
                case IdentityVerdict.Incomplete:
                    incomplete = true;
                    break;
            }
        }

        return incomplete ? _incomplete : _match;
    }

    private static XElement? Of(XElement parent, string name) => parent.Elements().FirstOrDefault(e => e.Name.LocalName == name);

    // Un receptor sin identificar se omite del request; ARCA puede devolver su propio 99/0. Cualquier otro documento es otro comprobante.
    private static bool UnidentifiedEcho(WsmtxcaVoucher sent, string key, XElement? actual) =>
        sent.DocumentType == (int)DocumentType.FinalConsumer
        && actual is not null
        && key switch
        {
            DocumentTypeKey => actual.Value.Trim() == ((int)DocumentType.FinalConsumer).ToString(CultureInfo.InvariantCulture),
            DocumentNumberKey => actual.Value.Trim() == UnidentifiedNumber,
            _ => false,
        };

    private static bool IsEmpty(XElement? element) =>
        element is null || (element.HasElements ? element.Elements().All(IsEmpty) : string.IsNullOrWhiteSpace(element.Value));

    private static IdentityVerdict Compare(XElement expected, XElement? actual)
    {
        if (actual is null)
        {
            return IdentityVerdict.Incomplete;
        }

        if (!expected.HasElements)
        {
            return !actual.HasElements && SameLeaf(expected.Name.LocalName, expected.Value, actual.Value) ? IdentityVerdict.Match : IdentityVerdict.Conflict;
        }

        if (!actual.HasElements)
        {
            return IdentityVerdict.Conflict;
        }

        var names = expected.Elements().Select(e => e.Name.LocalName).Distinct().ToList();
        if (actual.Elements().Any(a => !names.Contains(a.Name.LocalName) && !IsEmpty(a)))
        {
            return IdentityVerdict.Conflict;
        }

        var incomplete = false;
        foreach (var name in names)
        {
            var wanted = expected.Elements().Where(e => e.Name.LocalName == name).ToList();
            var found = actual.Elements().Where(e => e.Name.LocalName == name).ToList();
            if (!_listKeys.Contains(name) && found.Count > 1)
            {
                return IdentityVerdict.Conflict;
            }

            for (var index = 0; index < Math.Max(wanted.Count, found.Count); index++)
            {
                if (index >= wanted.Count)
                {
                    // Una fila de más que no está vacía es otra cosa que lo enviado.
                    if (!IsEmpty(found[index]))
                    {
                        return IdentityVerdict.Conflict;
                    }

                    continue;
                }

                switch (Compare(wanted[index], index < found.Count ? found[index] : null))
                {
                    case IdentityVerdict.Conflict:
                        return IdentityVerdict.Conflict;
                    case IdentityVerdict.Incomplete:
                        incomplete = true;
                        break;
                }
            }
        }

        return incomplete ? IdentityVerdict.Incomplete : IdentityVerdict.Match;
    }

    // Los textos se comparan tal cual; el resto, como número si ambos lo son (100 y "100.00" son lo mismo) y si no, como texto.
    private static bool SameLeaf(string key, string expected, string actual)
    {
        expected = expected.Trim();
        actual = actual.Trim();
        if (_textKeys.Contains(key))
        {
            return expected == actual;
        }

        return IsPlainNumber(expected) && IsPlainNumber(actual)
            && decimal.TryParse(expected, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var left)
            && decimal.TryParse(actual, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var right)
                ? left == right
                : expected == actual;
    }

    // Dígitos con una parte decimal opcional, sin signo ni exponente.
    private static bool IsPlainNumber(string text)
    {
        var dot = text.IndexOf('.', StringComparison.Ordinal);
        var whole = dot < 0 ? text : text[..dot];
        var fraction = dot < 0 ? null : text[(dot + 1)..];
        return whole.Length > 0 && whole.All(char.IsAsciiDigit) && (fraction is null || (fraction.Length > 0 && fraction.All(char.IsAsciiDigit)));
    }
}
