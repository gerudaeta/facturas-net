using System.Text;

namespace Facturas.Net;

/// <summary>Ticket de acceso (TA) de WSAA: credenciales que autorizan las llamadas a los demás servicios de ARCA.</summary>
/// <param name="Token">Token del TA. Es un secreto: nunca se imprime ni se loguea.</param>
/// <param name="Sign">Firma del TA. Es un secreto: nunca se imprime ni se loguea.</param>
/// <param name="ExpiresAt">Instante en que vence el TA.</param>
public sealed record WsaaTicket(string Token, string Sign, DateTimeOffset ExpiresAt)
{
    // Evita que ToString() del record exponga Token y Sign.
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append("ExpiresAt = ").Append(ExpiresAt.ToString("O", System.Globalization.CultureInfo.InvariantCulture));
        return true;
    }
}
