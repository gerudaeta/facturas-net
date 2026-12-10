using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Facturas.Net.Internal;

/// <summary>Clasifica errores de autenticación de ARCA por código estructurado o por frase de texto, y recupera lecturas.</summary>
internal static partial class ArcaAuthentication
{
    private const int WsfeInvalidTokenCode = 600;
    private const int WsfeMissingRelationshipCode = 601;

    // WSFEX contesta con 1000 el chequeo de token de toda operación y con 1001 un CUIT fuera de los representados del ticket.
    private const int WsfexInvalidTokenCode = 1000;
    private const int WsfexMissingRelationshipCode = 1001;

    // Frases ya normalizadas (sin tildes, minúsculas, espacios simples); se buscan completas, no como subcadena de una palabra.
    private static readonly (string Phrase, ArcaAuthenticationReason Reason)[] _phrases =
    [
        ("no aparecio cuit en lista de relaciones", ArcaAuthenticationReason.MissingRelationship),
        ("cuit representada no incluida en token", ArcaAuthenticationReason.MissingRelationship),
        ("computador no autorizado", ArcaAuthenticationReason.UnauthorizedComputer),
        ("validaciondetoken", ArcaAuthenticationReason.InvalidToken),
        ("token vencido", ArcaAuthenticationReason.InvalidToken),
        ("no se corresponden token y firma", ArcaAuthenticationReason.InvalidToken),
        ("no autorizado a acceder al servicio", ArcaAuthenticationReason.AuthenticationRejected),
        ("no autorizado a acceder a los servicios", ArcaAuthenticationReason.AuthenticationRejected),
    ];

    /// <summary>Clasifica un par código/mensaje de ARCA.</summary>
    internal static ArcaAuthenticationException? ClassifyCandidate(
        ArcaService service,
        string operation,
        string? providerCode,
        string? message,
        Exception? cause)
    {
        var code = providerCode?.Trim();
        var reason = StructuredReason(service, code) ?? TextReason(message);
        if (reason is not { } found)
        {
            return null;
        }

        return new ArcaAuthenticationException(
            Describe(service, operation, found),
            found,
            service,
            operation,
            string.IsNullOrEmpty(code) ? null : code,
            cause);
    }

    /// <summary>Clasifica solo errores públicos conocidos; ignora cualquier otra excepción y sus causas.</summary>
    internal static ArcaAuthenticationException? ClassifyException(Exception error, ArcaService service, string operation) => error switch
    {
        ArcaAuthenticationException authentication => authentication,
        ArcaSoapFaultException fault => ClassifyCandidate(service, operation, fault.FaultCode, fault.Message, fault),
        ArcaServiceException serviceError =>
            ClassifyIssues(serviceError.Issues, service, operation, serviceError)
            ?? ClassifyCandidate(service, operation, serviceError.ServiceCode, serviceError.Message, serviceError),
        _ => null,
    };

    /// <summary>Clasifica errores estructurados en el orden en que los informó ARCA.</summary>
    internal static ArcaAuthenticationException? ClassifyIssues(
        IReadOnlyList<ArcaFiscalIssue> issues,
        ArcaService service,
        string operation,
        Exception? cause = null)
    {
        foreach (var issue in issues)
        {
            var found = ClassifyCandidate(service, operation, issue.Code.ToString(CultureInfo.InvariantCulture), issue.Message, cause);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>Ejecuta una lectura y, ante un rechazo de autenticación, la repite UNA vez con <c>forceRefresh</c> (salvo que ya estuviera forzado).</summary>
    internal static async Task<T> ExecuteWithRecoveryAsync<T>(
        ArcaService service,
        string operation,
        bool forceRefresh,
        Func<bool, Task<T>> execute)
    {
        try
        {
            return await Attempt(forceRefresh).ConfigureAwait(false);
        }
        catch (ArcaAuthenticationException) when (!forceRefresh)
        {
            return await Attempt(true).ConfigureAwait(false);
        }

        async Task<T> Attempt(bool force)
        {
            try
            {
                return await execute(force).ConfigureAwait(false);
            }
            catch (Exception ex) when (ClassifyException(ex, service, operation) is { } authentication && !ReferenceEquals(authentication, ex))
            {
                throw authentication;
            }
        }
    }

    private static ArcaAuthenticationReason? StructuredReason(ArcaService service, string? code)
    {
        if (!int.TryParse(code, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
        {
            return null;
        }

        return (service, number) switch
        {
            (ArcaService.Wsfe, WsfeInvalidTokenCode) or (ArcaService.Wsfex, WsfexInvalidTokenCode) => ArcaAuthenticationReason.InvalidToken,
            (ArcaService.Wsfe, WsfeMissingRelationshipCode) or (ArcaService.Wsfex, WsfexMissingRelationshipCode) => ArcaAuthenticationReason.MissingRelationship,
            _ => null,
        };
    }

    private static ArcaAuthenticationReason? TextReason(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return null;
        }

        var normalized = Normalize(message);
        foreach (var (phrase, reason) in _phrases)
        {
            if (ContainsWholePhrase(normalized, phrase))
            {
                return reason;
            }
        }

        return null;
    }

    private static string Normalize(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var c in value.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                builder.Append(char.ToLowerInvariant(c));
            }
        }

        return Whitespace().Replace(builder.ToString(), " ").Trim();
    }

    private static bool ContainsWholePhrase(string value, string phrase)
    {
        var from = 0;
        while (from <= value.Length - phrase.Length)
        {
            var index = value.IndexOf(phrase, from, StringComparison.Ordinal);
            if (index < 0)
            {
                return false;
            }

            var beforeIsWord = index > 0 && IsWordCharacter(value[index - 1]);
            var end = index + phrase.Length;
            var afterIsWord = end < value.Length && IsWordCharacter(value[end]);
            if (!beforeIsWord && !afterIsWord)
            {
                return true;
            }

            from = end;
        }

        return false;
    }

    private static bool IsWordCharacter(char c) => char.IsAsciiLetterOrDigit(c);

    private static string Describe(ArcaService service, string operation, ArcaAuthenticationReason reason)
    {
        var description = reason switch
        {
            ArcaAuthenticationReason.InvalidToken => "the token or signature was rejected",
            ArcaAuthenticationReason.UnauthorizedComputer => "the certificate or computer is not authorized",
            ArcaAuthenticationReason.MissingRelationship => "the represented taxpayer relationship is missing",
            _ => "the service denied authenticated access",
        };
        return $"ARCA rejected authentication for {service.ToString().ToLowerInvariant()}.{operation}: {description}.";
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
