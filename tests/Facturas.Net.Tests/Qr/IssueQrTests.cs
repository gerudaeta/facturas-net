using System.Text;
using System.Text.Json.Nodes;
using AwesomeAssertions;
using Facturas.Net.Tests.Support;

namespace Facturas.Net.Tests.Qr;

/// <summary>El QR de <c>Authorized.Voucher</c> en cada camino de autorización: <c>vouchers.test.ts:337-389</c> del SDK original.</summary>
public sealed class IssueQrTests : IDisposable
{
    private readonly IssueFixture _f = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _f.Dispose();

    private static IssuedVoucher Voucher(IssueResult result) => result.Should().BeOfType<IssueResult.Authorized>().Subject.Voucher;

    private static JsonObject Payload(IssuedVoucher voucher)
    {
        voucher.Qr.Should().StartWith(ArcaEndpoints.QrUrl + "?p=");
        var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(voucher.Qr!.Split("?p=")[1]));
        voucher.QrPayload.Should().Be(decoded);
        return JsonNode.Parse(decoded)!.AsObject();
    }

    private static void AssertPayload(JsonObject payload, string taxId, long number, int type) =>
        JsonNode.DeepEquals(
            payload,
            JsonNode.Parse(
                $$"""
                {"ver":1,"fecha":"2026-03-04","cuit":{{taxId}},"ptoVta":1,"tipoCmp":{{type}},"nroCmp":{{number}},"importe":100,"moneda":"PES","ctz":1,"tipoDocRec":99,"nroDocRec":0,"tipoCodAut":"E","codAut":74123456789012}
                """)).Should().BeTrue(payload.ToJsonString());

    [Fact]
    public async Task Issue_CarriesTheQrOfTheSentVoucher()
    {
        var voucher = Voucher(await _f.Client.IssueAsync(IssueFixture.Request(), cancellationToken: Ct));

        AssertPayload(Payload(voucher), IssueFixture.TaxId, 77, (int)VoucherType.InvoiceC);
    }

    [Fact]
    public async Task Issue_OnBehalfOfAnotherTaxpayer_EncodesTheRepresentedIssuer()
    {
        var own = Voucher(await _f.Client.IssueAsync(IssueFixture.Request(), cancellationToken: Ct));
        var represented = Voucher(await _f.Client.IssueAsync(IssueFixture.Request(), new IssueOptions { RepresentedTaxId = IssueFixture.Represented }, Ct));

        represented.Qr.Should().NotBe(own.Qr);
        Payload(represented)["cuit"]!.ToString().Should().Be(IssueFixture.Represented);
    }

    [Fact]
    public async Task Issue_WithACaeTheSpecificationCannotEncode_KeepsTheAuthorizationWithoutQr()
    {
        _f.Arca.CaeOverride = "cae-77";

        var voucher = Voucher(await _f.Client.IssueAsync(IssueFixture.Request(), cancellationToken: Ct));

        voucher.Cae.Should().Be("cae-77");
        voucher.Qr.Should().BeNull();
        voucher.QrPayload.Should().BeNull();
    }

    [Fact]
    public async Task CreditNote_CarriesItsOwnQr()
    {
        var original = Voucher(await _f.Client.IssueAsync(IssueFixture.Request(10_000), cancellationToken: Ct)).Coordinates;

        var note = Voucher(await _f.Client.IssueCreditNoteAsync(new CreditNoteRequest { For = [original], Mode = NoteMode.All }, cancellationToken: Ct));

        var payload = Payload(note);
        payload["tipoCmp"]!.GetValue<int>().Should().Be((int)VoucherType.CreditNoteC);
        payload["nroCmp"]!.GetValue<long>().Should().Be(1);
        payload["importe"]!.GetValue<decimal>().Should().Be(100m);
    }

    [Fact]
    public async Task PeriodNote_CarriesItsOwnQr()
    {
        var request = new PeriodNoteRequest
        {
            Invoice = IssueFixture.Request(5_000),
            Period = new AssociatedPeriod(new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 28)),
        };

        var note = Voucher(await _f.Client.IssueCreditNoteAsync(request, cancellationToken: Ct));

        var payload = Payload(note);
        payload["tipoCmp"]!.GetValue<int>().Should().Be((int)VoucherType.CreditNoteC);
        payload["importe"]!.GetValue<decimal>().Should().Be(50m);
    }

    [Fact]
    public async Task Recover_OfAnAuthorizedReservation_CarriesTheQr()
    {
        var options = new IssueOptions { IdempotencyKey = "sale" };
        var issued = Voucher(await _f.Client.IssueAsync(IssueFixture.Request(), options, Ct));
        _f.Arca.Forbid(FakeArca.Authorize);

        var recovered = Voucher(await _f.Client.RecoverAsync("sale", cancellationToken: Ct));

        recovered.Qr.Should().Be(issued.Qr);
        AssertPayload(Payload(recovered), IssueFixture.TaxId, 77, (int)VoucherType.InvoiceC);
    }

    [Fact]
    public async Task Replay_OfALostResponse_RecoveredByMatchCarriesTheQr()
    {
        _f.Arca.OnceLoseResponse();

        var result = await _f.Client.IssueAsync(IssueFixture.Request(), cancellationToken: Ct);

        result.Should().BeOfType<IssueResult.Authorized>().Which.RecoveredByMatch.Should().BeTrue();
        AssertPayload(Payload(Voucher(result)), IssueFixture.TaxId, 77, (int)VoucherType.InvoiceC);
    }

    [Fact]
    public async Task Wsmtxca_Issue_CarriesTheQrWithTheSentReceiver()
    {
        using var mtxca = new MtxcaFixture();

        var voucher = Voucher(await mtxca.Client.IssueAsync(MtxcaFixture.Invoice(), new IssueOptions { Service = IssuanceService.Wsmtxca }, Ct));

        var payload = Payload(voucher);
        payload["cuit"]!.ToString().Should().Be(MtxcaFixture.TaxId);
        payload["tipoCmp"]!.GetValue<int>().Should().Be((int)VoucherType.InvoiceA);
        payload["importe"]!.GetValue<decimal>().Should().Be(121m);
        payload["tipoDocRec"]!.GetValue<int>().Should().Be(80);
        payload["nroDocRec"]!.GetValue<long>().Should().Be(20_123_456_789);
        payload["codAut"]!.GetValue<long>().Should().Be(74_123_456_789_012);
    }

    [Fact]
    public async Task ForeignCurrency_EncodesTheCurrencyAndTheExchangeRateSent()
    {
        var request = IssueFixture.Request() with { Currency = Currency.Usd, ExchangeRate = 1050.5m };

        var payload = Payload(Voucher(await _f.Client.IssueAsync(request, cancellationToken: Ct)));

        payload["moneda"]!.ToString().Should().Be("DOL");
        payload["ctz"]!.GetValue<decimal>().Should().Be(1050.5m);
    }
}
