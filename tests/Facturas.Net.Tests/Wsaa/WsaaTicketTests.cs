using System.Xml.Linq;
using AwesomeAssertions;
using Facturas.Net.Internal;
using Facturas.Net.Tests.Support;

namespace Facturas.Net.Tests.Wsaa;

public class WsaaTicketTests
{
    private static XElement BodyEntry(string fixture) =>
        XDocument.Parse(Fixtures.Read(fixture)).Root!.Elements().Single().Elements().Single();

    [Fact]
    public void FromLoginCmsResponse_ValidFixture_ReturnsTicket()
    {
        var ticket = WsaaTicketParser.FromLoginCmsResponse(BodyEntry("Wsaa/login-cms.response.xml"));

        ticket.Should().Be(new WsaaTicket("token", "sign", DateTimeOffset.Parse("2099-01-01T00:00:00Z")));
    }

    [Fact]
    public void FromLoginCmsResponse_EmptyReturn_ThrowsTransport()
    {
        var act = () => WsaaTicketParser.FromLoginCmsResponse(BodyEntry("Wsaa/login-cms-empty-return.response.xml"));

        act.Should().Throw<ArcaTransportException>().WithMessage("WSAA response did not include loginCmsReturn XML");
    }

    [Fact]
    public void ParseLoginTicket_ValidFixture_MatchesExpectedJson()
    {
        var ticket = WsaaTicketParser.ParseLoginTicket(Fixtures.Read("Wsaa/login-ticket.response.xml"));

        ticket.Token.Should().Be("token");
        ticket.Sign.Should().Be("sign");
        ticket.ExpiresAt.Should().Be(DateTimeOffset.Parse("2099-01-01T00:00:00Z"));
    }

    [Theory]
    [InlineData("<loginTicketResponse><header /></loginTicketResponse>")]
    [InlineData("<loginTicketResponse><header><expirationTime>2099-01-01T00:00:00Z</expirationTime></header></loginTicketResponse>")]
    [InlineData("<loginTicketResponse><header><expirationTime>not-a-date</expirationTime></header><credentials><token>t</token><sign>s</sign></credentials></loginTicketResponse>")]
    [InlineData("<broken")]
    public void ParseLoginTicket_InvalidStructure_ThrowsTransport(string xml)
    {
        var act = () => WsaaTicketParser.ParseLoginTicket(xml);

        act.Should().Throw<ArcaTransportException>().WithMessage("Invalid WSAA login ticket response structure");
    }

    [Fact]
    public void ParseLoginTicket_InvalidStructureFixture_ThrowsTransport()
    {
        var act = () => WsaaTicketParser.ParseLoginTicket(Fixtures.Read("Wsaa/login-ticket-invalid-structure.response.xml"));

        act.Should().Throw<ArcaTransportException>().WithMessage("Invalid WSAA login ticket response structure");
    }

    [Fact]
    public void ToString_NeverPrintsTokenOrSign()
    {
        var ticket = new WsaaTicket("super-secret-token", "super-secret-sign", DateTimeOffset.UnixEpoch);

        var text = ticket.ToString();

        text.Should().NotContain("super-secret");
        text.Should().Contain("ExpiresAt");
    }
}
