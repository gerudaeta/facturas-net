using System.Text.Json.Nodes;
using System.Xml.Linq;
using AwesomeAssertions;
using Facturas.Net.Internal;
using Facturas.Net.Tests.Support;

namespace Facturas.Net.Tests.Wsmtxca;

/// <summary>
/// Emisión por WSMTXCA de punta a punta sobre ARCA simulado: los casos WSMTXCA de <c>issuance-complete.test.ts</c>, <c>vouchers-sequence.test.ts</c> y
/// <c>vouchers.test.ts</c> del SDK original.
/// </summary>
public sealed class WsmtxcaIssueTests : IDisposable
{
    private readonly MtxcaFixture _f = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private IIdempotencyStore Store => _f.Store!;

    public void Dispose() => _f.Dispose();

    private static IssueResult.Authorized Authorized(IssueResult result) => result.Should().BeOfType<IssueResult.Authorized>().Subject;

    private async Task<AttemptRecord> AttemptAsync(string key) => StoreRecords.ReadAttempt((await Store.GetAsync(MtxcaFixture.AttemptKey(key), Ct))!);

    private static XElement Description(XElement voucher) => voucher.Element("arrayItems")!.Element("item")!.Element("descripcion")!;

    // --- Preview --------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void Preview_Wsmtxca_ReturnsTheRequestWithItsLinesAndMakesNoCall()
    {
        var preview = _f.Client.Preview(MtxcaFixture.Invoice(), IssuanceService.Wsmtxca);

        preview.Service.Should().Be(IssuanceService.Wsmtxca);
        preview.VoucherType.Should().Be(VoucherType.InvoiceA);
        var request = preview.WsmtxcaRequest!;
        request.VoucherNumber.Should().BeNull();
        request.TotalAmount.Should().Be(12_100);
        request.Items.Should().ContainSingle().Which.Should().Match<WsmtxcaItem>(i => i.Description == "Product" && i.Amount == 12_100 && i.VatAmount == 2100 && i.VatConditionId == 5);
        request.VatSubtotals.Should().ContainSingle().Which.Should().Be(new WsfeVatRate(5, 10_000, 2100));
        request.Taxes.Should().BeNull();
        preview.Header.DocumentNumber.Should().Be(20_123_456_789);
        _f.Arca.TotalCalls.Should().Be(0);
    }

    [Fact]
    public void Preview_Wsfe_HasNoWsmtxcaRequest()
    {
        var preview = _f.Client.Preview(MtxcaFixture.Invoice());

        preview.Service.Should().Be(IssuanceService.Wsfe);
        preview.WsmtxcaRequest.Should().BeNull();
        preview.Request.VoucherType.Should().Be((int)VoucherType.InvoiceA);
    }

    [Fact]
    public void Preview_Wsmtxca_ClassCIsRefusedBeforeItsLines()
    {
        var act = () => _f.Client.Preview(IssueFixture.Request(), IssuanceService.Wsmtxca);

        act.Should().Throw<ArcaValidationException>().Which.Message.Should().Be("WSMTXCA authorizes class A and B vouchers only; issue class C through WSFE");
    }

    [Fact]
    public void Preview_Wsmtxca_ReviewedAmountsHaveNoLines()
    {
        var request = MtxcaFixture.Invoice() with { Items = null, Amounts = new VoucherAmounts { Net = 10_000, Vat = 2100, VatRates = [new VoucherVatRate(5, 10_000, 2100)] } };

        var act = () => _f.Client.Preview(request, IssuanceService.Wsmtxca);

        act.Should().Throw<ArcaValidationException>().Which.Field.Should().Be("amounts");
    }

    [Fact]
    public void Preview_UnknownService_Throws()
    {
        var act = () => _f.Client.Preview(MtxcaFixture.Invoice(), (IssuanceService)7);

        act.Should().Throw<ArcaValidationException>().Which.Field.Should().Be("options.service");
    }

    // --- Emisión sin clave ----------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Issue_ClassC_ThrowsBeforeAnyCall()
    {
        var act = () => _f.Client.IssueAsync(IssueFixture.Request(), MtxcaFixture.Mtxca, Ct);

        await act.Should().ThrowAsync<ArcaValidationException>();
        _f.Arca.TotalCalls.Should().Be(0);
    }

    [Fact]
    public async Task Issue_UnknownService_ThrowsBeforeAnyCall()
    {
        var act = () => _f.Client.IssueAsync(MtxcaFixture.Invoice(), new IssueOptions { Service = (IssuanceService)7 }, Ct);

        (await act.Should().ThrowAsync<ArcaValidationException>()).Which.Field.Should().Be("options.service");
        _f.Arca.TotalCalls.Should().Be(0);
    }

    [Fact]
    public async Task Issue_AuthorizesOnceThroughWsmtxcaNumberedFromItsOwnLastNumber()
    {
        var preview = _f.Client.Preview(MtxcaFixture.Invoice(), IssuanceService.Wsmtxca);

        var result = await _f.Client.IssueAsync(MtxcaFixture.Invoice(), new IssueOptions { Service = IssuanceService.Wsmtxca, IncludeRequest = true }, Ct);

        var authorized = Authorized(result);
        authorized.RecoveredByMatch.Should().BeFalse();
        authorized.Voucher.Coordinates.Should().Be(new VoucherCoordinates(1, VoucherType.InvoiceA, 9));
        authorized.Voucher.Cae.Should().Be(FakeMtxca.Cae);
        authorized.Voucher.CaeExpiry.Should().Be(new DateOnly(2026, 3, 14));
        authorized.Voucher.Header.Should().Be(preview.Header);
        authorized.Authorization!.OperationResult.Should().Be(WsfeResult.Approved);
        result.Request.Should().BeNull();
        result.WsmtxcaRequest.Should().Match<WsmtxcaVoucher>(r => r.VoucherNumber == 9 && r.Items.Count == 1 && r.TotalAmount == 12_100);
        _f.Arca.Operations.Should().Equal(FakeMtxca.LastAuthorized, FakeMtxca.Authorize);
        _f.Arca.VerifyOnlyWsmtxca();
    }

    [Fact]
    public async Task Issue_WithoutIncludeRequest_CarriesNoRequestEvidence()
    {
        var result = await _f.Client.IssueAsync(MtxcaFixture.Invoice(), MtxcaFixture.Mtxca, Ct);

        result.Request.Should().BeNull();
        result.WsmtxcaRequest.Should().BeNull();
    }

    [Fact]
    public async Task Issue_ManualNumber_SkipsReadingTheLastNumber()
    {
        var result = await _f.Client.IssueAsync(MtxcaFixture.Invoice(), new IssueOptions { Service = IssuanceService.Wsmtxca, Number = 9 }, Ct);

        Authorized(result).Voucher.Coordinates.Number.Should().Be(9);
        _f.Arca.Operations.Should().Equal(FakeMtxca.Authorize);
    }

    [Fact]
    public async Task Issue_RejectedWithoutKey_NeverConsults()
    {
        _f.Arca.Once(FakeMtxca.Authorize, FakeMtxca.Reject(500, "Unidad invalida"));

        var result = await _f.Client.IssueAsync(MtxcaFixture.Invoice(), MtxcaFixture.Mtxca, Ct);

        var rejected = result.Should().BeOfType<IssueResult.Rejected>().Subject;
        rejected.Issues.Should().ContainSingle().Which.Code.Should().Be(500);
        _f.Arca.CallCount(FakeMtxca.Query).Should().Be(0);
    }

    [Fact]
    public async Task Issue_RejectedWithKey_ConsultsTheNumberOnceAndKeepsTheRejection()
    {
        _f.Arca.Once(FakeMtxca.Authorize, FakeMtxca.Reject(500, "Unidad invalida"));

        var result = await _f.Client.IssueAsync(MtxcaFixture.Invoice(), MtxcaFixture.Keyed("k"), Ct);

        result.Should().BeOfType<IssueResult.Rejected>();
        _f.Arca.Operations.Should().Equal(FakeMtxca.LastAuthorized, FakeMtxca.Authorize, FakeMtxca.Query);
    }

    [Fact]
    public async Task Issue_RejectedWithKey_AStrangerOnTheFreshNumberIsAConflict()
    {
        _f.Arca.Once(FakeMtxca.Authorize, body =>
        {
            // Alguien más tomó el número que esta llamada reservó: datos idénticos prueban coherencia, nunca autoría.
            _f.Arca.Put(1, 1, 9, FakeMtxca.Stored(body));
            return Task.FromResult<HttpResponseMessage?>(FakeMtxca.Reject());
        });

        var result = await _f.Client.IssueAsync(MtxcaFixture.Invoice(), MtxcaFixture.Keyed("race"), Ct);

        var conflict = result.Should().BeOfType<IssueResult.Conflict>().Subject;
        conflict.Attempted.Number.Should().Be(9);
        conflict.Found.Cae.Should().Be(FakeMtxca.Cae);
        (await Store.GetAsync(MtxcaFixture.SettledKey("race"), Ct)).Should().NotBeNull();
    }

    // --- Reconciliación -------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Issue_LostResponse_IsRecoveredByMatchOfTheCompleteRequest()
    {
        _f.Arca.OnceLoseResponse();

        var result = await _f.Client.IssueAsync(MtxcaFixture.Invoice(), MtxcaFixture.Mtxca, Ct);

        var authorized = Authorized(result);
        authorized.RecoveredByMatch.Should().BeTrue();
        authorized.Recovery!.Lookup.Cae.Should().Be(FakeMtxca.Cae);
        authorized.Voucher.Coordinates.Number.Should().Be(9);
        _f.Arca.CallCount(FakeMtxca.Authorize).Should().Be(1);
    }

    [Fact]
    public async Task Issue_LostResponse_NumberStillEmpty_IsIndeterminateWithNothingFound()
    {
        _f.Arca.OnceFail(FakeMtxca.Authorize);

        var result = await _f.Client.IssueAsync(MtxcaFixture.Invoice(), MtxcaFixture.Mtxca, Ct);

        result.Should().BeOfType<IssueResult.Indeterminate>().Which.Lookup.Should().BeOfType<IndeterminateLookup.NotFound>();
    }

    [Fact]
    public async Task Issue_LostResponse_AVoucherWithOtherLinesIsAConflict()
    {
        _f.Arca.Once(FakeMtxca.Authorize, body =>
        {
            var other = FakeMtxca.Stored(body);
            Description(other).Value = "Different product, same total";
            _f.Arca.Put(1, 1, 9, other);
            throw new HttpRequestException("response lost");
        });

        var result = await _f.Client.IssueAsync(MtxcaFixture.Invoice(), MtxcaFixture.Mtxca, Ct);

        result.Should().BeOfType<IssueResult.Conflict>().Which.Reason.Should().Contain("WSMTXCA consultation does not match the complete reserved request");
    }

    [Fact]
    public async Task Issue_LostResponse_MissingNestedEvidenceStaysIndeterminate()
    {
        _f.Arca.Once(FakeMtxca.Authorize, body =>
        {
            var partial = FakeMtxca.Stored(body);
            partial.Element("arrayItems")!.Remove();
            _f.Arca.Put(1, 1, 9, partial);
            throw new HttpRequestException("response lost");
        });

        var result = await _f.Client.IssueAsync(MtxcaFixture.Invoice(), MtxcaFixture.Mtxca, Ct);

        result.Should().BeOfType<IssueResult.Indeterminate>().Which.Lookup.Should().BeOfType<IndeterminateLookup.Incomplete>();
    }

    [Fact]
    public async Task Issue_LostResponse_AnUnexpectedExtraLineIsAConflict()
    {
        _f.Arca.Once(FakeMtxca.Authorize, body =>
        {
            var extra = FakeMtxca.Stored(body);
            var items = extra.Element("arrayItems")!;
            items.Add(new XElement(items.Element("item")!));
            _f.Arca.Put(1, 1, 9, extra);
            throw new HttpRequestException("response lost");
        });

        var result = await _f.Client.IssueAsync(MtxcaFixture.Invoice(), MtxcaFixture.Mtxca, Ct);

        result.Should().BeOfType<IssueResult.Conflict>();
    }

    [Fact]
    public async Task Issue_ApprovalForAnotherNumber_IsContradictoryAndNeverAuthorized()
    {
        _f.Arca.Once(FakeMtxca.Authorize, FakeMtxca.Approved(99));

        var result = await _f.Client.IssueAsync(MtxcaFixture.Invoice(), MtxcaFixture.Mtxca, Ct);

        var indeterminate = result.Should().BeOfType<IssueResult.Indeterminate>().Subject;
        indeterminate.Attempt.Reason.Should().Be(IndeterminateReason.ContradictoryResponse);
        indeterminate.Attempt.VoucherNumber.Should().Be(99);
    }

    // --- Con clave: registro v2 -----------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Keyed_WritesAVersion2RecordWithTheServiceAndTheLines()
    {
        var result = await _f.Client.IssueAsync(MtxcaFixture.Invoice(), MtxcaFixture.Keyed("k"), Ct);

        Authorized(result);
        var record = await AttemptAsync("k");
        record.V.Should().Be(2);
        record.Service.Should().Be(IssuanceService.Wsmtxca);
        record.Lines.Should().ContainSingle().Which.Description.Should().Be("Product");
        record.Number.Should().Be(9);
        var marker = StoreRecords.ReadSequence((await Store.GetAsync(MtxcaFixture.SequenceKey(), Ct))!);
        marker.Should().Match<SequenceRecord>(m => m.Key == "k" && m.Number == 9 && m.ResolvedAt != null);
    }

    [Fact]
    public async Task Keyed_Replay_RecoversByMatchWithoutAuthorizingAgain()
    {
        await _f.Client.IssueAsync(MtxcaFixture.Invoice(), MtxcaFixture.Keyed("k"), Ct);
        var stored = await Store.GetAsync(MtxcaFixture.AttemptKey("k"), Ct);

        var replay = await _f.Client.IssueAsync(MtxcaFixture.Invoice(), new IssueOptions { Service = IssuanceService.Wsmtxca, IdempotencyKey = "k", IncludeRequest = true }, Ct);

        var authorized = Authorized(replay);
        authorized.RecoveredByMatch.Should().BeTrue();
        authorized.Voucher.Coordinates.Number.Should().Be(9);
        replay.WsmtxcaRequest!.VoucherNumber.Should().Be(9);
        _f.Arca.CallCount(FakeMtxca.Authorize).Should().Be(1);
        (await Store.GetAsync(MtxcaFixture.AttemptKey("k"), Ct)).Should().Be(stored);
    }

    [Fact]
    public async Task Keyed_Replay_AVoucherWithOtherLinesIsAConflictAndIsNotSentAgain()
    {
        await _f.Client.IssueAsync(MtxcaFixture.Invoice(), MtxcaFixture.Keyed("k"), Ct);
        Description(_f.Arca.Voucher(1, 1, 9)!).Value = "Different product, same total";

        var replay = await _f.Client.IssueAsync(MtxcaFixture.Invoice(), MtxcaFixture.Keyed("k"), Ct);

        replay.Should().BeOfType<IssueResult.Conflict>();
        _f.Arca.CallCount(FakeMtxca.Authorize).Should().Be(1);
    }

    [Fact]
    public async Task Keyed_SameKeyOtherServiceIsAnIdempotencyMismatchBeforeAnyCall()
    {
        await _f.Client.IssueAsync(MtxcaFixture.Invoice(), MtxcaFixture.Keyed("k"), Ct);
        var calls = _f.Arca.TotalCalls;

        var act = () => _f.Client.IssueAsync(MtxcaFixture.Invoice(), new IssueOptions { IdempotencyKey = "k" }, Ct);

        (await act.Should().ThrowAsync<ArcaValidationException>()).Which.Code.Should().Be(ArcaValidationCodes.IdempotencyMismatch);
        _f.Arca.TotalCalls.Should().Be(calls);
    }

    [Fact]
    public async Task Keyed_AWsfeReservationCannotBeReusedThroughWsmtxca()
    {
        using var wsfe = new IssueFixture();
        var request = IssueFixture.Request();
        await wsfe.Client.IssueAsync(request, new IssueOptions { IdempotencyKey = "k" }, Ct);
        var calls = wsfe.Arca.TotalCalls;

        var act = () => wsfe.Client.IssueAsync(request, new IssueOptions { IdempotencyKey = "k", Service = IssuanceService.Wsmtxca }, Ct);

        (await act.Should().ThrowAsync<ArcaValidationException>()).Which.Code.Should().Be(ArcaValidationCodes.IdempotencyMismatch);
        wsfe.Arca.TotalCalls.Should().Be(calls);
        (StoreRecords.ReadAttempt((await wsfe.Store!.GetAsync(IssueFixture.AttemptKey("k"), Ct))!)).V.Should().Be(1);
    }

    [Fact]
    public async Task Recover_ConsultsTheReservedNumberThroughWsmtxcaAndNeverAuthorizes()
    {
        _f.Arca.OnceLoseResponse();
        var lost = await _f.Client.IssueAsync(MtxcaFixture.Invoice(), new IssueOptions { Service = IssuanceService.Wsmtxca, IdempotencyKey = "k", Number = 9 }, Ct);
        lost.Should().BeOfType<IssueResult.Authorized>();
        var before = _f.Arca.Operations.Count;

        var recovered = await _f.Client.RecoverAsync("k", new RecoverOptions { IncludeRequest = true }, Ct);

        Authorized(recovered).RecoveredByMatch.Should().BeTrue();
        recovered.WsmtxcaRequest.Should().NotBeNull();
        _f.Arca.Operations.Skip(before).Should().Equal(FakeMtxca.Query);
    }

    // --- Consultas ------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Lookup_Wsmtxca_ReturnsTheAuthorizedVoucherSummary()
    {
        await _f.Client.IssueAsync(MtxcaFixture.Invoice(), MtxcaFixture.Mtxca, Ct);

        var summary = await _f.Client.LookupAsync(new VoucherCoordinates(1, VoucherType.InvoiceA, 9), new LookupOptions { Service = IssuanceService.Wsmtxca }, Ct);

        summary.Should().NotBeNull();
        summary!.Should().Match<VoucherSummary>(s =>
            s.Number == 9 && s.SalesPoint == 1 && s.VoucherType == 1 && s.TotalAmount == 12_100 && s.NetAmount == 10_000 && s.VatAmount == 2100
            && s.Cae == FakeMtxca.Cae && s.Result == WsfeResult.Approved && s.CaeExpiry == new DateOnly(2026, 3, 14));
    }

    [Fact]
    public async Task Lookup_Wsmtxca_ReturnsNullForAMissingNumber()
    {
        var summary = await _f.Client.LookupAsync(new VoucherCoordinates(1, VoucherType.InvoiceA, 40), new LookupOptions { Service = IssuanceService.Wsmtxca }, Ct);

        summary.Should().BeNull();
    }

    [Fact]
    public async Task LastAuthorized_Wsmtxca_ReadsTheServiceOwnLastNumber()
    {
        var options = new LookupOptions { Service = IssuanceService.Wsmtxca };

        (await _f.Client.LastAuthorizedAsync(1, VoucherType.InvoiceA, options, Ct)).Should().Be(8);
        (await _f.Client.LastAuthorizedAsync(1, VoucherType.InvoiceB, options, Ct)).Should().Be(0);
        _f.Arca.VerifyOnlyWsmtxca();
    }

    [Fact]
    public async Task Lookup_UnknownService_Throws()
    {
        var act = () => _f.Client.LookupAsync(new VoucherCoordinates(1, VoucherType.InvoiceA, 9), new LookupOptions { Service = (IssuanceService)7 }, Ct);

        (await act.Should().ThrowAsync<ArcaValidationException>()).Which.Field.Should().Be("options.service");
    }

    // --- Secuencia ------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Sequence_TheBarrierConsultsAnUnresolvedWsmtxcaClaimAndSupersedesAnEmptyNumber()
    {
        _f.Arca.OnceFail(FakeMtxca.Authorize);
        (await _f.Client.IssueAsync(MtxcaFixture.Invoice(), MtxcaFixture.Keyed("a"), Ct)).Should().BeOfType<IssueResult.Indeterminate>();
        var before = _f.Arca.Operations.Count;

        var result = await _f.Client.IssueAsync(MtxcaFixture.Invoice(), MtxcaFixture.Keyed("b"), Ct);

        Authorized(result).Voucher.Coordinates.Number.Should().Be(9);
        _f.Arca.Operations.Skip(before).Should().Equal(FakeMtxca.Query, FakeMtxca.LastAuthorized, FakeMtxca.Authorize);
        var settled = StoreRecords.ReadSettled((await Store.GetAsync(MtxcaFixture.SettledKey("a"), Ct))!);
        settled.Should().Match<SettledRecord>(s => s.Kind == SettledKind.Superseded && s.By == "b" && s.Number == 9);
    }

    [Fact]
    public async Task Sequence_TheBarrierBlocksWhenTheNumberingAdvancedPastTheClaim()
    {
        _f.Arca.OnceFail(FakeMtxca.Authorize);
        await _f.Client.IssueAsync(MtxcaFixture.Invoice(), MtxcaFixture.Keyed("a"), Ct);
        _f.Arca.SetLast(1, 1, 9);

        var result = await _f.Client.IssueAsync(MtxcaFixture.Invoice(), new IssueOptions { Service = IssuanceService.Wsmtxca, IdempotencyKey = "b", IncludeRequest = true }, Ct);

        var blocked = result.Should().BeOfType<IssueResult.Indeterminate>().Subject;
        blocked.Lookup.Should().BeOfType<IndeterminateLookup.Blocked>().Which.By.Should().Be("a");
        result.WsmtxcaRequest.Should().NotBeNull();
        _f.Arca.CallCount(FakeMtxca.Authorize).Should().Be(1);
    }

    // --- Registros ------------------------------------------------------------------------------------------------------------------------

    private async Task<JsonObject> StoredJsonAsync(string key)
    {
        await _f.Client.IssueAsync(MtxcaFixture.Invoice(), MtxcaFixture.Keyed(key), Ct);
        return JsonNode.Parse((await Store.GetAsync(MtxcaFixture.AttemptKey(key), Ct))!)!.AsObject();
    }

    [Fact]
    public async Task Record_RoundTripsAndKeepsItsVersion()
    {
        var json = await StoredJsonAsync("k");

        var record = StoreRecords.ReadAttempt(json.ToJsonString());

        (record.V, record.Service, record.Lines!.Count).Should().Be((2, IssuanceService.Wsmtxca, 1));
        JsonNode.Parse(StoreRecords.Serialize(record))!.ToJsonString().Should().Be(json.ToJsonString());
    }

    [Fact]
    public async Task Record_Version2WithoutServiceIsCorrupt()
    {
        var json = await StoredJsonAsync("k");
        json.Remove("service");

        var act = () => StoreRecords.ReadAttempt(json.ToJsonString());

        act.Should().Throw<ArcaConfigurationException>();
    }

    [Fact]
    public async Task Record_AWsmtxcaRecordIsNeverReadAsVersion1()
    {
        var json = await StoredJsonAsync("k");
        json["v"] = 1;

        var act = () => StoreRecords.ReadAttempt(json.ToJsonString());

        act.Should().Throw<ArcaConfigurationException>();
    }

    [Fact]
    public async Task Record_WsmtxcaWithoutLinesIsCorrupt()
    {
        var json = await StoredJsonAsync("k");
        json.Remove("lines");

        var act = () => StoreRecords.ReadAttempt(json.ToJsonString());

        act.Should().Throw<ArcaConfigurationException>();
    }

    [Fact]
    public async Task Record_LinesThatDoNotSumTheHeaderAreCorrupt()
    {
        var json = await StoredJsonAsync("k");
        json["lines"]![0]!["amount"] = 12_000;

        var act = () => StoreRecords.ReadAttempt(json.ToJsonString());

        act.Should().Throw<ArcaConfigurationException>();
    }

    [Fact]
    public async Task Record_ALineOneCentOffIsToleratedLikeAHistoricalReservation()
    {
        var json = await StoredJsonAsync("k");
        json["lines"]![0]!["amount"] = 12_099;

        var record = StoreRecords.ReadAttempt(json.ToJsonString());

        record.Lines![0].Amount.Should().Be(12_099);
    }

    [Fact]
    public async Task Record_UnknownServiceIsCorrupt()
    {
        var json = await StoredJsonAsync("k");
        json["service"] = "Wsfex";

        var act = () => StoreRecords.ReadAttempt(json.ToJsonString());

        act.Should().Throw<ArcaConfigurationException>();
    }
}
