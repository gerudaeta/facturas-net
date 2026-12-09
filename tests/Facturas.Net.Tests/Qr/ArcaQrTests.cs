using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using AwesomeAssertions;
using Facturas.Net.Tests.Support;

namespace Facturas.Net.Tests.Qr;

/// <summary>Los casos de <c>qr.test.ts</c> del SDK original y los fixtures <c>Qr/*</c>.</summary>
public sealed class ArcaQrTests
{
    private static JsonObject Base() => JsonNode.Parse(Fixtures.Read("Qr/spec-example.input.json"))!.AsObject();

    /// <summary>Aplica un override (como el spread del original) y arma el input tipado; <c>null</c> borra el campo.</summary>
    private static ArcaQrInput From(JsonObject? overrides = null)
    {
        var json = Base();
        foreach (var (key, value) in overrides ?? [])
        {
            json[key] = value?.DeepClone();
        }

        var document = json["document"]?.AsObject();
        var rate = json["exchangeRate"]?.ToString();
        return new ArcaQrInput
        {
            TaxId = long.Parse(json["taxId"]!.ToString(), CultureInfo.InvariantCulture),
            SalesPoint = json["salesPoint"]!.GetValue<int>(),
            VoucherType = json["voucherType"]!.GetValue<int>(),
            Number = json["number"]!.GetValue<long>(),
            Date = DateOnly.ParseExact(json["date"]!.ToString().Replace("-", string.Empty, StringComparison.Ordinal), "yyyyMMdd", CultureInfo.InvariantCulture),
            Total = json["total"]!.GetValue<long>(),
            Currency = json["currency"]?.ToString() ?? "PES",
            ExchangeRate = rate is null ? null : decimal.Parse(rate, CultureInfo.InvariantCulture),
            Cae = json["cae"]!.ToString(),
            Authorization = json["authorization"]?.ToString() == "CAEA" ? ArcaQrAuthorization.Caea : ArcaQrAuthorization.Cae,
            Document = document is null ? null : new ArcaQrDocument(document["type"]!.GetValue<int>(), long.Parse(document["number"]!.ToString(), CultureInfo.InvariantCulture)),
        };
    }

    private static JsonObject Overrides(string json) => JsonNode.Parse(json)!.AsObject();

    private static JsonObject Decode(ArcaQrCode code) =>
        JsonNode.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(code.Url.Split("?p=")[1])))!.AsObject();

    [Fact]
    public void SpecExample_ReproducesARCAsUrlByteForByte()
    {
        var expected = JsonNode.Parse(Fixtures.Read("Qr/spec-example.expected.json"))!;

        var code = ArcaQr.Build(From());

        code.Url.Should().Be(expected["url"]!.ToString());
        code.Url.Should().StartWith(ArcaEndpoints.QrUrl + "?p=");
        code.Json.Should().Be(expected["json"]!.ToString());
        Convert.ToBase64String(Encoding.UTF8.GetBytes(code.Json)).Should().Be(expected["base64"]!.ToString());
    }

    [Fact]
    public void PesosWithACompactDateAndAnUnidentifiedReceiver_MatchesTheFixture()
    {
        var input = From() with
        {
            Date = new DateOnly(2026, 9, 4),
            Total = 12_150,
            Currency = "PES",
            ExchangeRate = 1.000000m,
            Document = new ArcaQrDocument(99, 0),
        };

        var payload = Decode(ArcaQr.Build(input));

        var expected = JsonNode.Parse(Fixtures.Read("Qr/pesos-compact-date.expected.json"))!["payload"]!;
        JsonNode.DeepEquals(payload, expected).Should().BeTrue(payload.ToJsonString());
        payload.Select(p => p.Key).Should().Equal("ver", "fecha", "cuit", "ptoVta", "tipoCmp", "nroCmp", "importe", "moneda", "ctz", "tipoDocRec", "nroDocRec", "tipoCodAut", "codAut");
    }

    [Fact]
    public void Variants_MatchTheFixtureCases()
    {
        var cases = JsonNode.Parse(Fixtures.Read("Qr/variants.cases.json"))!["cases"]!.AsArray();
        cases.Should().HaveCount(4);

        foreach (var c in cases)
        {
            var payload = Decode(ArcaQr.Build(From(c!["override"]!.AsObject())));

            switch (c["name"]!.ToString())
            {
                case "sin document: no hay tipoDocRec":
                    payload.ContainsKey("tipoDocRec").Should().BeFalse();
                    payload.ContainsKey("nroDocRec").Should().BeFalse();
                    break;
                case "CAEA":
                    payload["tipoCodAut"]!.ToString().Should().Be("A");
                    break;
                case "ctz decimal":
                    payload["ctz"]!.GetValue<decimal>().Should().Be(65.5m);
                    break;
                default:
                    payload["ctz"]!.GetValue<int>().Should().Be(1);
                    break;
            }
        }
    }

    [Theory]
    [InlineData(1_210_000, "12100")]
    [InlineData(12_150, "121.5")]
    [InlineData(12_100, "121")]
    [InlineData(5, "0.05")]
    [InlineData(0, "0")]
    [InlineData(long.MaxValue, "92233720368547758.07")]
    public void Importe_IsAMinimalInvariantNumber(long total, string expected) =>
        ArcaQr.Build(From() with { Total = total }).Json.Should().Contain($"\"importe\":{expected},");

    [Theory]
    [InlineData("65", "\"ctz\":65,")]
    [InlineData("65.5", "\"ctz\":65.5,")]
    [InlineData("65.500000", "\"ctz\":65.5,")]
    public void Ctz_IsAMinimalInvariantNumber(string rate, string expected) =>
        ArcaQr.Build(From() with { ExchangeRate = decimal.Parse(rate, CultureInfo.InvariantCulture) }).Json.Should().Contain(expected);

    [Fact]
    public void Pesos_IgnoreTheExchangeRateAndAnUnsetOneIsAllowed()
    {
        ArcaQr.Build(From() with { Currency = "PES", ExchangeRate = null }).Json.Should().Contain("\"ctz\":1,");
        ArcaQr.Build(From() with { Currency = "PES", ExchangeRate = 7m }).Json.Should().Contain("\"ctz\":1,");
    }

    [Fact]
    public void ADocumentOf20DigitsFitsOnlyWhenTheNumberDoes() =>
        ArcaQr.Build(From() with { Document = new ArcaQrDocument(80, long.MaxValue) }).Json.Should().Contain("\"nroDocRec\":9223372036854775807,");

    [Fact]
    public void TheBase64IsStandardWithPaddingAndNeverPercentEncoded()
    {
        // Este payload produce '+' y '/' en el Base64 estándar.
        var url = ArcaQr.Build(From() with { Document = new ArcaQrDocument(80, 20_000_000_001), Cae = "70417054367476" }).Url;
        url.Should().NotContain("%");
        url.Should().EndWith("=");
    }

    public static TheoryData<string, string, string> Invalid() => new()
    {
        { """{"taxId":"123"}""", "taxId", "qr.taxId must be 11 digits." },
        { """{"taxId":"123456789012"}""", "taxId", "qr.taxId must be 11 digits." },
        { """{"salesPoint":0}""", "salesPoint", "qr.salesPoint must be an integer from 1 through 99999." },
        { """{"salesPoint":100000}""", "salesPoint", "qr.salesPoint must be an integer from 1 through 99999." },
        { """{"voucherType":0}""", "voucherType", "qr.voucherType must be an integer from 1 through 999." },
        { """{"voucherType":1000}""", "voucherType", "qr.voucherType must be an integer from 1 through 999." },
        { """{"number":100000000}""", "number", "qr.number must be an integer from 1 through 99999999." },
        { """{"number":0}""", "number", "qr.number must be an integer from 1 through 99999999." },
        { """{"currency":"PESOS"}""", "currency", "qr.currency must be a three-character ARCA currency id." },
        { """{"currency":"pe$"}""", "currency", "qr.currency must be a three-character ARCA currency id." },
        { """{"exchangeRate":0}""", "exchangeRate", "qr.exchangeRate must be a positive number." },
        { """{"exchangeRate":-1}""", "exchangeRate", "qr.exchangeRate must be a positive number." },
        { """{"exchangeRate":null}""", "exchangeRate", "qr.exchangeRate must be a positive exchange rate for a non-peso currency." },
        { """{"cae":"1234"}""", "cae", "qr.cae must be 14 digits." },
        { """{"cae":"cae-77"}""", "cae", "qr.cae must be 14 digits." },
        { """{"cae":"7041705436747a"}""", "cae", "qr.cae must be 14 digits." },
        { """{"document":{"type":100,"number":"1"}}""", "document.type", "qr.document.type must be an ARCA document type." },
        { """{"document":{"type":-1,"number":"1"}}""", "document.type", "qr.document.type must be an ARCA document type." },
        { """{"document":{"type":80,"number":"-1"}}""", "document.number", "qr.document.number must be 0 to 20 digits." },
    };

    [Theory]
    [MemberData(nameof(Invalid))]
    public void InvalidInput_ThrowsWithTheOriginalFieldAndMessage(string overrides, string field, string message)
    {
        var act = () => ArcaQr.Build(From(Overrides(overrides)));

        var error = act.Should().Throw<ArcaValidationException>().Which;
        error.Code.Should().Be(ArcaValidationCodes.InvalidValue);
        error.Field.Should().Be(field);
        error.Message.Should().Be(message);
    }

    [Fact]
    public void ANegativeTotal_IsAnInvalidAmount()
    {
        var act = () => ArcaQr.Build(From() with { Total = -1 });

        var error = act.Should().Throw<ArcaValidationException>().Which;
        error.Code.Should().Be(ArcaValidationCodes.InvalidAmount);
        error.Field.Should().Be("total");
        error.Message.Should().Be("total must be a non-negative safe integer in currency minor units.");
    }
}
