using AwesomeAssertions;
using Facturas.Net.Internal;

namespace Facturas.Net.Tests;

public class RedactionTests
{
    [Fact]
    public void Redact_QualifiedUnqualifiedSelfClosingAndIncomplete_AreRedacted()
    {
        var result = ArcaRedaction.Redact(
            "<Token source=\"private\">token-value</Token><wsaa:Sign>sign-value</wsaa:Sign><Token value=\"attribute-secret\"/><ns:Sign>incomplete-sign");

        result.Should().Be(
            "<Token>[REDACTED]</Token><wsaa:Sign>[REDACTED]</wsaa:Sign><Token>[REDACTED]</Token><ns:Sign>[REDACTED]");
    }

    [Fact]
    public void Redact_IsCaseInsensitive()
    {
        ArcaRedaction.Redact("<token>a</TOKEN><SIGN>b</sign>")
            .Should().Be("<token>[REDACTED]</token><SIGN>[REDACTED]</SIGN>");
    }

    [Fact]
    public void Redact_NeverExceedsPreviewLimit()
    {
        var result = ArcaRedaction.Redact($"<Token>secret</Token>{new string('x', 10_000)}");

        result.Should().HaveLength(ArcaRedaction.MaxPreviewLength);
        result.Should().StartWith("<Token>[REDACTED]</Token>");
        result.Should().NotContain("secret");
    }

    [Fact]
    public void Exceptions_RedactPreviewMessageAndFaultCode()
    {
        var transport = new ArcaTransportException(
            "failed", statusCode: 502, contentType: "text/html", responseBodyLength: 99,
            responseBodyPreview: "<Token>t</Token>");
        var fault = new ArcaSoapFaultException("bad <Sign>s</Sign>", "<Token>t</Token>");
        var invalid = new ArcaInvalidSoapResponseException(
            "Invalid SOAP response: XML parse failed", responseBodyPreview: "<Sign>s</Sign>");

        transport.ResponseBodyPreview.Should().Be("<Token>[REDACTED]</Token>");
        transport.StatusCode.Should().Be(502);
        transport.Code.Should().Be("ARCA_TRANSPORT_ERROR");
        fault.Message.Should().Be("bad <Sign>[REDACTED]</Sign>");
        fault.FaultCode.Should().Be("<Token>[REDACTED]</Token>");
        fault.Code.Should().Be("ARCA_SOAP_FAULT");
        invalid.ResponseBodyPreview.Should().Be("<Sign>[REDACTED]</Sign>");
        invalid.Code.Should().Be("ARCA_INVALID_SOAP_RESPONSE");
    }
}
