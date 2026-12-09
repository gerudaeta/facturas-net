using AwesomeAssertions;
using Facturas.Net.Tests.Support;

namespace Facturas.Net.Tests.Wsmtxca;

/// <summary>Lecturas de WSMTXCA: último autorizado, consulta de comprobante y puntos de venta.</summary>
public class WsmtxcaReadTests
{
    private const string Last = "consultarUltimoComprobanteAutorizado";
    private const string Query = "consultarComprobante";
    private const string SalesPoints = "consultarPuntosVenta";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Fixture(string name) => Fixtures.Read($"Wsmtxca/{name}");

    private static string Issues(params (int Code, string Message)[] issues) =>
        $"{{\"arrayErrores\":{{\"codigoDescripcion\":[{string.Join(",", issues.Select(i => $"{{\"codigo\":{i.Code},\"descripcion\":\"{i.Message}\"}}"))}]}}}}";

    private static string Wrap(string op, string inner) => $"{{\"{op}Response\":{inner}}}";

    // --- último autorizado ---

    [Fact]
    public async Task Last_ReadsTheNumber_WithTheDefaultTaxId()
    {
        var harness = new WsmtxcaHarness().EnqueueTree(Last, Fixture("consultar-ultimo-comprobante.response.tree.json"));

        var number = await harness.Client.GetLastAuthorizedVoucherAsync(4, 1, cancellationToken: Ct);

        number.Should().Be(4);
        harness.Operation().Elements().First().Element("cuitRepresentada")!.Value.Should().Be("20123456789");
    }

    [Fact]
    public async Task Last_Error1502_IsAnEmptySequence()
    {
        var harness = new WsmtxcaHarness().EnqueueTree(Last, Fixture("consultar-ultimo-comprobante-1502.response.tree.json"));

        (await harness.Client.GetLastAuthorizedVoucherAsync(4, 1, cancellationToken: Ct)).Should().Be(0);
    }

    [Fact]
    public async Task Last_Mixed1502AndOther_IsAServiceError()
    {
        var harness = new WsmtxcaHarness().EnqueueTree(Last, Wrap(Last, Issues((1502, "No hay"), (602, "Otro"))));

        var error = (await ((Func<Task>)(() => harness.Client.GetLastAuthorizedVoucherAsync(4, 1, cancellationToken: Ct))).Should().ThrowAsync<ArcaServiceException>()).Which;

        error.Message.Should().Be("Error 1502: No hay | Error 602: Otro");
        error.ServiceCode.Should().Be("1502");
        error.Service.Should().Be(ArcaService.Wsmtxca);
        error.Operation.Should().Be(Last);
    }

    [Theory]
    [InlineData("<consultarUltimoComprobanteAutorizadoResponse/>")]
    [InlineData("<numeroComprobante>12abc</numeroComprobante>")]
    [InlineData("<numeroComprobante>100000000</numeroComprobante>")]
    [InlineData("<numeroComprobante/>")]
    [InlineData("<numeroComprobante>-1</numeroComprobante>")]
    public async Task Last_InvalidNumber_IsAnInvalidResponse_WithoutRetry(string content)
    {
        var harness = new WsmtxcaHarness().EnqueueBody($"<consultarUltimoComprobanteAutorizadoResponse xmlns=\"{WsmtxcaHarness.Namespace}\">{content}</consultarUltimoComprobanteAutorizadoResponse>");

        var error = (await ((Func<Task>)(() => harness.Client.GetLastAuthorizedVoucherAsync(4, 1, cancellationToken: Ct))).Should().ThrowAsync<ArcaInvalidSoapResponseException>()).Which;

        error.Message.Should().Be("Invalid WSMTXCA last authorized number");
        harness.WsmtxcaRequests.Should().ContainSingle();
        harness.LoginCount.Should().Be(1);
    }

    [Theory]
    [InlineData("0", 0)]
    [InlineData("99999999", 99_999_999)]
    public async Task Last_ExplicitBoundaries_AreAccepted(string wire, long expected)
    {
        var harness = new WsmtxcaHarness().EnqueueTree(Last, Wrap(Last, $"{{\"numeroComprobante\":\"{wire}\"}}"));

        (await harness.Client.GetLastAuthorizedVoucherAsync(4, 1, cancellationToken: Ct)).Should().Be(expected);
    }

    [Theory]
    [InlineData("cbteNro")]
    [InlineData("nroComprobante")]
    public async Task Last_AcceptsTheAlternativeFieldNames(string field)
    {
        var harness = new WsmtxcaHarness().EnqueueTree(Last, Wrap(Last, $"{{\"{field}\":\"7\"}}"));

        (await harness.Client.GetLastAuthorizedVoucherAsync(4, 1, cancellationToken: Ct)).Should().Be(7);
    }

    [Fact]
    public async Task Last_ReadsRetryOnceAfterAnAuthRejection_AndForceRefreshLogsInAgain()
    {
        var harness = new WsmtxcaHarness()
            .EnqueueFault("No autorizado a acceder al servicio", "soapenv:Client")
            .EnqueueTree(Last, Fixture("consultar-ultimo-comprobante.response.tree.json"));

        (await harness.Client.GetLastAuthorizedVoucherAsync(4, 1, cancellationToken: Ct)).Should().Be(4);

        harness.LoginCount.Should().Be(2);
        harness.WsmtxcaRequests.Should().HaveCount(2);
    }

    [Fact]
    public async Task Last_AuthRejectedTwice_Throws()
    {
        var harness = new WsmtxcaHarness()
            .EnqueueFault("No autorizado a acceder al servicio", "soapenv:Client")
            .EnqueueFault("No autorizado a acceder al servicio", "soapenv:Client");

        await ((Func<Task>)(() => harness.Client.GetLastAuthorizedVoucherAsync(4, 1, cancellationToken: Ct))).Should().ThrowAsync<ArcaAuthenticationException>();

        harness.WsmtxcaRequests.Should().HaveCount(2);
    }

    // --- consulta de comprobante ---

    [Fact]
    public async Task Lookup_DateOnlyVoucher_IsFound_AndSendsTheRepresentedTaxId()
    {
        var harness = new WsmtxcaHarness().EnqueueTree(Query, Fixture("consultar-comprobante-date-only.response.tree.json"));

        var voucher = await harness.Client.LookupVoucherAsync(8, 6, 25, 20304050607, cancellationToken: Ct);

        voucher!.InvoiceDate.Should().Be(new DateOnly(2026, 3, 1));
        harness.Operation().Elements().First().Element("cuitRepresentada")!.Value.Should().Be("20304050607");
    }

    [Fact]
    public async Task Lookup_TypedFields_AreMappedInCents()
    {
        var harness = new WsmtxcaHarness().EnqueueTree(Query, Fixture("consultar-comprobante-typed.response.tree.json"));

        var voucher = await harness.Client.LookupVoucherAsync(8, 6, 25, cancellationToken: Ct);

        voucher.Should().NotBeNull();
        voucher!.VoucherType.Should().Be(6);
        voucher.SalesPoint.Should().Be(8);
        voucher.VoucherNumber.Should().Be(25);
        voucher.InvoiceDate.Should().Be(new DateOnly(2026, 3, 1));
        voucher.Cae.Should().Be("74123456789012");
        voucher.CaeExpiry.Should().Be(new DateOnly(2026, 3, 11));
        voucher.DocumentType.Should().Be(80);
        voucher.DocumentNumber.Should().Be("30717329654");
        voucher.ReceiverVatConditionId.Should().Be(1);
        voucher.TaxableAmount.Should().Be(10000);
        voucher.NonTaxableAmount.Should().Be(0);
        voucher.ExemptAmount.Should().Be(0);
        voucher.SubtotalAmount.Should().Be(10000);
        voucher.TaxAmount.Should().Be(200);
        voucher.VatAmount.Should().Be(2100);
        voucher.TotalAmount.Should().Be(12300);
        voucher.CurrencyId.Should().Be("PES");
        voucher.ExchangeRate.Should().Be(1m);
        voucher.Concept.Should().Be(1);
        voucher.Raw.Name.LocalName.Should().Be("comprobante");
    }

    [Fact]
    public async Task Lookup_WithoutTributes_HasZeroTaxAmount_AndAmountsOffTheCentAreAbsent()
    {
        var harness = new WsmtxcaHarness().EnqueueTree(Query, Wrap(Query, "{\"comprobante\":{\"importeTotal\":\"10.005\",\"importeGravado\":\"x\",\"fechaEmision\":\"20260301\"}}"));

        var voucher = await harness.Client.LookupVoucherAsync(8, 6, 25, cancellationToken: Ct);

        voucher!.TaxAmount.Should().Be(0);
        voucher.TotalAmount.Should().BeNull();
        voucher.TaxableAmount.Should().BeNull();
        voucher.VatAmount.Should().BeNull();
    }

    [Fact]
    public async Task Lookup_Error1503Only_IsNotFound()
    {
        var harness = new WsmtxcaHarness().EnqueueTree(Query, Fixture("consultar-comprobante-1503.response.tree.json"));

        (await harness.Client.LookupVoucherAsync(8, 6, 25, cancellationToken: Ct)).Should().BeNull();
    }

    [Fact]
    public async Task Lookup_OtherErrors_AreServiceErrors_IncludingAMixedList()
    {
        var harness = new WsmtxcaHarness()
            .EnqueueTree(Query, Wrap(Query, Issues((602, "Validación de fecha CAEA"))))
            .EnqueueTree(Query, Wrap(Query, Issues((1503, "El comprobante debe existir"), (602, "Validación de fecha CAEA"))));

        var single = (await ((Func<Task>)(() => harness.Client.LookupVoucherAsync(8, 6, 25, cancellationToken: Ct))).Should().ThrowAsync<ArcaServiceException>()).Which;
        single.ServiceCode.Should().Be("602");
        single.Operation.Should().Be(Query);
        single.Service.Should().Be(ArcaService.Wsmtxca);

        await ((Func<Task>)(() => harness.Client.LookupVoucherAsync(8, 6, 25, cancellationToken: Ct))).Should().ThrowAsync<ArcaServiceException>();
    }

    [Theory]
    [InlineData("<consultarComprobanteResponse/>")]
    [InlineData("<resultado>A</resultado>")]
    public async Task Lookup_WithoutVoucher_ThrowsMissingDate(string content)
    {
        var harness = new WsmtxcaHarness().EnqueueBody($"<consultarComprobanteResponse xmlns=\"{WsmtxcaHarness.Namespace}\">{content}</consultarComprobanteResponse>");

        var error = (await ((Func<Task>)(() => harness.Client.LookupVoucherAsync(8, 6, 25, cancellationToken: Ct))).Should().ThrowAsync<ArcaServiceException>()).Which;

        error.Message.Should().Be("WSMTXCA did not return the voucher issue date");
    }

    [Theory]
    [InlineData("comprobanteResponse")]
    [InlineData("comprobante")]
    [InlineData("cmp")]
    public async Task Lookup_AcceptsTheVoucherUnderEachKnownName(string name)
    {
        var harness = new WsmtxcaHarness().EnqueueTree(Query, Wrap(Query, $"{{\"{name}\":{{\"CbteFch\":\"20260301\",\"CAE\":\"5\",\"fechaVencimientoCAE\":\"20260310\"}}}}"));

        var voucher = await harness.Client.LookupVoucherAsync(8, 6, 25, cancellationToken: Ct);

        voucher!.InvoiceDate.Should().Be(new DateOnly(2026, 3, 1));
        voucher.Cae.Should().Be("5");
        voucher.CaeExpiry.Should().Be(new DateOnly(2026, 3, 10));
    }

    [Theory]
    [InlineData("numeroComprobante", 99_999_999)]
    [InlineData("numeroPuntoVenta", 99_999)]
    [InlineData("codigoTipoComprobante", 999)]
    public async Task Lookup_IdentityFields_AreStrict_AndAbsenceIsKept(string field, long max)
    {
        foreach (var bad in new[] { "", "0", (max + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), "12abc" })
        {
            var harness = new WsmtxcaHarness().EnqueueBody($"<consultarComprobanteResponse xmlns=\"{WsmtxcaHarness.Namespace}\"><comprobante><{field}>{bad}</{field}><fechaEmision>20260301</fechaEmision></comprobante></consultarComprobanteResponse>");
            var error = (await ((Func<Task>)(() => harness.Client.LookupVoucherAsync(8, 6, 25, cancellationToken: Ct))).Should().ThrowAsync<ArcaInvalidSoapResponseException>()).Which;
            error.Message.Should().Be($"Invalid WSMTXCA {field}");
            harness.WsmtxcaRequests.Should().ContainSingle();
        }

        var absent = new WsmtxcaHarness().EnqueueTree(Query, Wrap(Query, "{\"comprobante\":{\"fechaEmision\":\"20260301\"}}"));
        var voucher = (await absent.Client.LookupVoucherAsync(8, 6, 25, cancellationToken: Ct))!;
        (voucher.VoucherNumber, voucher.SalesPoint, voucher.VoucherType).Should().Be(((long?)null, (int?)null, (int?)null));

        var edge = new WsmtxcaHarness().EnqueueTree(Query, Wrap(Query, $"{{\"comprobante\":{{\"{field}\":\"{max}\",\"fechaEmision\":\"20260301\"}}}}"));
        var found = (await edge.Client.LookupVoucherAsync(8, 6, 25, cancellationToken: Ct))!;
        (field switch
        {
            "numeroComprobante" => found.VoucherNumber,
            "numeroPuntoVenta" => found.SalesPoint,
            _ => found.VoucherType,
        }).Should().Be(max);
    }

    // --- puntos de venta ---

    [Fact]
    public async Task SalesPoints_AreMapped_WithBlockedAndDeletedAt()
    {
        var harness = new WsmtxcaHarness().EnqueueTree(SalesPoints, Fixture("consultar-puntos-venta.response.tree.json"));

        var salesPoints = await harness.Client.GetSalesPointsAsync(20304050607, cancellationToken: Ct);

        salesPoints.Should().Equal(
            new WsmtxcaSalesPoint(1, false, null),
            new WsmtxcaSalesPoint(2, true, new DateOnly(2026, 3, 1)));
        harness.Operation().Elements().Should().ContainSingle();
    }

    [Fact]
    public async Task SalesPoints_ReadRecoversOnceFromAnAuthRejection()
    {
        var harness = new WsmtxcaHarness()
            .EnqueueFault("No autorizado a acceder al servicio", "soapenv:Client")
            .EnqueueTree(SalesPoints, Wrap(SalesPoints, "{\"arrayPuntosVenta\":{\"puntoVenta\":{\"numeroPuntoVenta\":1,\"bloqueado\":\"N\"}}}"));

        (await harness.Client.GetSalesPointsAsync(cancellationToken: Ct)).Should().ContainSingle().Which.Number.Should().Be(1);

        harness.LoginCount.Should().Be(2);
        harness.WsmtxcaRequests.Should().HaveCount(2);
    }

    [Theory]
    [InlineData("")]
    [InlineData("12abc")]
    [InlineData("0")]
    [InlineData("100000")]
    public async Task SalesPoints_InvalidNumber_RejectsTheWholeList(string number)
    {
        var harness = new WsmtxcaHarness().EnqueueBody($"<consultarPuntosVentaResponse xmlns=\"{WsmtxcaHarness.Namespace}\"><arrayPuntosVenta><puntoVenta><numeroPuntoVenta>1</numeroPuntoVenta></puntoVenta><puntoVenta><numeroPuntoVenta>{number}</numeroPuntoVenta></puntoVenta></arrayPuntosVenta></consultarPuntosVentaResponse>");

        await ((Func<Task>)(() => harness.Client.GetSalesPointsAsync(cancellationToken: Ct))).Should().ThrowAsync<ArcaInvalidSoapResponseException>();

        harness.WsmtxcaRequests.Should().ContainSingle();
    }

    [Fact]
    public async Task SalesPoints_EntryWithoutNumber_IsRejected()
    {
        var harness = new WsmtxcaHarness().EnqueueBody($"<consultarPuntosVentaResponse xmlns=\"{WsmtxcaHarness.Namespace}\"><arrayPuntosVenta><puntoVenta/></arrayPuntosVenta></consultarPuntosVentaResponse>");

        await ((Func<Task>)(() => harness.Client.GetSalesPointsAsync(cancellationToken: Ct))).Should().ThrowAsync<ArcaInvalidSoapResponseException>();
    }

    [Fact]
    public async Task SalesPoints_SingleEntryUpToTheDomainLimit_IsAccepted()
    {
        var harness = new WsmtxcaHarness().EnqueueTree(SalesPoints, Wrap(SalesPoints, "{\"arrayPuntosVenta\":{\"puntoVenta\":{\"numeroPuntoVenta\":\"99999\"}}}"));

        (await harness.Client.GetSalesPointsAsync(cancellationToken: Ct)).Should().ContainSingle().Which.Number.Should().Be(99_999);
    }

    [Theory]
    [InlineData("<consultarPuntosVentaResponse/>")]
    [InlineData("<consultarPuntosVentaResponse><arrayPuntosVenta/></consultarPuntosVentaResponse>")]
    public async Task SalesPoints_EmptyList_IsKept(string body)
    {
        var harness = new WsmtxcaHarness().EnqueueBody(body.Replace("<consultarPuntosVentaResponse", $"<consultarPuntosVentaResponse xmlns=\"{WsmtxcaHarness.Namespace}\"", StringComparison.Ordinal));

        (await harness.Client.GetSalesPointsAsync(cancellationToken: Ct)).Should().BeEmpty();
    }

    [Fact]
    public async Task SalesPoints_Errors_AreServiceErrors()
    {
        var harness = new WsmtxcaHarness().EnqueueTree(SalesPoints, Wrap(SalesPoints, Issues((1000, "Falla"))));

        var error = (await ((Func<Task>)(() => harness.Client.GetSalesPointsAsync(cancellationToken: Ct))).Should().ThrowAsync<ArcaServiceException>()).Which;

        error.Message.Should().Be("Error 1000: Falla");
    }
}
