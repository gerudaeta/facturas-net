using System.Globalization;
using System.Xml.Linq;
using AwesomeAssertions;
using Facturas.Net.Tests.Support;

namespace Facturas.Net.Tests.Export;

/// <summary>Bloque "export notes" del original y los casos de notas E repartidos en el resto de <c>issuance-wsfex.test.ts</c>: emisión, vista previa, repetición y recuperación.</summary>
public class ExportNoteTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly XNamespace _ns = WsfexHarness.Namespace;
    private static readonly VoucherCoordinates _invoice = new(5, VoucherType.ExportInvoiceE, 1);

    private static ExportItem Adjustment(long amount = 10_000, decimal price = 100m) =>
        new() { Description = "Ajuste", Unit = 7, Quantity = 1m, UnitPrice = price, Amount = amount };

    private static ExportCreditNoteRequest Credit(VoucherCoordinates? target = null, long amount = 10_000, decimal price = 100m) =>
        new() { For = target ?? _invoice, Items = [Adjustment(amount, price)] };

    private static ExportDebitNoteRequest Debit(VoucherCoordinates? target = null) =>
        new() { For = target ?? _invoice, Items = [Adjustment(1000, 10m)] };

    private static async Task<WsfexFixture> InvoicedAsync(ExportIssueRequest? invoice = null)
    {
        var fixture = new WsfexFixture();
        (await fixture.Client.IssueAsync(invoice ?? WsfexFixture.Services(), cancellationToken: Ct)).Should().BeOfType<ExportIssueResult.Authorized>();
        return fixture;
    }

    private static XElement SentCmp(WsfexFixture fixture, int index) => fixture.Arca.Calls(FakeWsfex.Authorize)[index].Element(_ns + "Cmp")!;

    private static string Field(XElement cmp, string name) => cmp.Element(_ns + name)!.Value;

    private static async Task<ArcaValidationException> RefusedAsync(Func<Task> action) =>
        (await action.Should().ThrowAsync<ArcaValidationException>()).Which;

    [Fact]
    public async Task CreditsChosenLines_AndInheritsTheRestFromTheOriginal()
    {
        using var fixture = await InvoicedAsync();

        var result = await fixture.Client.IssueCreditNoteAsync(Credit(), cancellationToken: Ct);

        var voucher = result.Should().BeOfType<ExportIssueResult.Authorized>().Which.Voucher;
        (voucher.Coordinates.VoucherType, voucher.Coordinates.Number, voucher.RequestId).Should().Be((VoucherType.ExportCreditNoteE, 1L, 42L));
        voucher.Amounts.Should().Be(new IssueAmounts(10_000, 10_000, 0));
        var cmp = SentCmp(fixture, 1);
        Field(cmp, "Cbte_Tipo").Should().Be("21");
        Field(cmp, "Tipo_expo").Should().Be("2");
        Field(cmp, "Dst_cmp").Should().Be("203");
        Field(cmp, "Moneda_Id").Should().Be("DOL");
        Field(cmp, "Moneda_ctz").Should().Be("1450.5");
        decimal.Parse(Field(cmp, "Imp_total"), CultureInfo.InvariantCulture).Should().Be(100m);
        var associated = cmp.Element(_ns + "Cmps_asoc")!.Elements(_ns + "Cmp_asoc").Should().ContainSingle().Which;
        (Field(associated, "Cbte_tipo"), Field(associated, "Cbte_punto_vta"), Field(associated, "Cbte_nro")).Should().Be(("19", "5", "1"));
        cmp.Element(_ns + "Fecha_pago").Should().BeNull();
        Field(cmp, "Permiso_existente").Should().BeEmpty();
        cmp.Element(_ns + "CanMisMonExt").Should().BeNull();
        cmp.Element(_ns + "Forma_pago").Should().BeNull();
        fixture.Arca.VerifyOnlyWsfex();
    }

    [Fact]
    public async Task CreditsEveryLine_WithAll()
    {
        using var fixture = await InvoicedAsync();

        await fixture.Client.IssueCreditNoteAsync(new ExportCreditNoteRequest { For = _invoice, All = true }, cancellationToken: Ct);

        var cmp = SentCmp(fixture, 1);
        Field(cmp, "Cbte_Tipo").Should().Be("21");
        decimal.Parse(Field(cmp, "Imp_total"), CultureInfo.InvariantCulture).Should().Be(1500m);
        cmp.Element(_ns + "Items")!.Elements(_ns + "Item").Should().ContainSingle().Which.Element(_ns + "Pro_ds")!.Value.Should().Be("Desarrollo de software");
    }

    [Fact]
    public async Task RefusesANewRate_OnAServicesNote()
    {
        using var fixture = await InvoicedAsync();

        var error = await RefusedAsync(() => fixture.Client.IssueCreditNoteAsync(new ExportCreditNoteRequest { For = _invoice, All = true, ExchangeRate = 1500m }, cancellationToken: Ct));

        (error.Code, error.Field).Should().Be((ArcaValidationCodes.InvalidValue, "exchangeRate"));
        fixture.Arca.CallCount(FakeWsfex.Authorize).Should().Be(1);
    }

    [Fact]
    public async Task ANoteOfGoods_InheritsTheIncotermsAndTheLanguage_AndMayChangeTheRate()
    {
        using var fixture = await InvoicedAsync(WsfexFixture.Goods() with { Language = ExportLanguage.English });

        var result = await fixture.Client.IssueDebitNoteAsync(Debit() with { ExchangeRate = 1500m }, cancellationToken: Ct);

        result.Should().BeOfType<ExportIssueResult.Authorized>().Which.Voucher.Coordinates.VoucherType.Should().Be(VoucherType.ExportDebitNoteE);
        var cmp = SentCmp(fixture, 1);
        Field(cmp, "Cbte_Tipo").Should().Be("20");
        Field(cmp, "Tipo_expo").Should().Be("1");
        Field(cmp, "Incoterms").Should().Be("FOB");
        cmp.Element(_ns + "Incoterms_Ds").Should().BeNull();
        Field(cmp, "Moneda_ctz").Should().Be("1500");
        Field(cmp, "Idioma_cbte").Should().Be("2");
        Field(cmp, "Permiso_existente").Should().BeEmpty();
        cmp.Element(_ns + "Permisos").Should().BeNull();
    }

    [Fact]
    public async Task TheNoteTakesItsSalesPointDateAndTexts_FromTheRequest()
    {
        using var fixture = await InvoicedAsync();

        var request = Credit() with { SalesPoint = 7, Date = new DateOnly(2026, 10, 3), Observations = "obs", CommercialObservations = "comm" };
        await fixture.Client.IssueCreditNoteAsync(request, cancellationToken: Ct);

        var cmp = SentCmp(fixture, 1);
        (Field(cmp, "Punto_vta"), Field(cmp, "Fecha_cbte"), Field(cmp, "Obs"), Field(cmp, "Obs_comerciales")).Should().Be(("7", "20261003", "obs", "comm"));
        Field(cmp.Element(_ns + "Cmps_asoc")!.Element(_ns + "Cmp_asoc")!, "Cbte_punto_vta").Should().Be("5");
    }

    [Fact]
    public async Task ADebitNoteMayAdjustOnlyAnInvoice_AndACreditNoteAnInvoiceOrADebitNote()
    {
        using var fixture = await InvoicedAsync();
        (await fixture.Client.IssueDebitNoteAsync(Debit(), cancellationToken: Ct)).Should().BeOfType<ExportIssueResult.Authorized>();
        var debitNote = new VoucherCoordinates(5, VoucherType.ExportDebitNoteE, 1);

        (await fixture.Client.IssueCreditNoteAsync(Credit(debitNote), cancellationToken: Ct)).Should().BeOfType<ExportIssueResult.Authorized>();
        var credit = new VoucherCoordinates(5, VoucherType.ExportCreditNoteE, 1);
        var onCredit = await RefusedAsync(() => fixture.Client.IssueCreditNoteAsync(Credit(credit), cancellationToken: Ct));
        var debitOnDebit = await RefusedAsync(() => fixture.Client.IssueDebitNoteAsync(Debit(debitNote), cancellationToken: Ct));

        (onCredit.Code, onCredit.Field, onCredit.Expected).Should().Be((ArcaValidationCodes.InvalidValue, "for.voucherType", "19 or 20"));
        (debitOnDebit.Field, debitOnDebit.Expected).Should().Be(("for.voucherType", "19, a Factura E"));
        fixture.Arca.CallCount(FakeWsfex.Authorize).Should().Be(3);
    }

    [Fact]
    public async Task ADomesticOriginalType_IsRefusedBeforeAnyCall()
    {
        using var fixture = new WsfexFixture();

        var credit = await RefusedAsync(() => fixture.Client.IssueCreditNoteAsync(Credit(new VoucherCoordinates(5, VoucherType.InvoiceA, 1)), cancellationToken: Ct));
        var preview = await RefusedAsync(() => fixture.Client.PreviewDebitNoteAsync(Debit(new VoucherCoordinates(5, VoucherType.InvoiceA, 1)), cancellationToken: Ct));

        credit.Field.Should().Be("for.voucherType");
        preview.Field.Should().Be("for.voucherType");
        fixture.Arca.Operations.Should().BeEmpty();
    }

    [Fact]
    public async Task ADomesticOriginalType_FaultsTheTask_AfterTheOptionsAreValidated()
    {
        using var fixture = new WsfexFixture();
        var note = Credit(new VoucherCoordinates(5, VoucherType.InvoiceA, 1));

        // El error llega por la Task, como en la vista previa: la llamada en sí no lanza.
        var task = fixture.Client.IssueCreditNoteAsync(note, cancellationToken: Ct);
        var refused = await RefusedAsync(() => task);
        var options = await RefusedAsync(() => fixture.Client.IssueCreditNoteAsync(note, new IssueOptions { Number = 7 }, Ct));

        refused.Field.Should().Be("for.voucherType");
        options.Field.Should().Be("options.number");
        fixture.Arca.Operations.Should().BeEmpty();
    }

    [Fact]
    public async Task FailsClearly_WhenArcaHasNoSuchOriginal()
    {
        using var fixture = new WsfexFixture();

        var error = await RefusedAsync(() => fixture.Client.IssueCreditNoteAsync(new ExportCreditNoteRequest { For = new VoucherCoordinates(5, VoucherType.ExportInvoiceE, 8), All = true }, cancellationToken: Ct));

        (error.Code, error.Field, error.Expected).Should().Be((ArcaValidationCodes.InvalidValue, "for", "an authorized export voucher"));
        fixture.Arca.CallCount(FakeWsfex.Authorize).Should().Be(0);
    }

    [Theory]
    [InlineData(0, 1L, "for.salesPoint")]
    [InlineData(99_999, 1L, "for.salesPoint")]
    [InlineData(5, 0L, "for.number")]
    [InlineData(5, 100_000_000L, "for.number")]
    public async Task RefusesOriginalCoordinatesOutOfBounds_BeforeAnyCall(int salesPoint, long number, string field)
    {
        using var fixture = new WsfexFixture();

        var error = await RefusedAsync(() => fixture.Client.IssueCreditNoteAsync(new ExportCreditNoteRequest { For = new VoucherCoordinates(salesPoint, VoucherType.ExportInvoiceE, number), All = true }, cancellationToken: Ct));

        (error.Code, error.Field).Should().Be((ArcaValidationCodes.InvalidValue, field));
        fixture.Arca.Operations.Should().BeEmpty();
    }

    [Fact]
    public async Task RefusesAnOriginalThatIsNotAuthorized()
    {
        using var fixture = await InvoicedAsync();
        fixture.Arca.Voucher(5, 19, 1)!.Element(_ns + "Resultado")!.Value = "R";

        var error = await RefusedAsync(() => fixture.Client.IssueCreditNoteAsync(Credit(), cancellationToken: Ct));

        (error.Field, error.Expected).Should().Be(("for", "an authorized voucher"));
    }

    [Fact]
    public async Task AnOriginalThatReportsNoExportType_IsAConfigurationError()
    {
        using var fixture = await InvoicedAsync();
        fixture.Arca.Voucher(5, 19, 1)!.Element(_ns + "Tipo_expo")!.Remove();

        var error = (await ((Func<Task>)(() => fixture.Client.IssueCreditNoteAsync(Credit(), cancellationToken: Ct))).Should().ThrowAsync<ArcaConfigurationException>()).Which;

        error.Message.Should().Be("The original voucher reports no export type.");
        fixture.Arca.CallCount(FakeWsfex.Authorize).Should().Be(1);
    }

    [Fact]
    public async Task ANoteOfServices_CannotBeDatedBeforeItsOriginal()
    {
        using var fixture = await InvoicedAsync();

        var error = await RefusedAsync(() => fixture.Client.IssueCreditNoteAsync(Credit() with { Date = new DateOnly(2026, 10, 1) }, cancellationToken: Ct));

        (error.Field, error.Expected).Should().Be(("date", "on or after the original's date for services"));
    }

    [Fact]
    public async Task ANoteOutsideTheDateWindow_IsRefused_ForIssuanceAndPreviewAlike()
    {
        // Con bienes no rige la regla de fecha de servicios: queda solo la ventana.
        using var fixture = await InvoicedAsync(WsfexFixture.Goods());
        var request = Credit() with { Date = new DateOnly(2026, 9, 1) };

        var issue = await RefusedAsync(() => fixture.Client.IssueCreditNoteAsync(request, cancellationToken: Ct));
        var preview = await RefusedAsync(() => fixture.Client.PreviewCreditNoteAsync(request, cancellationToken: Ct));

        issue.Code.Should().Be(ArcaValidationCodes.DateOutsideWindow);
        preview.Code.Should().Be(ArcaValidationCodes.DateOutsideWindow);
        fixture.Arca.CallCount(FakeWsfex.Authorize).Should().Be(1);
    }

    [Fact]
    public async Task RefusesACreditNoteWithBothItemsAndAll()
    {
        using var fixture = await InvoicedAsync();

        var error = await RefusedAsync(() => fixture.Client.IssueCreditNoteAsync(Credit() with { All = true }, cancellationToken: Ct));

        (error.Code, error.Field).Should().Be((ArcaValidationCodes.InvalidValue, "all"));
        fixture.Arca.CallCount(FakeWsfex.Authorize).Should().Be(1);
    }

    [Fact]
    public async Task RefusesANoteWithNeitherItemsNorAll()
    {
        using var fixture = await InvoicedAsync();

        var credit = await RefusedAsync(() => fixture.Client.IssueCreditNoteAsync(new ExportCreditNoteRequest { For = _invoice }, cancellationToken: Ct));
        var debit = await RefusedAsync(() => fixture.Client.IssueDebitNoteAsync(new ExportDebitNoteRequest { For = _invoice, Items = null! }, cancellationToken: Ct));

        credit.Field.Should().Be("items");
        debit.Field.Should().Be("items");
        fixture.Arca.CallCount(FakeWsfex.Authorize).Should().Be(1);
    }

    [Fact]
    public async Task RefusesAllBeforeReserving_WhenArcaReportsNoLines()
    {
        using var fixture = await InvoicedAsync();
        fixture.Arca.Voucher(5, 19, 1)!.Element(_ns + "Items")!.RemoveNodes();

        var error = await RefusedAsync(() => fixture.Client.IssueCreditNoteAsync(new ExportCreditNoteRequest { For = _invoice, All = true }, WsfexFixture.Keyed("note-1"), Ct));

        (error.Code, error.Field).Should().Be((ArcaValidationCodes.InvalidValue, "all"));
        (await fixture.Store!.GetAsync(WsfexFixture.AttemptKey("note-1"), Ct)).Should().BeNull();
    }

    [Fact]
    public async Task CreditsAnOriginalsLines_WithTheirExactDecimals()
    {
        using var fixture = await InvoicedAsync();
        var stored = fixture.Arca.Voucher(5, 19, 1)!;
        var line = stored.Element(_ns + "Items")!.Element(_ns + "Item")!;
        line.Element(_ns + "Pro_qty")!.Value = "123456789012.123456";
        line.Element(_ns + "Pro_precio_uni")!.Value = "0.01";
        line.Element(_ns + "Pro_total_item")!.Value = "1234567890.12";
        stored.Element(_ns + "Imp_total")!.Value = "1234567890.12";

        await fixture.Client.IssueCreditNoteAsync(new ExportCreditNoteRequest { For = _invoice, All = true }, cancellationToken: Ct);

        SentCmp(fixture, 1).Element(_ns + "Items")!.Element(_ns + "Item")!.Element(_ns + "Pro_qty")!.Value.Should().Be("123456789012.123456");
    }

    [Fact]
    public async Task PreviewsADebitNote_FromTheOriginal_WithoutReservingAnything()
    {
        using var fixture = await InvoicedAsync();

        var preview = await fixture.Client.PreviewDebitNoteAsync(Debit(), cancellationToken: Ct);

        preview.VoucherType.Should().Be(VoucherType.ExportDebitNoteE);
        preview.VoucherClass.Should().Be("E");
        preview.Service.Should().Be(ArcaService.Wsfex);
        preview.Amounts.Should().Be(new IssueAmounts(1000, 1000, 0));
        preview.Date.Should().Be(new DateOnly(2026, 10, 2));
        var original = preview.Originals.Should().ContainSingle().Which;
        (original.Number, original.RequestId, original.VoucherType).Should().Be((1L, 41L, 19));
        preview.Header.Should().BeEquivalentTo(new ExportHeader(ExportType.Services, 203, "Joao Da Silva", "Rua 76 km 34.5 Alagoas", "DOL", ExportLanguage.Spanish)
        {
            ReceiverTaxId = "PJ54482221-l",
            ExchangeRate = 1450.5m,
        });
        preview.Request.AssociatedVouchers.Should().ContainSingle().Which.Should().Be(new WsfexAssociatedVoucher(19, 5, 1, null));
        fixture.Arca.CallCount(FakeWsfex.Authorize).Should().Be(1);
        fixture.Arca.CallCount(FakeWsfex.LastVoucher).Should().Be(1);
    }

    [Fact]
    public async Task PreviewsACreditNote_ForEveryLine()
    {
        using var fixture = await InvoicedAsync();

        var preview = await fixture.Client.PreviewCreditNoteAsync(new ExportCreditNoteRequest { For = _invoice, All = true }, cancellationToken: Ct);

        preview.VoucherType.Should().Be(VoucherType.ExportCreditNoteE);
        preview.Amounts.Should().Be(new IssueAmounts(150_000, 150_000, 0));
        preview.Originals.Should().ContainSingle();
    }

    [Fact]
    public void AnInvoicePreview_HasNoOriginals()
    {
        using var fixture = new WsfexFixture();

        fixture.Client.Preview(WsfexFixture.Services()).Originals.Should().BeNull();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NotePreviews_RefuseAServiceOption_LikeIssuance(bool credit)
    {
        using var fixture = new WsfexFixture();
        var options = new LookupOptions { Service = IssuanceService.Wsmtxca };

        var error = await RefusedAsync(() => credit
            ? fixture.Client.PreviewCreditNoteAsync(Credit(new VoucherCoordinates(5, VoucherType.ExportInvoiceE, 1)), options, Ct)
            : fixture.Client.PreviewDebitNoteAsync(Debit(new VoucherCoordinates(5, VoucherType.ExportInvoiceE, 1)), options, Ct));

        (error.Code, error.Field).Should().Be((ArcaValidationCodes.InvalidValue, "options.service"));
        fixture.Arca.Operations.Should().BeEmpty();
    }

    [Fact]
    public async Task NoteIssuance_RefusesAServiceOrAReservedNumber_BeforeAnyCall()
    {
        using var fixture = new WsfexFixture();

        var service = await RefusedAsync(() => fixture.Client.IssueCreditNoteAsync(Credit(), new IssueOptions { Service = IssuanceService.Wsmtxca }, Ct));
        var number = await RefusedAsync(() => fixture.Client.IssueDebitNoteAsync(Debit(), new IssueOptions { Number = 3 }, Ct));

        (service.Field, number.Field).Should().Be(("options.service", "options.number"));
        fixture.Arca.Operations.Should().BeEmpty();
    }

    [Fact]
    public async Task NotePreviews_UseTheRepresentedTaxIdForTheLookup_AndValidateIt()
    {
        using var fixture = new WsfexFixture();

        var error = await RefusedAsync(() => fixture.Client.PreviewCreditNoteAsync(Credit(), new LookupOptions { RepresentedTaxId = "123" }, Ct));

        error.Field.Should().Be("options.representedTaxId");
        fixture.Arca.Operations.Should().BeEmpty();
    }

    [Fact]
    public async Task ReplaysAKeyedNote_FromItsReservation_WithoutReadingTheOriginalAgain()
    {
        using var fixture = await InvoicedAsync();

        var first = await fixture.Client.IssueCreditNoteAsync(Credit(), WsfexFixture.Keyed("note-1"), Ct);
        var queries = fixture.Arca.CallCount(FakeWsfex.Query);
        var again = await fixture.Client.IssueCreditNoteAsync(Credit(), WsfexFixture.Keyed("note-1"), Ct);

        first.Should().BeOfType<ExportIssueResult.Authorized>();
        var replayed = again.Should().BeOfType<ExportIssueResult.Authorized>().Which;
        (replayed.Voucher.RequestId, replayed.Voucher.Coordinates.Number, replayed.Voucher.Coordinates.VoucherType).Should().Be((42L, 1L, VoucherType.ExportCreditNoteE));
        fixture.Arca.Sent().Should().Equal((41L, 1L), (42L, 1L), (42L, 1L));
        // Lo único que se consulta después es el propio comprobante de la nota (21), nunca el original (19).
        fixture.Arca.Calls(FakeWsfex.Query).Skip(queries).Should().OnlyContain(call => call.Element(_ns + "Cmp")!.Element(_ns + "Cbte_tipo")!.Value == "21");
    }

    [Fact]
    public async Task RefusesANoteKeyReusedWithDifferentInput_OrAsAnotherOperation()
    {
        using var fixture = await InvoicedAsync();
        await fixture.Client.IssueCreditNoteAsync(Credit(), WsfexFixture.Keyed("note-1"), Ct);

        var otherItems = await RefusedAsync(() => fixture.Client.IssueCreditNoteAsync(Credit(amount: 5000, price: 50m), WsfexFixture.Keyed("note-1"), Ct));
        var otherOperation = await RefusedAsync(() => fixture.Client.IssueDebitNoteAsync(new ExportDebitNoteRequest { For = _invoice, Items = [Adjustment()] }, WsfexFixture.Keyed("note-1"), Ct));
        var otherDate = await RefusedAsync(() => fixture.Client.IssueCreditNoteAsync(Credit() with { Date = new DateOnly(2026, 10, 3) }, WsfexFixture.Keyed("note-1"), Ct));

        otherItems.Code.Should().Be(ArcaValidationCodes.IdempotencyMismatch);
        otherOperation.Code.Should().Be(ArcaValidationCodes.IdempotencyMismatch);
        otherDate.Code.Should().Be(ArcaValidationCodes.IdempotencyMismatch);
        fixture.Arca.Sent().Should().HaveCount(2);
    }

    [Fact]
    public async Task IssuesANoteFromTheInputAsItWasWhenCalled()
    {
        using var fixture = await InvoicedAsync();
        var items = new List<ExportItem> { Adjustment(1000, 10m) };
        var request = new ExportCreditNoteRequest { For = _invoice, Items = items };
        fixture.Arca.Respond(FakeWsfex.Query, _ =>
        {
            // El llamador cambia su lista mientras se lee el original.
            items[0] = Adjustment(10_000, 100m);
            return null;
        });

        var outcome = await fixture.Client.IssueCreditNoteAsync(request, WsfexFixture.Keyed("note-1"), Ct);

        outcome.Should().BeOfType<ExportIssueResult.Authorized>();
        decimal.Parse(Field(SentCmp(fixture, 1), "Imp_total"), CultureInfo.InvariantCulture).Should().Be(10m);
        // La reserva es del pedido como se llamó, no como quedó.
        var again = await fixture.Client.IssueCreditNoteAsync(Credit(amount: 1000, price: 10m), WsfexFixture.Keyed("note-1"), Ct);
        again.Should().BeOfType<ExportIssueResult.Authorized>();
    }

    [Fact]
    public async Task RecoversANoteReservation_FromArcasRecord_WithoutSending()
    {
        using var fixture = await InvoicedAsync();
        fixture.Arca.OnceLoseResponse();
        var issued = await fixture.Client.IssueCreditNoteAsync(Credit(), WsfexFixture.Keyed("note-1"), Ct);
        issued.Should().BeOfType<ExportIssueResult.Authorized>().Which.RecoveredByMatch.Should().BeTrue();

        var result = await fixture.Client.RecoverExportAsync("note-1", cancellationToken: Ct);

        var recovered = result.Should().BeOfType<ExportIssueResult.Authorized>().Which;
        recovered.RecoveredByMatch.Should().BeTrue();
        recovered.Voucher.Coordinates.Should().Be(new VoucherCoordinates(5, VoucherType.ExportCreditNoteE, 1));
        recovered.Voucher.RequestId.Should().Be(42);
        fixture.Arca.CallCount(FakeWsfex.Authorize).Should().Be(2);
    }

    [Fact]
    public async Task ANoteWhoseStoredRecordLinksAnotherOriginal_IsAConflict()
    {
        using var fixture = await InvoicedAsync();
        (await fixture.Client.IssueAsync(WsfexFixture.Services(), cancellationToken: Ct)).Should().BeOfType<ExportIssueResult.Authorized>();
        fixture.Arca.OnceStoreEditedAndLoseResponse(body =>
        {
            var copy = new XElement(body);
            copy.Element(_ns + "Cmp")!.Element(_ns + "Cmps_asoc")!.Element(_ns + "Cmp_asoc")!.Element(_ns + "Cbte_nro")!.Value = "2";
            return copy;
        });

        var result = await fixture.Client.IssueCreditNoteAsync(new ExportCreditNoteRequest { For = _invoice, All = true }, cancellationToken: Ct);

        result.Should().BeOfType<ExportIssueResult.Conflict>();
    }

    [Fact]
    public async Task RecoversANoteOfGoods_ThatNeverSendsItsIncotermsDetail()
    {
        using var fixture = await InvoicedAsync(WsfexFixture.Goods());
        fixture.Arca.OnceLoseResponse();

        var result = await fixture.Client.IssueCreditNoteAsync(new ExportCreditNoteRequest { For = _invoice, All = true }, cancellationToken: Ct);

        var recovered = result.Should().BeOfType<ExportIssueResult.Authorized>().Which;
        recovered.RecoveredByMatch.Should().BeTrue();
        recovered.Voucher.Coordinates.Should().Be(new VoucherCoordinates(5, VoucherType.ExportCreditNoteE, 1));
    }

    [Fact]
    public async Task ANoteNumberingIsItsOwn_AndLastAuthorizedRoutesIt()
    {
        using var fixture = await InvoicedAsync();
        await fixture.Client.IssueCreditNoteAsync(Credit(), cancellationToken: Ct);
        await fixture.Client.IssueCreditNoteAsync(Credit(), cancellationToken: Ct);

        (await fixture.Client.LastAuthorizedAsync(5, VoucherType.ExportCreditNoteE, cancellationToken: Ct)).Should().Be(2);
        (await fixture.Client.LastAuthorizedAsync(5, VoucherType.ExportInvoiceE, cancellationToken: Ct)).Should().Be(1);
        (await fixture.Client.LookupExportAsync(new VoucherCoordinates(5, VoucherType.ExportCreditNoteE, 2), cancellationToken: Ct))!.VoucherType.Should().Be(21);
    }
}
