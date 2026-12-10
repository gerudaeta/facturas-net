using System.Xml.Linq;
using AwesomeAssertions;
using Facturas.Net.Tests.Support;

namespace Facturas.Net.Tests.Wsfex;

/// <summary>Formato de cable de <c>FEXAuthorize</c> y validación estructural previa a cualquier I/O (bloque "issue wire format" del original).</summary>
public class WsfexAuthorizeRequestTests
{
    private static readonly XNamespace _ns = WsfexHarness.Namespace;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static WsfexHarness AuthorizedHarness() => new WsfexHarness().EnqueueOk("FEXAuthorize", AuthorizedResult());

    internal static string AuthorizedResult() =>
        "<FEXResultAuth><Id>41</Id><Cuit>20123456786</Cuit><Cbte_tipo>19</Cbte_tipo><Punto_vta>3</Punto_vta><Cbte_nro>7</Cbte_nro>"
        + "<Cae>75123456789012</Cae><Fch_venc_Cae>20261011</Fch_venc_Cae><Fch_cbte>20261001</Fch_cbte><Resultado>A</Resultado><Reproceso>N</Reproceso><Motivos_Obs></Motivos_Obs></FEXResultAuth>";

    private static XElement Cmp(WsfexHarness harness) => harness.Operation().Element(_ns + "Cmp")!;

    private static string[] Names(XElement element) => [.. element.Elements().Select(e => e.Name.LocalName)];

    private static Task Check(WsfexHarness harness, string name) =>
        Verify(XDocument.Parse(harness.WsfexRequests[0].Body)).UseDirectory("Snapshots").UseFileName($"WsfexRequest.FEXAuthorize_{name}");

    [Fact]
    public async Task SerializesEveryCmpFieldInRequestSequenceOrder()
    {
        var harness = AuthorizedHarness();

        await harness.Client.AuthorizeAsync(WsfexVouchers.FullDebitNote(), 41, 7, cancellationToken: Ct);

        Names(harness.Operation()).Should().Equal("Auth", "Cmp");
        Names(harness.Operation().Element(_ns + "Auth")!).Should().Equal("Token", "Sign", "Cuit");
        Names(Cmp(harness)).Should().Equal(
            "Id", "Fecha_cbte", "Cbte_Tipo", "Punto_vta", "Cbte_nro", "Tipo_expo", "Permiso_existente", "Permisos", "Dst_cmp", "Cliente",
            "Cuit_pais_cliente", "Domicilio_cliente", "Id_impositivo", "Moneda_Id", "Moneda_ctz", "CanMisMonExt", "Obs_comerciales", "Imp_total",
            "Obs", "Cmps_asoc", "Forma_pago", "Incoterms", "Incoterms_Ds", "Idioma_cbte", "Items", "Fecha_pago", "Actividades");
        var permit = Cmp(harness).Element(_ns + "Permisos")!.Element(_ns + "Permiso")!;
        (permit.Element(_ns + "Id_permiso")!.Value, permit.Element(_ns + "Dst_merc")!.Value).Should().Be(("09052EC01006154G", "203"));
        var associated = Cmp(harness).Element(_ns + "Cmps_asoc")!.Element(_ns + "Cmp_asoc")!;
        Names(associated).Should().Equal("Cbte_tipo", "Cbte_punto_vta", "Cbte_nro", "Cbte_cuit");
        associated.Elements().Select(e => e.Value).Should().Equal("19", "3", "6", "20123456786");
        Cmp(harness).Element(_ns + "Actividades")!.Element(_ns + "Actividad")!.Element(_ns + "Id")!.Value.Should().Be("11211");
        Names(Cmp(harness).Element(_ns + "Items")!.Element(_ns + "Item")!).Should().Equal(
            "Pro_codigo", "Pro_ds", "Pro_qty", "Pro_umed", "Pro_precio_uni", "Pro_bonificacion", "Pro_total_item");
        Cmp(harness).Element(_ns + "Permiso_existente")!.Value.Should().Be("S");
    }

    [Fact]
    public async Task KeepsPermisoExistenteEmptyInPlace_AndOmitsAbsentOptionals()
    {
        var harness = AuthorizedHarness();

        await harness.Client.AuthorizeAsync(WsfexVouchers.ServicesInvoice(), 42, 1, cancellationToken: Ct);

        Names(Cmp(harness)).Should().Equal(
            "Id", "Cbte_Tipo", "Punto_vta", "Cbte_nro", "Tipo_expo", "Permiso_existente", "Dst_cmp", "Cliente", "Domicilio_cliente", "Id_impositivo",
            "Moneda_Id", "CanMisMonExt", "Imp_total", "Idioma_cbte", "Items");
        Cmp(harness).Element(_ns + "Permiso_existente")!.Value.Should().BeEmpty();
        Cmp(harness).Element(_ns + "CanMisMonExt")!.Value.Should().Be("S");
        var item = Cmp(harness).Element(_ns + "Items")!.Element(_ns + "Item")!;
        item.Elements().Select(e => (e.Name.LocalName, e.Value)).Should().Equal(("Pro_ds", "Servicio"), ("Pro_umed", "99"), ("Pro_total_item", "100.00"));
    }

    [Fact]
    public async Task SendsTheRequestOnce_WithTheRepresentedTaxId_AndNeverRetries()
    {
        var harness = AuthorizedHarness();

        await harness.Client.AuthorizeAsync(WsfexVouchers.GoodsInvoice(), 41, 7, 30712345678, cancellationToken: Ct);

        harness.WsfexRequests.Should().ContainSingle();
        harness.LoginCount.Should().Be(1);
        harness.WsfexRequests[0].Headers["SOAPAction"].Should().Be("\"http://ar.gov.afip.dif.fexv1/FEXAuthorize\"");
        harness.Operation().Element(_ns + "Auth")!.Element(_ns + "Cuit")!.Value.Should().Be("30712345678");
    }

    [Fact]
    public async Task SerializesAmountsAndDecimals_InTheirShortestExactForm()
    {
        var harness = AuthorizedHarness();
        var voucher = WsfexVouchers.GoodsInvoice() with
        {
            ExchangeRate = 1450.250000m,
            TotalAmount = 48990,
            Items =
            [
                new WsfexItem { Description = "Producto", Quantity = 0.1m, Unit = 7, UnitPrice = 0100.500000m, Discount = 1.25m, Amount = 49880 },
                new WsfexItem { Description = "Descuento", Unit = 99, Amount = -890 },
            ],
        };

        await harness.Client.AuthorizeAsync(voucher, 41, 7, cancellationToken: Ct);

        Cmp(harness).Element(_ns + "Moneda_ctz")!.Value.Should().Be("1450.25");
        Cmp(harness).Element(_ns + "Imp_total")!.Value.Should().Be("489.90");
        var items = Cmp(harness).Element(_ns + "Items")!.Elements().ToList();
        items[0].Elements().Select(e => (e.Name.LocalName, e.Value)).Should().Equal(
            ("Pro_ds", "Producto"), ("Pro_qty", "0.1"), ("Pro_umed", "7"), ("Pro_precio_uni", "100.5"), ("Pro_bonificacion", "1.25"), ("Pro_total_item", "498.80"));
        items[1].Elements().Select(e => (e.Name.LocalName, e.Value)).Should().Equal(("Pro_ds", "Descuento"), ("Pro_umed", "99"), ("Pro_total_item", "-8.90"));
    }

    [Fact]
    public async Task WritesZeroAsZero_NotAnEmptyOrScaledDecimal()
    {
        var harness = AuthorizedHarness();
        var voucher = WsfexVouchers.GoodsInvoice() with
        {
            Items = [new WsfexItem { Description = "x", Quantity = 1000000000000m - 1m, Unit = 7, UnitPrice = 0.000001m, Discount = 0.00m, Amount = 1 }],
            TotalAmount = 1,
        };

        await harness.Client.AuthorizeAsync(voucher, 41, 7, cancellationToken: Ct);

        var item = Cmp(harness).Element(_ns + "Items")!.Element(_ns + "Item")!;
        item.Element(_ns + "Pro_qty")!.Value.Should().Be("999999999999");
        item.Element(_ns + "Pro_precio_uni")!.Value.Should().Be("0.000001");
        item.Element(_ns + "Pro_bonificacion")!.Value.Should().Be("0");
    }

    [Fact]
    public async Task WritesVoucherAndPaymentDatesAsYyyyMmDd()
    {
        var harness = AuthorizedHarness();

        await harness.Client.AuthorizeAsync(WsfexVouchers.GoodsInvoice() with { PaymentDate = new DateOnly(2026, 10, 15) }, 41, 7, cancellationToken: Ct);

        Cmp(harness).Element(_ns + "Fecha_cbte")!.Value.Should().Be("20261001");
        Cmp(harness).Element(_ns + "Fecha_pago")!.Value.Should().Be("20261015");
    }

    [Fact]
    public async Task DropsEmptyPermitAssociatedVoucherAndActivityLists()
    {
        var harness = AuthorizedHarness();

        await harness.Client.AuthorizeAsync(WsfexVouchers.GoodsInvoice() with { Permits = [], AssociatedVouchers = [], Activities = [] }, 41, 7, cancellationToken: Ct);

        Names(Cmp(harness)).Should().NotContain(["Permisos", "Cmps_asoc", "Actividades"]);
    }

    [Fact]
    public async Task KeepsAnEmptyOptionalTextElement_WhenTheCallerSetsItEmpty()
    {
        var harness = AuthorizedHarness();

        await harness.Client.AuthorizeAsync(WsfexVouchers.GoodsInvoice() with { Observations = string.Empty }, 41, 7, cancellationToken: Ct);

        Cmp(harness).Element(_ns + "Obs")!.Value.Should().BeEmpty();
    }

    private static readonly Dictionary<string, (string Code, Func<WsfexVoucher, WsfexVoucher> Change)> _malformed = new()
    {
        ["voucherType"] = (ArcaValidationCodes.InvalidValue, v => v with { VoucherType = 6 }),
        ["exportType"] = (ArcaValidationCodes.InvalidValue, v => v with { ExportType = 3 }),
        ["language"] = (ArcaValidationCodes.InvalidValue, v => v with { Language = 4 }),
        ["salesPoint"] = (ArcaValidationCodes.InvalidValue, v => v with { SalesPoint = 0 }),
        ["destination"] = (ArcaValidationCodes.InvalidValue, v => v with { Destination = 1000 }),
        ["receiverCountryTaxId"] = (ArcaValidationCodes.InvalidValue, v => v with { ReceiverCountryTaxId = "5000000001" }),
        ["receiverName"] = (ArcaValidationCodes.InvalidValue, v => v with { ReceiverName = " " }),
        ["currencyId"] = (ArcaValidationCodes.InvalidValue, v => v with { CurrencyId = "" }),
        ["exchangeRate"] = (ArcaValidationCodes.InvalidExchangeRate, v => v with { ExchangeRate = 12345.5m }),
        ["totalAmount"] = (ArcaValidationCodes.InvalidAmount, v => v with { TotalAmount = -1 }),
        ["items"] = (ArcaValidationCodes.MissingField, v => v with { Items = [] }),
        ["items[0].quantity"] = (ArcaValidationCodes.InvalidAmount, v => v with { Items = [Item(i => i with { Quantity = 0.0000001m })] }),
        ["items[0].unitPrice"] = (ArcaValidationCodes.InvalidAmount, v => v with { Items = [Item(i => i with { UnitPrice = -1m })] }),
        ["items[0].discount"] = (ArcaValidationCodes.InvalidAmount, v => v with { Items = [Item(i => i with { Discount = 1_234_567_890_123m })] }),
        ["items[0].amount"] = (ArcaValidationCodes.InvalidAmount, v => v with { Items = [Item(i => i with { Amount = 1_000_000_000_000_000 })] }),
        ["items[0].unit"] = (ArcaValidationCodes.InvalidValue, v => v with { Items = [Item(i => i with { Unit = 100 })] }),
        ["items[0].description"] = (ArcaValidationCodes.InvalidValue, v => v with { Items = [Item(i => i with { Description = "" })] }),
        ["activities[0].id"] = (ArcaValidationCodes.InvalidValue, v => v with { Activities = [new WsfexActivity("1234567")] }),
        ["associatedVouchers[0].issuerTaxId"] = (ArcaValidationCodes.InvalidValue, v => v with { AssociatedVouchers = [new WsfexAssociatedVoucher(19, 1, 1, "123")] }),
        ["associatedVouchers[0].number"] = (ArcaValidationCodes.InvalidValue, v => v with { AssociatedVouchers = [new WsfexAssociatedVoucher(19, 1, 1_000_000_000, null)] }),
        ["permits[0].id"] = (ArcaValidationCodes.InvalidValue, v => v with { Permits = [new WsfexPermit(" ", 203)] }),
        ["permits[0].destination"] = (ArcaValidationCodes.InvalidValue, v => v with { Permits = [new WsfexPermit("P1", 0)] }),
    };

    private static WsfexItem Item(Func<WsfexItem, WsfexItem> change) =>
        change(new WsfexItem { Description = "x", Unit = 7, Amount = 1 });

    [Theory]
    [InlineData("voucherType")]
    [InlineData("exportType")]
    [InlineData("language")]
    [InlineData("salesPoint")]
    [InlineData("destination")]
    [InlineData("receiverCountryTaxId")]
    [InlineData("receiverName")]
    [InlineData("currencyId")]
    [InlineData("exchangeRate")]
    [InlineData("totalAmount")]
    [InlineData("items")]
    [InlineData("items[0].quantity")]
    [InlineData("items[0].unitPrice")]
    [InlineData("items[0].discount")]
    [InlineData("items[0].amount")]
    [InlineData("items[0].unit")]
    [InlineData("items[0].description")]
    [InlineData("activities[0].id")]
    [InlineData("associatedVouchers[0].issuerTaxId")]
    [InlineData("associatedVouchers[0].number")]
    [InlineData("permits[0].id")]
    [InlineData("permits[0].destination")]
    public async Task RejectsAMalformedField_BeforeAnyIo(string field)
    {
        var (code, change) = _malformed[field];
        var harness = AuthorizedHarness();

        var act = () => harness.Client.AuthorizeAsync(change(WsfexVouchers.GoodsInvoice()), 41, 7, cancellationToken: Ct);

        var error = (await act.Should().ThrowAsync<ArcaValidationException>()).Which;
        (error.Field, error.Code).Should().Be((field, code));
        harness.WsfexRequests.Should().BeEmpty();
        harness.LoginCount.Should().Be(0);
    }

    [Theory]
    [InlineData(-1, 7, "requestId")]
    [InlineData(1_000_000_000_000_000, 7, "requestId")]
    [InlineData(41, 0, "number")]
    [InlineData(41, 100_000_000, "number")]
    public async Task RejectsAMalformedIdOrNumber_BeforeAnyIo(long id, long number, string field)
    {
        var harness = AuthorizedHarness();

        var act = () => harness.Client.AuthorizeAsync(WsfexVouchers.GoodsInvoice(), id, number, cancellationToken: Ct);

        (await act.Should().ThrowAsync<ArcaValidationException>()).Which.Field.Should().Be(field);
        harness.WsfexRequests.Should().BeEmpty();
    }

    [Fact]
    public async Task ReportsAMissingRequiredField_AsMissing()
    {
        var harness = AuthorizedHarness();

        var act = () => harness.Client.AuthorizeAsync(WsfexVouchers.GoodsInvoice() with { ReceiverAddress = null! }, 41, 7, cancellationToken: Ct);

        var error = (await act.Should().ThrowAsync<ArcaValidationException>()).Which;
        (error.Code, error.Field).Should().Be((ArcaValidationCodes.MissingField, "receiverAddress"));
    }

    [Fact]
    public async Task GoodsInvoiceWithPermits_Snapshot()
    {
        var harness = AuthorizedHarness();
        await harness.Client.AuthorizeAsync(
            WsfexVouchers.GoodsInvoice() with { PermitExists = true, Permits = [new WsfexPermit("09052EC01006154G", 203)], Activities = [new WsfexActivity("011211")] },
            41,
            7,
            cancellationToken: Ct);
        await Check(harness, "GoodsInvoice");
    }

    [Fact]
    public async Task ServicesInvoice_Snapshot()
    {
        var harness = AuthorizedHarness();
        await harness.Client.AuthorizeAsync(WsfexVouchers.ServicesInvoice() with { PaymentDate = new DateOnly(2026, 10, 15) }, 42, 1, cancellationToken: Ct);
        await Check(harness, "ServicesInvoice");
    }

    [Fact]
    public async Task CreditNoteWithAssociatedVoucher_Snapshot()
    {
        var harness = AuthorizedHarness();
        await harness.Client.AuthorizeAsync(WsfexVouchers.CreditNote(), 43, 2, cancellationToken: Ct);
        await Check(harness, "CreditNote");
    }

    [Fact]
    public async Task FullDebitNote_Snapshot()
    {
        var harness = AuthorizedHarness();
        await harness.Client.AuthorizeAsync(WsfexVouchers.FullDebitNote(), 44, 3, cancellationToken: Ct);
        await Check(harness, "FullDebitNote");
    }
}
