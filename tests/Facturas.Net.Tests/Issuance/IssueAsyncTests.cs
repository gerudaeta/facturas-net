using System.Xml.Linq;
using AwesomeAssertions;
using Facturas.Net.Tests.Support;

namespace Facturas.Net.Tests.Issuance;

/// <summary>IssueAsync sin clave de idempotencia: validación previa, un solo envío y a lo sumo una consulta.</summary>
public sealed class IssueAsyncTests : IDisposable
{
    private static readonly XNamespace _ns = WsfeHarness.Namespace;
    private readonly IssueFixture _f = new(withStore: false);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _f.Dispose();

    [Fact]
    public async Task Authorized_ReadsTheNextNumberAuthorizesOnceAndNeverLooksUp()
    {
        var result = await _f.Client.IssueAsync(IssueFixture.Request(), cancellationToken: Ct);

        var authorized = result.Should().BeOfType<IssueResult.Authorized>().Subject;
        authorized.RecoveredByMatch.Should().BeFalse();
        authorized.Voucher.Coordinates.Should().Be(new VoucherCoordinates(1, VoucherType.InvoiceC, 77));
        authorized.Voucher.Cae.Should().Be(FakeArca.Cae);
        authorized.Voucher.CaeExpiry.Should().Be(new DateOnly(2026, 3, 14));
        authorized.Voucher.Amounts.SentTotal.Should().Be(10_000);
        authorized.Authorization!.DetailResult.Should().Be(WsfeResult.Approved);
        authorized.Request.Should().BeNull();
        _f.Arca.CallCount(FakeArca.LastAuthorized).Should().Be(1);
        _f.Arca.CallCount(FakeArca.Authorize).Should().Be(1);
        _f.Arca.CallCount(FakeArca.Query).Should().Be(0);
        _f.Arca.Calls(FakeArca.Authorize)[0].Descendants(_ns + "CbteDesde").Single().Value.Should().Be("77");
    }

    [Fact]
    public async Task IncludeRequest_AttachesTheSentVoucherWithItsNumber()
    {
        var result = await _f.Client.IssueAsync(IssueFixture.Request(), new IssueOptions { IncludeRequest = true }, Ct);

        result.Request.Should().NotBeNull();
        result.Request!.VoucherNumber.Should().Be(77);
        result.Request.TotalAmount.Should().Be(10_000);
    }

    [Fact]
    public async Task ReservedNumber_IsUsedWithoutReadingTheNextOne()
    {
        _f.Arca.SetLast(1, IssueFixture.InvoiceC, 8);

        var result = await _f.Client.IssueAsync(IssueFixture.Request(), new IssueOptions { Number = 9 }, Ct);

        result.Should().BeOfType<IssueResult.Authorized>().Which.Voucher.Coordinates.Number.Should().Be(9);
        _f.Arca.CallCount(FakeArca.LastAuthorized).Should().Be(0);
    }

    [Theory]
    [InlineData(10015)]
    [InlineData(10016)]
    public async Task Rejected_ReturnsTheIssuesAndNeverLooksUpOrRetriesWithoutAKey(int code)
    {
        _f.Arca.OnceReject(code);

        var result = await _f.Client.IssueAsync(IssueFixture.Request(), cancellationToken: Ct);

        var rejected = result.Should().BeOfType<IssueResult.Rejected>().Subject;
        rejected.Attempted.Number.Should().Be(77);
        rejected.Issues.Should().ContainSingle().Which.Code.Should().Be(code);
        rejected.Authorization.DetailResult.Should().Be(WsfeResult.Rejected);
        _f.Arca.CallCount(FakeArca.Authorize).Should().Be(1);
        _f.Arca.CallCount(FakeArca.Query).Should().Be(0);
    }

    [Fact]
    public async Task Indeterminate_WhenARCAHasNothingAtTheNumber_IsNotFound()
    {
        _f.Arca.OnceTimeout(FakeArca.Authorize);

        var result = await _f.Client.IssueAsync(IssueFixture.Request(), cancellationToken: Ct);

        var indeterminate = result.Should().BeOfType<IssueResult.Indeterminate>().Subject;
        indeterminate.Attempt.Reason.Should().Be(IndeterminateReason.TransportError);
        indeterminate.Lookup.Should().BeOfType<IndeterminateLookup.NotFound>();
        indeterminate.Attempted.Number.Should().Be(77);
        _f.Arca.CallCount(FakeArca.Authorize).Should().Be(1);
        _f.Arca.CallCount(FakeArca.Query).Should().Be(1);
    }

    [Fact]
    public async Task Indeterminate_WhenTheLookupFindsTheSameVoucher_IsAuthorizedByMatch()
    {
        _f.Arca.OnceLoseResponse();

        var result = await _f.Client.IssueAsync(IssueFixture.Request(), cancellationToken: Ct);

        var authorized = result.Should().BeOfType<IssueResult.Authorized>().Subject;
        authorized.RecoveredByMatch.Should().BeTrue();
        authorized.Recovery!.Attempt.Reason.Should().Be(IndeterminateReason.TransportError);
        authorized.Recovery.Lookup.Number.Should().Be(77);
        authorized.Voucher.Cae.Should().Be(FakeArca.Cae);
        _f.Arca.CallCount(FakeArca.Authorize).Should().Be(1);
        _f.Arca.CallCount(FakeArca.Query).Should().Be(1);
    }

    [Fact]
    public async Task Indeterminate_WhenADifferentVoucherOccupiesTheNumber_IsAConflict()
    {
        await _f.Client.IssueAsync(IssueFixture.Request(20_000), cancellationToken: Ct);
        _f.Arca.OnceStaleLast(76);
        _f.Arca.OnceTimeout(FakeArca.Authorize);

        var result = await _f.Client.IssueAsync(IssueFixture.Request(), cancellationToken: Ct);

        var conflict = result.Should().BeOfType<IssueResult.Conflict>().Subject;
        conflict.Found.Number.Should().Be(77);
        conflict.Reason.Should().Contain("totalAmount");
        conflict.Attempt!.Reason.Should().Be(IndeterminateReason.TransportError);
    }

    [Fact]
    public async Task TheLookupFailing_LeavesTheOutcomeIndeterminateWithoutResubmitting()
    {
        _f.Arca.OnceTimeout(FakeArca.Authorize);
        _f.Arca.OnceFail(FakeArca.Query);

        var result = await _f.Client.IssueAsync(IssueFixture.Request(), cancellationToken: Ct);

        result.Should().BeOfType<IssueResult.Indeterminate>().Which.Lookup.Should().BeOfType<IndeterminateLookup.Failed>()
            .Which.Error.Name.Should().Be(nameof(ArcaTransportException));
        _f.Arca.CallCount(FakeArca.Authorize).Should().Be(1);
    }

    [Fact]
    public async Task NextNumberReadFailure_ThrowsAndNeverAuthorizes()
    {
        _f.Arca.OnceFail(FakeArca.LastAuthorized);

        var act = () => _f.Client.IssueAsync(IssueFixture.Request(), cancellationToken: Ct);

        await act.Should().ThrowAsync<ArcaTransportException>();
        _f.Arca.CallCount(FakeArca.Authorize).Should().Be(0);
    }

    [Fact]
    public async Task InvalidNextNumber_ThrowsAServiceErrorAndNeverWrites()
    {
        _f.Arca.OnceStaleLast(99_999_999);

        var act = () => _f.Client.IssueAsync(IssueFixture.Request(), cancellationToken: Ct);

        (await act.Should().ThrowAsync<ArcaServiceException>()).Which.Operation.Should().Be(FakeArca.LastAuthorized);
        _f.Arca.CallCount(FakeArca.Authorize).Should().Be(0);
        _f.Arca.CallCount(FakeArca.Query).Should().Be(0);
    }

    [Fact]
    public async Task RejectedTicket_ResubmitsOnceWithAFreshTicket()
    {
        _f.Arca.Once(FakeArca.Authorize, FakeArca.GlobalError(600, "ValidacionDeToken: Token vencido"));

        var result = await _f.Client.IssueAsync(IssueFixture.Request(), cancellationToken: Ct);

        result.Should().BeOfType<IssueResult.Authorized>().Which.RecoveredByMatch.Should().BeFalse();
        _f.Arca.CallCount(FakeArca.Authorize).Should().Be(2);
        _f.Arca.LoginCount.Should().Be(2);
        _f.Arca.CallCount(FakeArca.Query).Should().Be(0);
    }

    [Fact]
    public async Task RejectedTicket_NeverResubmitsWhenTheCallerAlreadyForcedARefresh()
    {
        _f.Arca.Once(FakeArca.Authorize, FakeArca.GlobalError(600, "ValidacionDeToken: Token vencido"));

        var result = await _f.Client.IssueAsync(IssueFixture.Request(), new IssueOptions { ForceRefresh = true }, Ct);

        result.Should().BeOfType<IssueResult.Indeterminate>().Which.Attempt.Reason.Should().Be(IndeterminateReason.AuthenticationRejected);
        _f.Arca.CallCount(FakeArca.Authorize).Should().Be(1);
    }

    [Fact]
    public async Task RejectedTicketTwice_IsIndeterminateNotFound()
    {
        _f.Arca.Once(FakeArca.Authorize, FakeArca.GlobalError(600, "ValidacionDeToken: Token vencido"));
        _f.Arca.Once(FakeArca.Authorize, FakeArca.GlobalError(600, "ValidacionDeToken: Token vencido"));

        var result = await _f.Client.IssueAsync(IssueFixture.Request(), cancellationToken: Ct);

        var indeterminate = result.Should().BeOfType<IssueResult.Indeterminate>().Subject;
        indeterminate.Attempt.Reason.Should().Be(IndeterminateReason.AuthenticationRejected);
        indeterminate.Lookup.Should().BeOfType<IndeterminateLookup.NotFound>();
        _f.Arca.CallCount(FakeArca.Authorize).Should().Be(2);
    }

    [Fact]
    public async Task InvalidInput_ThrowsBeforeAnyCall()
    {
        var act = () => _f.Client.IssueAsync(IssueFixture.Request() with { SalesPoint = 0 }, cancellationToken: Ct);
        var outside = () => _f.Client.IssueAsync(IssueFixture.Request(date: new DateOnly(2026, 1, 1)), cancellationToken: Ct);

        await act.Should().ThrowAsync<ArcaValidationException>();
        (await outside.Should().ThrowAsync<ArcaValidationException>()).Which.Code.Should().Be(ArcaValidationCodes.DateOutsideWindow);
        _f.Arca.TotalCalls.Should().Be(0);
        _f.Arca.LoginCount.Should().Be(0);
    }

    [Theory]
    [InlineData(0L, null, "options.number")]
    [InlineData(100_000_000L, null, "options.number")]
    [InlineData(null, "123", "options.representedTaxId")]
    [InlineData(null, "2012345678a", "options.representedTaxId")]
    public async Task InvalidOptions_ThrowBeforeAnyCall(long? number, string? represented, string field)
    {
        var act = () => _f.Client.IssueAsync(IssueFixture.Request(), new IssueOptions { Number = number, RepresentedTaxId = represented }, Ct);

        var error = (await act.Should().ThrowAsync<ArcaValidationException>()).Which;
        error.Code.Should().Be(ArcaValidationCodes.InvalidValue);
        error.Field.Should().Be(field);
        _f.Arca.TotalCalls.Should().Be(0);
    }

    [Theory]
    [InlineData("")]
    [InlineData("long")]
    public async Task InvalidIdempotencyKey_ThrowsBeforeAnyCall(string key)
    {
        using var keyed = new IssueFixture();
        var value = key == "long" ? new string('x', 256) : key;

        var act = () => keyed.Client.IssueAsync(IssueFixture.Request(), new IssueOptions { IdempotencyKey = value }, Ct);

        (await act.Should().ThrowAsync<ArcaValidationException>()).Which.Field.Should().Be("options.idempotencyKey");
        keyed.Arca.TotalCalls.Should().Be(0);
    }

    [Fact]
    public async Task KeyWithoutStore_ThrowsAConfigurationErrorBeforeAnyCall()
    {
        var act = () => _f.Client.IssueAsync(IssueFixture.Request(), new IssueOptions { IdempotencyKey = "sale" }, Ct);

        await act.Should().ThrowAsync<ArcaConfigurationException>();
        _f.Arca.TotalCalls.Should().Be(0);
        _f.Arca.LoginCount.Should().Be(0);
    }

    [Fact]
    public async Task RepresentedTaxId_IsTheAuthCuitOfEveryWsfeCallAndTheTicketStaysTheClients()
    {
        _f.Arca.SetLast(1, IssueFixture.InvoiceC, 76);
        _f.Arca.OnceLoseResponse();

        var result = await _f.Client.IssueAsync(IssueFixture.Request(), new IssueOptions { RepresentedTaxId = IssueFixture.Represented }, Ct);

        result.Should().BeOfType<IssueResult.Authorized>().Which.RecoveredByMatch.Should().BeTrue();
        foreach (var operation in new[] { FakeArca.LastAuthorized, FakeArca.Authorize, FakeArca.Query })
        {
            _f.Arca.Calls(operation).Should().ContainSingle().Which.Descendants(_ns + "Cuit").Single().Value.Should().Be(IssueFixture.Represented);
        }

        _f.Arca.LoginCount.Should().Be(1);
    }

    [Fact]
    public async Task WithoutRepresentedTaxId_TheAuthCuitIsTheClients()
    {
        await _f.Client.IssueAsync(IssueFixture.Request(), cancellationToken: Ct);

        _f.Arca.Calls(FakeArca.Authorize).Single().Descendants(_ns + "Cuit").Single().Value.Should().Be(IssueFixture.TaxId);
    }

    [Fact]
    public async Task CancelledBeforeDispatch_ThrowsAndNothingIsSent()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        var act = () => _f.Client.IssueAsync(IssueFixture.Request(), cancellationToken: cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        _f.Arca.CallCount(FakeArca.Authorize).Should().Be(0);
    }

    [Fact]
    public async Task CancelledAfterDispatch_IsIndeterminateAbortedWithoutRunningTheLookup()
    {
        using var cts = new CancellationTokenSource();
        _f.Arca.Once(FakeArca.Authorize, _ =>
        {
            cts.Cancel();
            throw new OperationCanceledException(cts.Token);
        });

        var result = await _f.Client.IssueAsync(IssueFixture.Request(), cancellationToken: cts.Token);

        result.Should().BeOfType<IssueResult.Indeterminate>().Which.Lookup.Should().BeOfType<IndeterminateLookup.Aborted>();
        _f.Arca.CallCount(FakeArca.Query).Should().Be(0);
    }

    [Fact]
    public async Task LookupAndLastAuthorized_UseTheRepresentedCuitAndReturnNullOrZeroWhenEmpty()
    {
        await _f.Client.IssueAsync(IssueFixture.Request(), cancellationToken: Ct);
        var options = new LookupOptions { RepresentedTaxId = IssueFixture.Represented };

        var found = await _f.Client.LookupAsync(new VoucherCoordinates(1, VoucherType.InvoiceC, 77), options, Ct);
        var missing = await _f.Client.LookupAsync(new VoucherCoordinates(1, VoucherType.InvoiceC, 78), cancellationToken: Ct);
        var last = await _f.Client.LastAuthorizedAsync(1, VoucherType.InvoiceC, options, Ct);
        var never = await _f.Client.LastAuthorizedAsync(2, VoucherType.InvoiceC, cancellationToken: Ct);

        found!.Number.Should().Be(77);
        found.Cae.Should().Be(FakeArca.Cae);
        found.Date.Should().Be(new DateOnly(2026, 3, 4));
        missing.Should().BeNull();
        last.Should().Be(77);
        never.Should().Be(0);
        _f.Arca.Calls(FakeArca.Query)[0].Descendants(_ns + "Cuit").Single().Value.Should().Be(IssueFixture.Represented);
        _f.Arca.Calls(FakeArca.LastAuthorized).Last().Descendants(_ns + "Cuit").Single().Value.Should().Be(IssueFixture.TaxId);
    }

    [Fact]
    public async Task Lookup_WhenARCAAnswersOtherCoordinates_Throws()
    {
        await _f.Client.IssueAsync(IssueFixture.Request(), cancellationToken: Ct);
        var other = _f.Arca.Voucher(1, IssueFixture.InvoiceC, 77)!;
        var tampered = new XElement(other);
        tampered.Element(_ns + "CbteDesde")!.Value = "78";
        tampered.Element(_ns + "CbteHasta")!.Value = "78";
        _f.Arca.Once(FakeArca.Query, FakeArca.Found(tampered));

        var act = () => _f.Client.LookupAsync(new VoucherCoordinates(1, VoucherType.InvoiceC, 77), cancellationToken: Ct);

        (await act.Should().ThrowAsync<ArcaServiceException>()).Which.Operation.Should().Be(FakeArca.Query);
    }

    [Theory]
    [InlineData(0, 11, 7, "voucher.salesPoint")]
    [InlineData(1, 1000, 7, "voucher.voucherType")]
    [InlineData(1, 11, 0, "voucher.number")]
    public async Task Lookup_InvalidCoordinates_ThrowBeforeAnyCall(int salesPoint, int voucherType, long number, string field)
    {
        var act = () => _f.Client.LookupAsync(new VoucherCoordinates(salesPoint, (VoucherType)voucherType, number), cancellationToken: Ct);

        (await act.Should().ThrowAsync<ArcaValidationException>()).Which.Field.Should().Be(field);
        _f.Arca.TotalCalls.Should().Be(0);
    }

    [Theory]
    [InlineData(0, "sequence.salesPoint")]
    [InlineData(100_000, "sequence.salesPoint")]
    public async Task LastAuthorized_InvalidSequence_ThrowsBeforeAnyCall(int salesPoint, string field)
    {
        var act = () => _f.Client.LastAuthorizedAsync(salesPoint, VoucherType.InvoiceC, cancellationToken: Ct);

        (await act.Should().ThrowAsync<ArcaValidationException>()).Which.Field.Should().Be(field);
        _f.Arca.TotalCalls.Should().Be(0);
    }
}
