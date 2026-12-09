using System.Text.RegularExpressions;

namespace Facturas.Net.Cli;

/// <summary>Una fila de la tabla de diagnósticos publicada.</summary>
internal enum CliDiagnosisKey
{
    ConfigTaxId,
    ConfigTaxIdUnknown,
    ConfigEnvironment,
    ConfigPem,
    ConfigFilesAmbiguous,
    ConfigFilesMissingCertificate,
    ConfigFilesMissingKey,
    CertInvalid,
    CertTaxIdMismatch,
    CertMismatch,
    CertExpired,
    WsaaCertExpired,
    WsaaCertUntrusted,
    WsaaSignInvalid,
    WsaaNotAuthorized,
    WsaaAlreadyAuthenticated,
    WsaaClockSkew,
    WsaaTransport,
    WsfeMissingRelationship,
    WsfeUnauthorizedComputer,
    WsfeInvalidToken,
    WsfeAuthenticationRejected,
    WsfeServiceError,
    SalesPointMissing,
    SalesPointNone,
    SalesPointBlocked,
}

/// <summary>Qué salió mal y la página y la acción que lo arreglan, en castellano.</summary>
/// <param name="Diagnosis">Qué pasó.</param>
/// <param name="Fix">Qué hacer; no toda fila tiene una.</param>
internal sealed record CliDiagnosis(string Diagnosis, string? Fix = null);

/// <summary>Valores que reemplazan los <c>{marcadores}</c> de una fila.</summary>
internal sealed record DiagnosisValues
{
    public string? CertificateTaxId { get; init; }

    public string? Date { get; init; }

    public string? File { get; init; }

    public string? Files { get; init; }

    public string? Host { get; init; }

    public string? Message { get; init; }

    public string? MissingFile { get; init; }

    public int? SalesPoint { get; init; }

    public string? TaxId { get; init; }
}

/// <summary>Los códigos de falta de WSAA que la CLI sabe nombrar, sin el prefijo de espacio de nombres SOAP.</summary>
internal static class WsaaFaultCodes
{
    public const string CertExpired = "cms.cert.expired";
    public const string CertUntrusted = "cms.cert.untrusted";
    public const string CertInvalid = "cms.cert.invalid";
    public const string CertNotFound = "cms.cert.notfound";
    public const string CmsBad = "cms.bad";
    public const string SignInvalid = "cms.sign.invalid";
    public const string NotAuthorized = "coe.notauthorized";
    public const string AlreadyAuthenticated = "coe.alreadyauthenticated";
    public const string GenerationTimeInvalid = "xml.generationtime.invalid";
    public const string ExpirationTimeInvalid = "xml.expirationtime.invalid";
    public const string ExpirationTimeExpired = "xml.expirationtime.expired";
    public const string ExpirationTimePrefix = "xml.expirationtime.";
}

/// <summary>
/// La tabla de diagnósticos: cada falla que la CLI sabe nombrar tiene exactamente una fila y cada fila tiene su test.
/// Nada de acá interpola un PEM, un token ni una firma.
/// </summary>
internal static partial class Diagnoses
{
    private const char NamespaceSeparator = ':';

    private static readonly Dictionary<CliDiagnosisKey, CliDiagnosis> _table = new()
    {
        [CliDiagnosisKey.ConfigTaxId] = new($"Falta el CUIT.", $"export {ArcaEnvironmentVariables.TaxId}=20123456786"),
        [CliDiagnosisKey.ConfigTaxIdUnknown] = new(
            "El certificado no dice de qué CUIT es.",
            $"Pasá --cuit 20123456786 o definí {ArcaEnvironmentVariables.TaxId}."),
        [CliDiagnosisKey.ConfigEnvironment] = new("Falta el entorno.", $"export {ArcaEnvironmentVariables.Environment}=test"),
        [CliDiagnosisKey.ConfigPem] = new(
            "Falta el certificado o la clave.",
            "Guardá arca-<entorno>.crt y arca-<entorno>.key acá, o pasá --cert y --key, o definí las variables ARCA_*_PEM."),
        [CliDiagnosisKey.ConfigFilesAmbiguous] = new(
            "Están {files} en este directorio y no sé cuál querés.",
            "Elegí con --env test o --env production."),
        [CliDiagnosisKey.ConfigFilesMissingCertificate] = new(
            "Está {file} pero falta {missingFile}.",
            "Descargá el certificado de ARCA y guardalo acá como {missingFile}."),
        [CliDiagnosisKey.ConfigFilesMissingKey] = new(
            "Está {file} pero falta {missingFile}.",
            "Poné acá la clave con la que generaste el CSR, o pasá --key."),
        [CliDiagnosisKey.CertInvalid] = new(
            "El archivo no es un PEM válido.",
            "Revisá que copiaste el bloque completo, con BEGIN y END."),
        [CliDiagnosisKey.CertTaxIdMismatch] = new(
            "El certificado es del CUIT {certificateTaxId} y el configurado es {taxId}.",
            $"Usá el certificado de ese CUIT, o corregí --cuit o {ArcaEnvironmentVariables.TaxId}."),
        [CliDiagnosisKey.CertMismatch] = new(
            "La clave privada no corresponde a este certificado.",
            "Usá la clave con la que generaste el CSR (arca-<entorno>.key)."),
        [CliDiagnosisKey.CertExpired] = new(
            "El certificado venció el {date}.",
            "Generá un CSR nuevo con facturas-net init y renovalo en ARCA."),
        [CliDiagnosisKey.WsaaCertExpired] = new(
            "El certificado venció.",
            "Generá un CSR nuevo con facturas-net init y renovalo en ARCA."),
        [CliDiagnosisKey.WsaaCertUntrusted] = new(
            "ARCA no reconoce este certificado en este entorno.",
            $"Homologación y producción tienen certificados propios; revisá {ArcaEnvironmentVariables.Environment}."),
        [CliDiagnosisKey.WsaaSignInvalid] = new(
            "La firma del pedido no es válida.",
            "La clave no corresponde al certificado, o el PEM está truncado."),
        [CliDiagnosisKey.WsaaNotAuthorized] = new(
            "El certificado no está autorizado para wsfe.",
            $"{ArcaPages.WsassService} → {ArcaPages.WsassAuthorizeService} (homologación) / {ArcaPages.Relationships} (producción)."),
        [CliDiagnosisKey.WsaaAlreadyAuthenticated] = new(
            "Ya hay un ticket vigente para este certificado.",
            "Otro proceso o máquina tiene el ticket vigente. Esperá unos minutos (2 en producción, 10 en homologación) y volvé a probar, o corré check desde donde lo pediste."),
        [CliDiagnosisKey.WsaaClockSkew] = new(
            "La hora de tu máquina difiere de la de ARCA.",
            "Sincronizá el reloj (NTP) y volvé a probar."),
        [CliDiagnosisKey.WsaaTransport] = new(
            "No se pudo conectar con {host}.",
            "Revisá red, proxy o firewall; ARCA homologación suele caerse los fines de semana."),
        [CliDiagnosisKey.WsfeMissingRelationship] = new(
            "El certificado no tiene la relación con Facturación Electrónica.",
            $"{ArcaPages.Relationships} → {ArcaPages.RelationshipsPath}."),
        [CliDiagnosisKey.WsfeUnauthorizedComputer] = new(
            "El certificado o computador no está autorizado.",
            "Verificá que el alias esté asociado al servicio en este entorno."),
        [CliDiagnosisKey.WsfeInvalidToken] = new(
            "El ticket fue rechazado.",
            "Volvé a ejecutar check; si persiste, revisá el reloj."),
        [CliDiagnosisKey.WsfeAuthenticationRejected] = new(
            "ARCA denegó el acceso al servicio.",
            "Revisá entorno y relación del certificado."),
        [CliDiagnosisKey.WsfeServiceError] = new("ARCA respondió con un error: {message}."),
        [CliDiagnosisKey.SalesPointMissing] = new(
            "El punto de venta {salesPoint} no está habilitado para web services.",
            $"ARCA → {ArcaPages.SalesPoints} → Nuevo → el sistema de web services de tu condición (\"{ArcaPages.SalesPointsSystem}\" para responsable inscripto)."),
        [CliDiagnosisKey.SalesPointNone] = new(
            "ARCA no informa ningún punto de venta para web services.",
            $"ARCA → {ArcaPages.SalesPoints} → Nuevo → \"{ArcaPages.SalesPointsSystem}\" para responsable inscripto, \"{ArcaPages.SalesPointsSystemMonotributo}\" para monotributo."),
        [CliDiagnosisKey.SalesPointBlocked] = new("El punto de venta {salesPoint} está bloqueado.", "Revisalo en ARCA."),
    };

    private static readonly Dictionary<string, CliDiagnosisKey> _wsaaFaults = new(StringComparer.OrdinalIgnoreCase)
    {
        [WsaaFaultCodes.CertExpired] = CliDiagnosisKey.WsaaCertExpired,
        [WsaaFaultCodes.CertUntrusted] = CliDiagnosisKey.WsaaCertUntrusted,
        [WsaaFaultCodes.CertInvalid] = CliDiagnosisKey.WsaaCertUntrusted,
        [WsaaFaultCodes.CertNotFound] = CliDiagnosisKey.WsaaCertUntrusted,
        [WsaaFaultCodes.CmsBad] = CliDiagnosisKey.WsaaSignInvalid,
        [WsaaFaultCodes.SignInvalid] = CliDiagnosisKey.WsaaSignInvalid,
        [WsaaFaultCodes.NotAuthorized] = CliDiagnosisKey.WsaaNotAuthorized,
        [WsaaFaultCodes.AlreadyAuthenticated] = CliDiagnosisKey.WsaaAlreadyAuthenticated,
        [WsaaFaultCodes.GenerationTimeInvalid] = CliDiagnosisKey.WsaaClockSkew,
        [WsaaFaultCodes.ExpirationTimeInvalid] = CliDiagnosisKey.WsaaClockSkew,
        [WsaaFaultCodes.ExpirationTimeExpired] = CliDiagnosisKey.WsaaClockSkew,
    };

    [GeneratedRegex(@"\{([A-Za-z]+)\}")]
    private static partial Regex Placeholder();

    /// <summary>La fila cruda, con sus marcadores sin reemplazar.</summary>
    public static CliDiagnosis Row(CliDiagnosisKey key) => _table[key];

    /// <summary>Todas las filas, para el test que fija el contrato.</summary>
    public static IReadOnlyDictionary<CliDiagnosisKey, CliDiagnosis> Rows => _table;

    /// <summary>Resuelve una fila y reemplaza sus marcadores; un marcador sin valor queda como está.</summary>
    public static CliDiagnosis Diagnose(CliDiagnosisKey key, DiagnosisValues? values = null)
    {
        var row = _table[key];
        var map = Map(values ?? new DiagnosisValues());
        return new CliDiagnosis(Fill(row.Diagnosis, map), row.Fix is null ? null : Fill(row.Fix, map));
    }

    /// <summary>La fila que corresponde al motivo por el que ARCA rechazó la autenticación.</summary>
    public static CliDiagnosis ForAuthenticationReason(ArcaAuthenticationReason reason) => Diagnose(reason switch
    {
        ArcaAuthenticationReason.MissingRelationship => CliDiagnosisKey.WsfeMissingRelationship,
        ArcaAuthenticationReason.UnauthorizedComputer => CliDiagnosisKey.WsfeUnauthorizedComputer,
        ArcaAuthenticationReason.InvalidToken => CliDiagnosisKey.WsfeInvalidToken,
        ArcaAuthenticationReason.AuthenticationRejected => CliDiagnosisKey.WsfeAuthenticationRejected,
        _ => throw new ArgumentOutOfRangeException(nameof(reason)),
    });

    /// <summary>
    /// La fila de un código de falta de WSAA. ARCA lo antepone con un espacio de nombres SOAP (<c>ns1:coe.notAuthorized</c>), que se descarta antes.
    /// </summary>
    public static CliDiagnosisKey? ForWsaaFaultCode(string? faultCode)
    {
        if (faultCode is null)
        {
            return null;
        }

        var bare = faultCode[(faultCode.IndexOf(NamespaceSeparator) + 1)..];
        if (_wsaaFaults.TryGetValue(bare, out var exact))
        {
            return exact;
        }

        return bare.StartsWith(WsaaFaultCodes.ExpirationTimePrefix, StringComparison.OrdinalIgnoreCase) ? CliDiagnosisKey.WsaaClockSkew : null;
    }

    /// <summary>La falta SOAP que lleva un error, o el error que el SDK envolvió.</summary>
    public static ArcaSoapFaultException? FindSoapFault(Exception error) =>
        error as ArcaSoapFaultException ?? error.InnerException as ArcaSoapFaultException;

    /// <summary>La falla de transporte que lleva un error, o el error que el SDK envolvió.</summary>
    public static ArcaTransportException? FindTransportError(Exception error) =>
        error as ArcaTransportException ?? error.InnerException as ArcaTransportException;

    /// <summary>Lo que se imprime para cualquier cosa que la tabla no nombre: el mensaje seguro del SDK y su código. Nunca una credencial.</summary>
    public static (string Diagnosis, string? Code) DescribeUnknownError(Exception error)
    {
        var safe = ArcaErrorMetadata.From(error);
        return (safe.Message, safe.Code);
    }

    private static Dictionary<string, string> Map(DiagnosisValues values)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        Add(map, nameof(values.CertificateTaxId), values.CertificateTaxId);
        Add(map, nameof(values.Date), values.Date);
        Add(map, nameof(values.File), values.File);
        Add(map, nameof(values.Files), values.Files);
        Add(map, nameof(values.Host), values.Host);
        Add(map, nameof(values.Message), values.Message);
        Add(map, nameof(values.MissingFile), values.MissingFile);
        Add(map, nameof(values.SalesPoint), values.SalesPoint?.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Add(map, nameof(values.TaxId), values.TaxId);
        return map;
    }

    private static void Add(Dictionary<string, string> map, string name, string? value)
    {
        if (value is not null)
        {
            map[char.ToLowerInvariant(name[0]) + name[1..]] = value;
        }
    }

    private static string Fill(string text, Dictionary<string, string> map) =>
        Placeholder().Replace(text, match => map.TryGetValue(match.Groups[1].Value, out var value) ? value : match.Value);
}
