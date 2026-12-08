using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace Facturas.Net.Internal;

/// <summary>Interpreta la respuesta de <c>loginCms</c> y el XML del TA que contiene.</summary>
internal static class WsaaTicketParser
{
    private const string LoginCmsReturnName = "loginCmsReturn";
    private const string HeaderName = "header";
    private const string ExpirationTimeName = "expirationTime";
    private const string CredentialsName = "credentials";
    private const string TokenName = "token";
    private const string SignName = "sign";
    private const string MissingReturnMessage = "WSAA response did not include loginCmsReturn XML";
    private const string InvalidStructureMessage = "Invalid WSAA login ticket response structure";

    /// <summary>Extrae el TA del elemento <c>loginCmsResponse</c>.</summary>
    /// <param name="loginCmsResponse">Único elemento del <c>Body</c> de la respuesta.</param>
    /// <returns>El ticket.</returns>
    /// <exception cref="ArcaTransportException">Si falta <c>loginCmsReturn</c> o el TA no tiene la estructura esperada.</exception>
    internal static WsaaTicket FromLoginCmsResponse(XElement loginCmsResponse)
    {
        var text = SoapTransport.Child(loginCmsResponse, LoginCmsReturnName)?.Value;
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new ArcaTransportException(MissingReturnMessage);
        }

        return ParseLoginTicket(text);
    }

    /// <summary>Interpreta el XML <c>loginTicketResponse</c>.</summary>
    /// <param name="xml">XML del TA.</param>
    /// <returns>El ticket.</returns>
    /// <exception cref="ArcaTransportException">Si el XML no es válido o falta algún campo; nunca incluye el contenido.</exception>
    internal static WsaaTicket ParseLoginTicket(string xml)
    {
        XElement root;
        try
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
            using var stringReader = new StringReader(xml);
            using var reader = XmlReader.Create(stringReader, settings);
            root = XDocument.Load(reader).Root ?? throw new ArcaTransportException(InvalidStructureMessage);
        }
        catch (XmlException)
        {
            throw new ArcaTransportException(InvalidStructureMessage);
        }

        var expiration = Text(Child(root, HeaderName), ExpirationTimeName);
        var credentials = Child(root, CredentialsName);
        var token = Text(credentials, TokenName);
        var sign = Text(credentials, SignName);
        if (expiration is null
            || token is null
            || sign is null
            || !DateTimeOffset.TryParse(expiration, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var expiresAt))
        {
            throw new ArcaTransportException(InvalidStructureMessage);
        }

        return new WsaaTicket(token, sign, expiresAt);
    }

    private static XElement? Child(XElement? parent, string name) =>
        parent is null ? null : SoapTransport.Child(parent, name);

    private static string? Text(XElement? parent, string name)
    {
        var value = Child(parent, name)?.Value.Trim();
        return string.IsNullOrEmpty(value) ? null : value;
    }
}
