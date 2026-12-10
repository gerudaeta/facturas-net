using System.Xml.Linq;
using AwesomeAssertions;
using Facturas.Net.Tests.Support;

namespace Facturas.Net.Tests.Wsfex;

/// <summary>Lecturas de WSFEX: último id y número, catálogos, cotización y permisos.</summary>
public class WsfexReadTests
{
    private const string Nil = "xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\" xsi:nil=\"true\"";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task LastVoucherNumber_SendsPointAndTypeInsideAuth()
    {
        var harness = new WsfexHarness().EnqueueOk("FEXGetLast_CMP", "<FEXResult_LastCMP><Cbte_nro>6</Cbte_nro><Cbte_fecha>20261001</Cbte_fecha></FEXResult_LastCMP>");

        var number = await harness.Client.GetLastVoucherNumberAsync(3, 19, cancellationToken: Ct);

        number.Should().Be(6);
        harness.Operation().Elements().Select(e => e.Name.LocalName).Should().Equal("Auth");
        harness.Operation().Element(Qualified("Auth"))!.Elements().Select(e => e.Name.LocalName).Should().Equal("Token", "Sign", "Cuit", "Pto_venta", "Cbte_Tipo");
        Auth(harness, "Pto_venta").Should().Be("3");
        Auth(harness, "Cbte_Tipo").Should().Be("19");
        var request = harness.WsfexRequests[0];
        request.Uri!.ToString().Should().Be("https://wswhomo.afip.gov.ar/wsfexv1/service.asmx");
        request.Headers["SOAPAction"].Should().Be("\"http://ar.gov.afip.dif.fexv1/FEXGetLast_CMP\"");
        request.ContentHeaders["Content-Type"].Should().Be("text/xml; charset=\"utf-8\"");
    }

    [Fact]
    public async Task LastVoucherNumber_ValidationError_IsAServiceError()
    {
        var harness = new WsfexHarness().EnqueueResult("FEXGetLast_CMP", "<FEXResult_LastCMP><Cbte_nro>0</Cbte_nro></FEXResult_LastCMP><FEXErr><ErrCode>1607</ErrCode><ErrMsg>Campo Pto_venta no es valido</ErrMsg></FEXErr>");

        var error = (await ((Func<Task>)(() => harness.Client.GetLastVoucherNumberAsync(9, 19, cancellationToken: Ct))).Should().ThrowAsync<ArcaServiceException>()).Which;

        error.Service.Should().Be(ArcaService.Wsfex);
        error.ServiceCode.Should().Be("1607");
        error.Operation.Should().Be("FEXGetLast_CMP");
    }

    [Fact]
    public async Task LastRequestId_ReadsTheId_AndSendsOnlyAuth()
    {
        var harness = new WsfexHarness().EnqueueOk("FEXGetLast_ID", "<FEXResultGet><Id>40</Id></FEXResultGet>");

        (await harness.Client.GetLastRequestIdAsync(cancellationToken: Ct)).Should().Be(40);

        harness.Operation().Elements().Select(e => e.Name.LocalName).Should().Equal("Auth");
        harness.Operation().Element(Qualified("Auth"))!.Elements().Select(e => e.Name.LocalName).Should().Equal("Token", "Sign", "Cuit");
        Auth(harness, "Cuit").Should().Be("20123456786");
    }

    [Fact]
    public async Task LastRequestId_UsesTheRepresentedTaxId()
    {
        var harness = new WsfexHarness().EnqueueOk("FEXGetLast_ID", "<FEXResultGet><Id>40</Id></FEXResultGet>");

        await harness.Client.GetLastRequestIdAsync(20304050607, cancellationToken: Ct);

        Auth(harness, "Cuit").Should().Be("20304050607");
    }

    [Theory]
    [InlineData("<FEXResultGet><Id>abc</Id></FEXResultGet>")]
    [InlineData("<FEXResultGet><Id>1000000000000000</Id></FEXResultGet>")]
    [InlineData("")]
    public async Task LastRequestId_InvalidId_IsAnInvalidResponse(string result)
    {
        var harness = new WsfexHarness().EnqueueOk("FEXGetLast_ID", result);

        await ((Func<Task>)(() => harness.Client.GetLastRequestIdAsync(cancellationToken: Ct))).Should().ThrowAsync<ArcaInvalidSoapResponseException>();
    }

    [Fact]
    public async Task Read_RetriesOnceWithAFreshTicket_AfterErrCode1000()
    {
        var harness = new WsfexHarness()
            .EnqueueError("FEXGetLast_ID", "1000", "Usuario no autorizado a realizar esta operación")
            .EnqueueOk("FEXGetLast_ID", "<FEXResultGet><Id>40</Id></FEXResultGet>");

        (await harness.Client.GetLastRequestIdAsync(cancellationToken: Ct)).Should().Be(40);

        harness.LoginCount.Should().Be(2);
        harness.WsfexRequests.Should().HaveCount(2);
    }

    [Fact]
    public async Task Read_WithErrCode1000Twice_ThrowsAnAuthenticationError()
    {
        var harness = new WsfexHarness()
            .EnqueueError("FEXGetLast_ID", "1000", "Token")
            .EnqueueError("FEXGetLast_ID", "1000", "Token");

        var error = (await ((Func<Task>)(() => harness.Client.GetLastRequestIdAsync(cancellationToken: Ct))).Should().ThrowAsync<ArcaAuthenticationException>()).Which;

        error.Reason.Should().Be(ArcaAuthenticationReason.InvalidToken);
        error.Service.Should().Be(ArcaService.Wsfex);
        harness.WsfexRequests.Should().HaveCount(2);
    }

    [Fact]
    public async Task SalesPoints_MapsAListWithNilRowsAndDates()
    {
        var harness = new WsfexHarness().EnqueueOk(
            "FEXGetPARAM_PtoVenta",
            $"<FEXResultGet><ClsFEXResponse_PtoVenta><Pve_Nro>3</Pve_Nro><Pve_Bloqueado>N</Pve_Bloqueado><Pve_FchBaja></Pve_FchBaja></ClsFEXResponse_PtoVenta>"
            + "<ClsFEXResponse_PtoVenta><Pve_Nro>4</Pve_Nro><Pve_Bloqueado>S</Pve_Bloqueado><Pve_FchBaja>20250630</Pve_FchBaja></ClsFEXResponse_PtoVenta>"
            + "<ClsFEXResponse_PtoVenta><Pve_Nro>5</Pve_Nro><Pve_Bloqueado>N</Pve_Bloqueado><Pve_FchBaja>NULL</Pve_FchBaja></ClsFEXResponse_PtoVenta>"
            + $"<ClsFEXResponse_PtoVenta {Nil}/></FEXResultGet>");

        var points = await harness.Client.GetSalesPointsAsync(cancellationToken: Ct);

        points.Should().Equal(
            new WsfexSalesPoint(3, false, null),
            new WsfexSalesPoint(4, true, new DateOnly(2025, 6, 30)),
            new WsfexSalesPoint(5, false, null));
    }

    [Fact]
    public async Task SalesPoints_MapsASingleRowWithANilDeactivationDate()
    {
        var harness = new WsfexHarness().EnqueueOk(
            "FEXGetPARAM_PtoVenta",
            $"<FEXResultGet><ClsFEXResponse_PtoVenta><Pve_Nro>7</Pve_Nro><Pve_Bloqueado>N</Pve_Bloqueado><Pve_FchBaja {Nil}/></ClsFEXResponse_PtoVenta></FEXResultGet>");

        (await harness.Client.GetSalesPointsAsync(cancellationToken: Ct)).Should().Equal(new WsfexSalesPoint(7, false, null));
    }

    [Fact]
    public async Task SalesPoints_InvalidNumber_IsAnInvalidResponse()
    {
        var harness = new WsfexHarness().EnqueueOk(
            "FEXGetPARAM_PtoVenta",
            "<FEXResultGet><ClsFEXResponse_PtoVenta><Pve_Nro>0</Pve_Nro><Pve_Bloqueado>N</Pve_Bloqueado></ClsFEXResponse_PtoVenta></FEXResultGet>");

        await ((Func<Task>)(() => harness.Client.GetSalesPointsAsync(cancellationToken: Ct))).Should().ThrowAsync<ArcaInvalidSoapResponseException>();
    }

    [Fact]
    public async Task Catalog_EmptyResultGet_IsAnEmptyList()
    {
        var harness = new WsfexHarness().EnqueueOk("FEXGetPARAM_PtoVenta", "<FEXResultGet></FEXResultGet>");

        (await harness.Client.GetSalesPointsAsync(cancellationToken: Ct)).Should().BeEmpty();
    }

    [Fact]
    public async Task Catalogs_MapStringIdsPaddedActivitiesAndTaxIds()
    {
        var harness = new WsfexHarness()
            .EnqueueOk("FEXGetPARAM_DST_pais", "<FEXResultGet><ClsFEXResponse_DST_pais><DST_Codigo>203</DST_Codigo><DST_Ds>BRASIL</DST_Ds></ClsFEXResponse_DST_pais></FEXResultGet>")
            .EnqueueOk("FEXGetPARAM_DST_CUIT", "<FEXResultGet><ClsFEXResponse_DST_cuit><DST_CUIT>50000000016</DST_CUIT><DST_Ds>BRASIL - Persona Juridica</DST_Ds></ClsFEXResponse_DST_cuit></FEXResultGet>")
            .EnqueueOk(
                "FEXGetPARAM_UMed",
                "<FEXResultGet><ClsFEXResponse_UMed><Umed_Id>7</Umed_Id><Umed_Ds>unidades</Umed_Ds><Umed_vig_desde>20100101</Umed_vig_desde></ClsFEXResponse_UMed>"
                + "<ClsFEXResponse_UMed><Umed_Id>99</Umed_Id><Umed_Ds>bonificacion</Umed_Ds></ClsFEXResponse_UMed></FEXResultGet>")
            .EnqueueResult(
                "FEXGetPARAM_Actividades",
                "<FEXResultGet><ClsFEXResponse_ActividadTipo><Id>11211</Id><Orden>1</Orden><Desc>Cultivo de trigo</Desc></ClsFEXResponse_ActividadTipo>"
                + "<ClsFEXResponse_ActividadTipo><Id>620100</Id><Orden>2</Orden><Desc>Servicios de consultores</Desc></ClsFEXResponse_ActividadTipo></FEXResultGet>"
                + "<FEXErr><ErrCode>0</ErrCode><Errmsg>OK</Errmsg></FEXErr>");

        (await harness.Client.GetCountriesAsync(cancellationToken: Ct)).Should().Equal(new WsfexCatalogEntry("203", "BRASIL"));
        (await harness.Client.GetCountryTaxIdsAsync(cancellationToken: Ct)).Should().Equal(new WsfexCountryTaxId("50000000016", "BRASIL - Persona Juridica"));
        (await harness.Client.GetUnitsAsync(cancellationToken: Ct)).Should().Equal(new WsfexCatalogEntry("7", "unidades"), new WsfexCatalogEntry("99", "bonificacion"));
        (await harness.Client.GetActivitiesAsync(cancellationToken: Ct)).Should().Equal(
            new WsfexCatalogEntry("011211", "Cultivo de trigo"),
            new WsfexCatalogEntry("620100", "Servicios de consultores"));
        Enumerable.Range(0, 4).Select(i => harness.Operation(i).Name.LocalName).Should().Equal(
            "FEXGetPARAM_DST_pais",
            "FEXGetPARAM_DST_CUIT",
            "FEXGetPARAM_UMed",
            "FEXGetPARAM_Actividades");
    }

    [Fact]
    public async Task Catalogs_SkipRowsWithoutAnId_AndZeroActivities()
    {
        var harness = new WsfexHarness()
            .EnqueueOk("FEXGetPARAM_MON", "<FEXResultGet><ClsFEXResponse_Mon><Mon_Ds>sin id</Mon_Ds></ClsFEXResponse_Mon><ClsFEXResponse_Mon><Mon_Id>DOL</Mon_Id></ClsFEXResponse_Mon></FEXResultGet>")
            .EnqueueOk("FEXGetPARAM_Actividades", "<FEXResultGet><ClsFEXResponse_ActividadTipo><Id>0</Id><Desc>cero</Desc></ClsFEXResponse_ActividadTipo></FEXResultGet>");

        (await harness.Client.GetCurrenciesAsync(cancellationToken: Ct)).Should().Equal(new WsfexCatalogEntry("DOL", string.Empty));
        (await harness.Client.GetActivitiesAsync(cancellationToken: Ct)).Should().BeEmpty();
    }

    public static TheoryData<string, string, string, string, string> OtherCatalogs => new()
    {
        { "FEXGetPARAM_Incoterms", "ClsFEXResponse_Inc", "Inc_Id", "Inc_Ds", nameof(WsfexClient.GetIncotermsAsync) },
        { "FEXGetPARAM_Idiomas", "ClsFEXResponse_Idi", "Idi_Id", "Idi_Ds", nameof(WsfexClient.GetLanguagesAsync) },
        { "FEXGetPARAM_Cbte_Tipo", "ClsFEXResponse_Cbte_Tipo", "Cbte_Id", "Cbte_Ds", nameof(WsfexClient.GetVoucherTypesAsync) },
        { "FEXGetPARAM_Tipo_Expo", "ClsFEXResponse_Tex", "Tex_Id", "Tex_Ds", nameof(WsfexClient.GetExportTypesAsync) },
        { "FEXGetPARAM_MON", "ClsFEXResponse_Mon", "Mon_Id", "Mon_Ds", nameof(WsfexClient.GetCurrenciesAsync) },
    };

    [Theory]
    [MemberData(nameof(OtherCatalogs))]
    public async Task Catalogs_UseTheirOwnOperationRowAndFieldNames(string operation, string row, string idField, string descriptionField, string method)
    {
        var harness = new WsfexHarness().EnqueueOk(operation, $"<FEXResultGet><{row}><{idField}>X1</{idField}><{descriptionField}>Descripcion</{descriptionField}></{row}></FEXResultGet>");
        var call = typeof(WsfexClient).GetMethod(method)!;

        var task = (Task<IReadOnlyList<WsfexCatalogEntry>>)call.Invoke(harness.Client, [null, false, Ct])!;

        (await task).Should().Equal(new WsfexCatalogEntry("X1", "Descripcion"));
        harness.Operation().Name.LocalName.Should().Be(operation);
    }

    [Fact]
    public async Task Catalog_ReadsTheErrmsgSpellingOfAnError()
    {
        var harness = new WsfexHarness().EnqueueError("FEXGetPARAM_Actividades", "1660", "Error de catalogo", "Errmsg");

        var error = (await ((Func<Task>)(() => harness.Client.GetActivitiesAsync(cancellationToken: Ct))).Should().ThrowAsync<ArcaServiceException>()).Which;

        error.Message.Should().Be("(1660) Error de catalogo");
        error.ServiceCode.Should().Be("1660");
        error.Issues.Should().Equal(new ArcaFiscalIssue(1660, "Error de catalogo"));
    }

    [Fact]
    public async Task ExchangeRate_ReadsExactDecimals_WithAndWithoutADate()
    {
        var harness = new WsfexHarness()
            .EnqueueOk("FEXGetPARAM_Ctz", "<FEXResultGet><Mon_ctz>1450.123456</Mon_ctz><Mon_fecha>20260930</Mon_fecha></FEXResultGet>")
            .EnqueueOk("FEXGetPARAM_Ctz", "<FEXResultGet><Mon_ctz>12345.500000</Mon_ctz><Mon_fecha>20261001</Mon_fecha></FEXResultGet>");

        (await harness.Client.GetExchangeRateAsync("DOL", new DateOnly(2026, 9, 30), cancellationToken: Ct)).Should().Be(new WsfexExchangeRate("DOL", 1450.123456m, new DateOnly(2026, 9, 30)));
        (await harness.Client.GetExchangeRateAsync("060", cancellationToken: Ct)).Should().Be(new WsfexExchangeRate("060", 12345.5m, new DateOnly(2026, 10, 1)));

        harness.Operation(0).Elements().Select(e => e.Name.LocalName).Should().Equal("Auth", "Mon_id", "FchCotiz");
        harness.Operation(0).Element(Qualified("Mon_id"))!.Value.Should().Be("DOL");
        harness.Operation(0).Element(Qualified("FchCotiz"))!.Value.Should().Be("2026-09-30");
        harness.Operation(1).Elements().Select(e => e.Name.LocalName).Should().Equal("Auth", "Mon_id");
    }

    [Theory]
    [InlineData("<FEXResultGet><Mon_ctz>abc</Mon_ctz><Mon_fecha>20260930</Mon_fecha></FEXResultGet>")]
    [InlineData("<FEXResultGet><Mon_ctz>1450.5</Mon_ctz><Mon_fecha>2026-09-30</Mon_fecha></FEXResultGet>")]
    [InlineData("")]
    public async Task ExchangeRate_InvalidAnswer_IsAnInvalidResponse(string result)
    {
        var harness = new WsfexHarness().EnqueueOk("FEXGetPARAM_Ctz", result);

        await ((Func<Task>)(() => harness.Client.GetExchangeRateAsync("DOL", cancellationToken: Ct))).Should().ThrowAsync<ArcaInvalidSoapResponseException>();
    }

    [Fact]
    public async Task ExchangeRate_BlankCurrency_ThrowsBeforeAnyIo()
    {
        var harness = new WsfexHarness();

        await ((Func<Task>)(() => harness.Client.GetExchangeRateAsync(" ", cancellationToken: Ct))).Should().ThrowAsync<ArgumentException>();

        harness.LoginCount.Should().Be(0);
    }

    [Fact]
    public async Task CheckPermit_ReadsOkAndNo_AndSendsTheirFields()
    {
        var harness = new WsfexHarness()
            .EnqueueOk("FEXCheck_Permiso", "<FEXResultGet><Status>OK</Status></FEXResultGet>")
            .EnqueueOk("FEXCheck_Permiso", "<FEXResultGet><Status>NO</Status></FEXResultGet>");

        (await harness.Client.CheckPermitAsync("09052EC01006154G", 203, cancellationToken: Ct)).Should().BeTrue();
        (await harness.Client.CheckPermitAsync("09052EC01006154G", 202, cancellationToken: Ct)).Should().BeFalse();

        harness.Operation(0).Elements().Select(e => e.Name.LocalName).Should().Equal("Auth", "ID_Permiso", "Dst_merc");
        harness.Operation(0).Element(Qualified("ID_Permiso"))!.Value.Should().Be("09052EC01006154G");
        harness.Operation(0).Element(Qualified("Dst_merc"))!.Value.Should().Be("203");
    }

    [Fact]
    public async Task CheckPermit_UnknownStatus_IsAnInvalidResponse()
    {
        var harness = new WsfexHarness().EnqueueOk("FEXCheck_Permiso", "<FEXResultGet><Status>TAL VEZ</Status></FEXResultGet>");

        await ((Func<Task>)(() => harness.Client.CheckPermitAsync("P", 203, cancellationToken: Ct))).Should().ThrowAsync<ArcaInvalidSoapResponseException>();
    }

    // --- lookupVoucher ---

    [Fact]
    public async Task Lookup_KeepsN126QuantitiesAndDiscountsExact()
    {
        var harness = new WsfexHarness().EnqueueOk(
            "FEXGetCMP",
            "<FEXResultGet><Id>41</Id><Cbte_tipo>19</Cbte_tipo><Punto_vta>3</Punto_vta><Cbte_nro>7</Cbte_nro><Dst_cmp>203</Dst_cmp><Cliente>Joao Da Silva</Cliente>"
            + "<Domicilio_cliente>Rua 76</Domicilio_cliente><Moneda_Id>DOL</Moneda_Id><Imp_total>1234567890.12</Imp_total>"
            + "<Items><Item><Pro_ds>Horas</Pro_ds><Pro_qty>123456789012.123456</Pro_qty><Pro_umed>7</Pro_umed><Pro_precio_uni>0.010000</Pro_precio_uni>"
            + "<Pro_bonificacion>999999999999.999999</Pro_bonificacion><Pro_total_item>1234567890.12</Pro_total_item></Item></Items><Resultado>A</Resultado></FEXResultGet>");

        var voucher = await harness.Client.LookupVoucherAsync(3, 19, 7, cancellationToken: Ct);

        voucher!.TotalAmount.Should().Be(123_456_789_012);
        voucher.Items.Single().Quantity.Should().Be(123456789012.123456m);
        voucher.Items.Single().Discount.Should().Be(999999999999.999999m);
        voucher.Items.Single().UnitPrice.Should().Be(0.01m);
        voucher.Items.Single().Amount.Should().Be(123_456_789_012);
    }

    [Fact]
    public async Task Lookup_UsesLowercaseCbteTipo_AndMapsTheWholeVoucher()
    {
        var harness = new WsfexHarness().EnqueueOk(
            "FEXGetCMP",
            "<FEXResultGet><Id>41</Id><Fecha_cbte>20261001</Fecha_cbte><Cbte_tipo>19</Cbte_tipo><Punto_vta>3</Punto_vta><Cbte_nro>7</Cbte_nro><Tipo_expo>1</Tipo_expo>"
            + "<Permiso_existente>S</Permiso_existente><Permisos><Permiso><Id_permiso>09052EC01006154G</Id_permiso><Dst_merc>203</Dst_merc></Permiso></Permisos>"
            + "<Dst_cmp>203</Dst_cmp><Cliente>Joao Da Silva</Cliente><Cuit_pais_cliente>50000000016</Cuit_pais_cliente><Domicilio_cliente>Rua 76 km 34.5 Alagoas</Domicilio_cliente>"
            + "<Id_impositivo>PJ54482221-l</Id_impositivo><Moneda_Id>DOL</Moneda_Id><Moneda_ctz>1450.123456</Moneda_ctz><CanMisMonExt>N</CanMisMonExt>"
            + "<Obs_comerciales>Sin observaciones</Obs_comerciales><Imp_total>500.00</Imp_total><Obs>Nota</Obs>"
            + "<Cmps_asoc><Cmp_asoc><Cbte_tipo>88</Cbte_tipo><Cbte_punto_vta>1</Cbte_punto_vta><Cbte_nro>15</Cbte_nro><Cbte_cuit>0</Cbte_cuit></Cmp_asoc></Cmps_asoc>"
            + "<Forma_pago>Contado</Forma_pago><Incoterms>FOB</Incoterms><Incoterms_Ds>Puerto</Incoterms_Ds><Idioma_cbte>1</Idioma_cbte>"
            + "<Items><Item><Pro_codigo>PRO1</Pro_codigo><Pro_ds>Producto</Pro_ds><Pro_qty>2.000000</Pro_qty><Pro_umed>7</Pro_umed><Pro_precio_uni>250.500000</Pro_precio_uni>"
            + "<Pro_bonificacion>1.000000</Pro_bonificacion><Pro_total_item>500.00</Pro_total_item></Item>"
            + "<Item><Pro_ds>Descuento</Pro_ds><Pro_qty>0</Pro_qty><Pro_umed>99</Pro_umed><Pro_precio_uni>0</Pro_precio_uni><Pro_bonificacion>0</Pro_bonificacion><Pro_total_item>-0.50</Pro_total_item></Item></Items>"
            + "<Fecha_cbte_cae>20261001</Fecha_cbte_cae><Fch_venc_Cae>20261011</Fch_venc_Cae><Cae>75123456789012</Cae><Resultado>A</Resultado><Motivos_Obs>14</Motivos_Obs>"
            + "<Fecha_pago>20261015</Fecha_pago><Actividades><Actividad><Id>11211</Id></Actividad></Actividades></FEXResultGet>");

        var voucher = await harness.Client.LookupVoucherAsync(3, 19, 7, cancellationToken: Ct);

        harness.Operation().Elements().Select(e => e.Name.LocalName).Should().Equal("Auth", "Cmp");
        harness.Operation().Element(Qualified("Cmp"))!.Elements().Select(e => (e.Name.LocalName, e.Value)).Should().Equal(("Cbte_tipo", "19"), ("Punto_vta", "3"), ("Cbte_nro", "7"));
        voucher.Should().BeEquivalentTo(
            new WsfexVoucherInfo
            {
                Id = 41,
                VoucherType = 19,
                SalesPoint = 3,
                Number = 7,
                VoucherDate = new DateOnly(2026, 10, 1),
                ExportType = 1,
                PermitExists = true,
                Permits = [new WsfexPermit("09052EC01006154G", 203)],
                Destination = 203,
                ReceiverName = "Joao Da Silva",
                ReceiverCountryTaxId = "50000000016",
                ReceiverAddress = "Rua 76 km 34.5 Alagoas",
                ReceiverTaxId = "PJ54482221-l",
                CurrencyId = "DOL",
                ExchangeRate = 1450.123456m,
                SameCurrencyForeignCancellation = false,
                CommercialObservations = "Sin observaciones",
                TotalAmount = 50_000,
                Observations = "Nota",
                AssociatedVouchers = [new WsfexAssociatedVoucher(88, 1, 15, null)],
                PaymentTerms = "Contado",
                Incoterms = "FOB",
                IncotermsDetail = "Puerto",
                Language = 1,
                Items =
                [
                    new WsfexItem { Code = "PRO1", Description = "Producto", Quantity = 2m, Unit = 7, UnitPrice = 250.5m, Discount = 1m, Amount = 50_000 },
                    new WsfexItem { Description = "Descuento", Quantity = 0m, Unit = 99, UnitPrice = 0m, Discount = 0m, Amount = -50 },
                ],
                PaymentDate = new DateOnly(2026, 10, 15),
                Activities = [new WsfexActivity("011211")],
                Result = "A",
                Cae = "75123456789012",
                CaeExpiry = new DateOnly(2026, 10, 11),
                AuthorizedAt = new DateOnly(2026, 10, 1),
                ObservationReasons =
                [
                    new ArcaFiscalIssue(14, "14") { Source = ArcaIssueSource.Observation, Category = ArcaIssueCategory.Observation, ResultLevel = ArcaFiscalResultLevel.Header },
                ],
            },
            options => options.WithStrictOrdering());
    }

    [Theory]
    [InlineData("0")]
    [InlineData("")]
    public async Task Lookup_IncotermsDetailOfZeroOrEmpty_IsAbsent(string detail)
    {
        var harness = new WsfexHarness().EnqueueOk(
            "FEXGetCMP",
            "<FEXResultGet><Id>41</Id><Cbte_tipo>19</Cbte_tipo><Punto_vta>3</Punto_vta><Cbte_nro>7</Cbte_nro><Dst_cmp>203</Dst_cmp><Cliente>Joao Da Silva</Cliente>"
            + $"<Domicilio_cliente>Rua 76 km 34.5 Alagoas</Domicilio_cliente><Moneda_Id>DOL</Moneda_Id><Imp_total>500.00</Imp_total><Incoterms>FOB</Incoterms><Incoterms_Ds>{detail}</Incoterms_Ds>"
            + "<Items><Item><Pro_ds>Producto</Pro_ds><Pro_umed>7</Pro_umed><Pro_total_item>500.00</Pro_total_item></Item></Items><Resultado>A</Resultado></FEXResultGet>");

        var voucher = await harness.Client.LookupVoucherAsync(3, 19, 7, cancellationToken: Ct);

        voucher!.Incoterms.Should().Be("FOB");
        voucher.IncotermsDetail.Should().BeNull();
    }

    [Fact]
    public async Task Lookup_UncodedReasonText_IsOneObservation_AndAMissingTotalIsInvalid()
    {
        const string Voucher = "<Id>41</Id><Cbte_tipo>19</Cbte_tipo><Punto_vta>3</Punto_vta><Cbte_nro>7</Cbte_nro><Dst_cmp>203</Dst_cmp><Cliente>A</Cliente><Domicilio_cliente>B</Domicilio_cliente><Moneda_Id>DOL</Moneda_Id>";
        const string Items = "<Items><Item><Pro_ds>P</Pro_ds><Pro_umed>7</Pro_umed><Pro_total_item>5.00</Pro_total_item></Item></Items>";
        var harness = new WsfexHarness()
            .EnqueueOk("FEXGetCMP", $"<FEXResultGet>{Voucher}<Imp_total>5.00</Imp_total>{Items}<Motivos_Obs>Texto libre</Motivos_Obs></FEXResultGet>")
            .EnqueueOk("FEXGetCMP", $"<FEXResultGet>{Voucher}{Items}</FEXResultGet>")
            .EnqueueOk("FEXGetCMP", $"<FEXResultGet>{Voucher}<Imp_total>5.005</Imp_total>{Items}</FEXResultGet>");

        var voucher = await harness.Client.LookupVoucherAsync(3, 19, 7, cancellationToken: Ct);
        voucher!.ObservationReasons.Should().Equal(
            new ArcaFiscalIssue(0, "Texto libre") { Source = ArcaIssueSource.Observation, Category = ArcaIssueCategory.Observation, ResultLevel = ArcaFiscalResultLevel.Header });

        await ((Func<Task>)(() => harness.Client.LookupVoucherAsync(3, 19, 7, cancellationToken: Ct))).Should().ThrowAsync<ArcaInvalidSoapResponseException>();
        await ((Func<Task>)(() => harness.Client.LookupVoucherAsync(3, 19, 7, cancellationToken: Ct))).Should().ThrowAsync<ArcaInvalidSoapResponseException>();
    }

    [Fact]
    public async Task Lookup_OnlyErrCode1020_MeansTheVoucherIsAbsent()
    {
        var harness = new WsfexHarness()
            .EnqueueError("FEXGetCMP", "1020", "Comprobante inexistente")
            .EnqueueError("FEXGetCMP", "500", "Error interno de aplicacion");

        (await harness.Client.LookupVoucherAsync(3, 19, 8, cancellationToken: Ct)).Should().BeNull();

        var error = (await ((Func<Task>)(() => harness.Client.LookupVoucherAsync(3, 19, 8, cancellationToken: Ct))).Should().ThrowAsync<ArcaServiceException>()).Which;
        error.ServiceCode.Should().Be("500");
    }

    [Fact]
    public async Task Lookup_WithoutAResultAndWithoutErrors_IsAServiceError()
    {
        var harness = new WsfexHarness().EnqueueOk("FEXGetCMP", string.Empty);

        await ((Func<Task>)(() => harness.Client.LookupVoucherAsync(3, 19, 8, cancellationToken: Ct))).Should().ThrowAsync<ArcaServiceException>();
    }

    [Fact]
    public async Task Lookup_RecoversFromErrCode1001WithOneForcedRefresh()
    {
        var harness = new WsfexHarness()
            .EnqueueError("FEXGetCMP", "1001", "Cuit solicitante no se encuentra entre sus representados")
            .EnqueueError("FEXGetCMP", "1020", "Comprobante inexistente");

        (await harness.Client.LookupVoucherAsync(3, 19, 8, cancellationToken: Ct)).Should().BeNull();

        harness.LoginCount.Should().Be(2);
    }

    private static XName Qualified(string name) => XName.Get(name, WsfexHarness.Namespace);

    private static string Auth(WsfexHarness harness, string name) => harness.Operation().Element(Qualified("Auth"))!.Element(Qualified(name))!.Value;
}
