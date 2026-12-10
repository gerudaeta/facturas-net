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
    public void Redact_EscapedPair_IsRedactedAndKeepsTheEscapedForm()
    {
        var result = ArcaRedaction.Redact(
            "<loginCmsReturn>&lt;?xml version=\"1.0\"?&gt;&lt;credentials&gt;&lt;token&gt;TOKEN-SECRET==&lt;/token&gt;&lt;sign&gt;SIGN-SECRET==&lt;/sign&gt;&lt;/credentials&gt;</loginCmsReturn>");

        result.Should().Be(
            "<loginCmsReturn>&lt;?xml version=\"1.0\"?&gt;&lt;credentials&gt;&lt;token&gt;[REDACTED]&lt;/token&gt;&lt;sign&gt;[REDACTED]&lt;/sign&gt;&lt;/credentials&gt;</loginCmsReturn>");
    }

    [Theory]
    [InlineData("&lt;credentials&gt;&lt;token&gt;TOKEN-SECRET", "&lt;credentials&gt;&lt;token&gt;[REDACTED]")]
    [InlineData("&lt;token&gt;TOKEN-SECRET&lt;/token&gt;&lt;sign&gt;SIGN-SECR", "&lt;token&gt;[REDACTED]&lt;/token&gt;&lt;sign&gt;[REDACTED]")]
    [InlineData("&lt;TOKEN&gt;TOKEN-SECRET&lt;/Token&gt;&lt;ns:Sign&gt;SIGN-SECRET&lt;/ns:SIGN&gt;", "&lt;TOKEN&gt;[REDACTED]&lt;/Token&gt;&lt;ns:Sign&gt;[REDACTED]&lt;/ns:SIGN&gt;")]
    public void Redact_EscapedTruncatedAndMixedCase_AreRedacted(string input, string expected)
    {
        var result = ArcaRedaction.Redact(input);

        result.Should().Be(expected);
        result.Should().NotContain("SECRET");
    }

    [Fact]
    public void Redact_UnclosedEscapedOpeningTagsRepeated_FinishesQuickly()
    {
        var input = string.Concat(Enumerable.Repeat("&lt;token&gt;", 800));

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var result = ArcaRedaction.Redact(input);
        watch.Stop();

        watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(1));
        result.Should().NotBeEmpty();
    }

    [Fact]
    public void Redact_EscapedOpeningTagWithoutEnd_FinishesQuickly()
    {
        var input = "&lt;token" + string.Concat(Enumerable.Repeat(" &gt;", 32_000));

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var result = ArcaRedaction.Redact(input);
        watch.Stop();

        watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(1));
        result.Should().NotBeEmpty();
    }

    [Fact]
    public void Redact_LargeBodyWithUnclosedLiteralElements_IsBoundedBeforeScanning()
    {
        var input = string.Concat(Enumerable.Repeat("<token>", 131_072 / "<token>".Length));

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var result = ArcaRedaction.Redact(input);
        watch.Stop();

        watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(1));
        result.Should().HaveLength(ArcaRedaction.MaxPreviewLength);
    }

    [Fact]
    public void Redact_IsIdempotent()
    {
        var once = ArcaRedaction.Redact("&lt;token&gt;SECRET&lt;/token&gt;<Sign>SECRET</Sign>");

        ArcaRedaction.Redact(once).Should().Be(once);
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
