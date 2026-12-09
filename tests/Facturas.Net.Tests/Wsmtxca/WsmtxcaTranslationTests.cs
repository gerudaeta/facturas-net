using System.Globalization;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using AwesomeAssertions;
using Facturas.Net.Internal;
using Facturas.Net.Tests.Support;

namespace Facturas.Net.Tests.Wsmtxca;

/// <summary>Traducción de la derivación WSFE y las líneas a <c>comprobanteCAERequest</c>, con los fixtures <c>comprobante-*</c> y <c>class-c-refused</c>.</summary>
public class WsmtxcaTranslationTests
{
    private static readonly DateOnly _today = new(2026, 9, 6);

    private static LineItem Detail(LineItem item, string unitPrice = "100", int units = 1) => item with
    {
        Description = "Product",
        Quantity = 1m,
        Unit = 7,
        UnitPrice = decimal.Parse(unitPrice, CultureInfo.InvariantCulture),
        MatrixCode = WsmtxcaGenericCodes.MiscellaneousSales,
        MatrixUnits = units,
    };

    private static IssueRequest FacturaA() => new()
    {
        Issuer = IssuerCondition.RegisteredTaxpayer,
        SalesPoint = 1,
        Date = new DateOnly(2026, 9, 6),
        To = Receiver.Registered(RegisteredCondition.RegisteredTaxpayer, 20123456789),
        Items = [Detail(LineItem.NetWithVat(10_000, VatRate.TwentyOne))],
    };

    private static XElement Serialize(IssueRequest request, long? number = null)
    {
        var derived = WsfeDerivation.Derive(request, _today);
        var prepared = WsmtxcaTranslation.Prepare(derived, request.Items);
        return WsmtxcaRequestBuilder.Voucher(WsmtxcaTranslation.ToRequest(prepared.Header, prepared.Lines, number));
    }

    // Árbol JSON de lo escrito: los hijos repetidos son un arreglo y las hojas numéricas, números.
    private static JsonNode? Tree(XElement element)
    {
        if (!element.HasElements)
        {
            return element.Name.LocalName is not ("c1" or "c2") && decimal.TryParse(element.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var number) ? JsonValue.Create(number) : JsonValue.Create(element.Value);
        }

        var node = new JsonObject();
        foreach (var group in element.Elements().GroupBy(e => e.Name.LocalName))
        {
            var children = group.Select(Tree).ToList();
            node[group.Key] = children.Count == 1 && !group.Key.Equals("item") && !group.Key.StartsWith("otro") && !group.Key.Equals("subtotalIVA")
                && !group.Key.Equals("datoAdicional")
                ? children[0]
                : new JsonArray(children.ToArray());
        }

        return node;
    }

    // El esperado es un subconjunto del real; "absent", "itemCount", "everyItem" y "sinPropiedad" son las convenciones del fixture.
    private static void AssertSubset(JsonNode? expected, JsonNode? actual, string path)
    {
        switch (expected)
        {
            case JsonObject o:
                var obj = actual as JsonObject;
                obj.Should().NotBeNull($"{path} must be an object");
                foreach (var (key, value) in o)
                {
                    switch (key)
                    {
                        case "absent":
                            foreach (var name in value!.AsArray())
                            {
                                obj!.ContainsKey(name!.GetValue<string>()).Should().BeFalse($"{path}.{name} must be absent");
                            }

                            break;
                        case "itemCount":
                            obj!["item"]!.AsArray().Count.Should().Be(value!.GetValue<int>());
                            break;
                        case "everyItem":
                            foreach (var item in obj!["item"]!.AsArray())
                            {
                                AssertSubset(value, item, $"{path}.item[*]");
                            }

                            break;
                        case "sinPropiedad":
                            obj!.ContainsKey(value!.GetValue<string>()).Should().BeFalse($"{path} must not have {value}");
                            break;
                        default:
                            obj!.ContainsKey(key).Should().BeTrue($"{path}.{key} must exist");
                            AssertSubset(value, obj[key], $"{path}.{key}");
                            break;
                    }
                }

                break;
            case JsonArray a:
                var list = actual as JsonArray;
                list.Should().NotBeNull($"{path} must be an array");
                for (var i = 0; i < a.Count; i++)
                {
                    AssertSubset(a[i], list![i], $"{path}[{i}]");
                }

                break;
            default:
                var e = expected!.AsValue();
                if (e.TryGetValue<decimal>(out var number))
                {
                    actual!.GetValue<decimal>().Should().Be(number, path);
                }
                else
                {
                    actual!.GetValue<string>().Should().Be(e.GetValue<string>(), path);
                }

                break;
        }
    }

    private static void AssertAgainstFixture(string name, XElement actual)
    {
        var asserted = JsonNode.Parse(Fixtures.Read($"Wsmtxca/{name}.request.asserted.json"))!["comprobanteCAERequest"];
        AssertSubset(asserted, Tree(actual), "comprobanteCAERequest");
    }

    [Fact]
    public void FacturaA_MatchesTheFixture()
    {
        var request = FacturaA();
        AssertAgainstFixture("comprobante-factura-a", Serialize(request));
        var itemFields = Serialize(request).Element("arrayItems")!.Element("item")!.Elements().Select(e => e.Name.LocalName);
        itemFields.Should().Equal("unidadesMtx", "codigoMtx", "descripcion", "cantidad", "codigoUnidadMedida", "precioUnitario", "importeBonificacion", "codigoCondicionIVA", "importeIVA", "importeItem");
    }

    [Fact]
    public void FacturaAMixedRates_MatchesTheFixture()
    {
        var request = FacturaA() with { Items = [Detail(LineItem.NetWithVat(10_000, VatRate.Zero)), Detail(LineItem.NetWithVat(10_000, VatRate.TwentyOne))], Total = 22_101 };

        AssertAgainstFixture("comprobante-factura-a-mixed-rates", Serialize(request));
    }

    [Fact]
    public void FacturaAWithTribute_MatchesTheFixture()
    {
        var request = FacturaA() with { Taxes = [new Tribute(2, 10_000, 3m, 300) { Description = "IIBB" }] };

        AssertAgainstFixture("comprobante-factura-a-tributo", Serialize(request));
    }

    [Fact]
    public void FacturaB_TenTinyGrossLines_MatchesTheFixture()
    {
        var request = FacturaA() with
        {
            To = Receiver.FinalConsumer(),
            Items = [.. Enumerable.Range(0, 10).Select(_ => Detail(LineItem.GrossWithVat(2, VatRate.TwentyOne), "0.02"))],
        };

        var xml = Serialize(request);

        AssertAgainstFixture("comprobante-factura-b", xml);
        xml.Element("arrayItems")!.Elements("item").Should().OnlyContain(i => i.Element("importeIVA") == null);
        xml.Element("codigoTipoDocumento").Should().BeNull();
        xml.Element("numeroDocumento").Should().BeNull();
    }

    private static IssueRequest FceInvoiceFromFixture() => FacturaA() with
    {
        Family = InvoiceFamily.Fce,
        DueDate = new DateOnly(2026, 9, 30),
        Fce = new FceOptions { Cbu = "1234567890123456789012", Alias = "EMISOR.ALIAS", Transfer = FceTransfer.Sca },
    };

    [Fact]
    public void FceInvoice_MatchesTheFixture() => AssertAgainstFixture("comprobante-fce-datos-adicionales", Serialize(FceInvoiceFromFixture()));

    [Fact]
    public void FceCreditNote_MatchesTheFixtureCreditNoteBlock()
    {
        var invoice = FceInvoiceFromFixture();
        var derived = WsfeDerivation.Derive(invoice, _today);
        var prepared = WsmtxcaTranslation.Prepare(derived, invoice.Items);
        var original = NoteOriginals.From(invoice, 9) with { Lines = prepared.Lines };
        var note = NoteValidation.Validate(new CreditNoteRequest
        {
            For = [new VoucherCoordinates(1, VoucherType.FceInvoiceA, 9)],
            Mode = NoteMode.All,
            Date = new DateOnly(2026, 9, 6),
            Fce = new FceOptions { Annulment = false },
        });

        var credit = NoteDerivation.DeriveFull(original, note, _today);
        var request = WsmtxcaTranslation.ToRequest(credit.Voucher, prepared.Lines);

        var asserted = JsonNode.Parse(Fixtures.Read("Wsmtxca/comprobante-fce-datos-adicionales.request.asserted.json"))!["creditNote"]!;
        credit.Voucher.VoucherType.Should().Be(asserted["resultVoucherType"]!.GetValue<int>());
        AssertSubset(asserted["arrayDatosAdicionales"], Tree(WsmtxcaRequestBuilder.Voucher(request))!.AsObject()["arrayDatosAdicionales"], "creditNote.arrayDatosAdicionales");
    }

    [Fact]
    public void AdditionalData_PairsCbuAndAlias_AndDropsAnOrphanAlias()
    {
        WsmtxcaVoucher Translate(params WsfeOptionalField[] fields)
        {
            var request = FacturaA() with { OptionalFields = fields };
            var prepared = WsmtxcaTranslation.Prepare(WsfeDerivation.Derive(request, _today), request.Items);
            return WsmtxcaTranslation.ToRequest(prepared.Header, prepared.Lines);
        }

        Translate(new WsfeOptionalField("2101", "cbu")).AdditionalData.Should().Equal(new WsmtxcaAdditionalData(21, "cbu"));
        Translate(new WsfeOptionalField("2102", "alias"), new WsfeOptionalField("5", "x")).AdditionalData.Should().Equal(new WsmtxcaAdditionalData(5, "x"));
        Translate().AdditionalData.Should().BeNull();
    }

    [Fact]
    public void ClassC_IsRefused_BeforeValidatingLineDetail()
    {
        var request = new IssueRequest
        {
            Issuer = IssuerCondition.Monotributo,
            SalesPoint = 1,
            Date = new DateOnly(2026, 9, 6),
            To = Receiver.FinalConsumer(),
            Items = [LineItem.Plain(10_000)],
        };
        var derived = WsfeDerivation.Derive(request, _today);

        var act = () => WsmtxcaTranslation.Prepare(derived, request.Items);

        act.Should().Throw<ArcaValidationException>().Where(e => e.Code == ArcaValidationCodes.InvalidValue && e.Field == "voucherType")
            .WithMessage("WSMTXCA authorizes class A and B vouchers only; issue class C through WSFE");
        Fixtures.Read("Wsmtxca/class-c-refused.cases.json").Should().Contain("voucherType");
    }

    [Fact]
    public void ReviewedAmounts_HaveNoLines()
    {
        var request = FacturaA() with { Items = null, Amounts = new VoucherAmounts { Net = 10_000, Vat = 2100, VatRates = [new VoucherVatRate(5, 10_000, 2100)] } };
        var derived = WsfeDerivation.Derive(request, _today);

        var act = () => WsmtxcaTranslation.Prepare(derived, request.Items);

        act.Should().Throw<ArcaValidationException>().Where(e => e.Code == ArcaValidationCodes.InvalidValue && e.Field == "amounts")
            .WithMessage("WSMTXCA needs items with line detail; a reviewed amounts breakdown has no lines.");
    }

    [Fact]
    public void Prepare_ReplacesVatSubtotalsWithTheReconciledLineVat()
    {
        var request = FacturaA() with { Items = [Detail(LineItem.NetWithVat(10_000, VatRate.Zero)), Detail(LineItem.NetWithVat(10_000, VatRate.TwentyOne))], Total = 22_101 };

        var prepared = WsmtxcaTranslation.Prepare(WsfeDerivation.Derive(request, _today), request.Items);

        prepared.Header.VatRates!.Select(r => (r.Id, r.Amount)).Should().Equal((3, 0L), (5, 2101L));
        prepared.Lines.Sum(l => l.Amount).Should().Be(prepared.Header.TotalAmount);
    }

    [Fact]
    public void VoucherNumber_IsSentOnlyWhenKnown()
    {
        var request = FacturaA();
        var prepared = WsmtxcaTranslation.Prepare(WsfeDerivation.Derive(request, _today), request.Items);

        WsmtxcaTranslation.ToRequest(prepared.Header, prepared.Lines).VoucherNumber.Should().BeNull();
        WsmtxcaTranslation.ToRequest(prepared.Header, prepared.Lines, 77).VoucherNumber.Should().Be(77);
        Serialize(request, 77).Element("numeroComprobante")!.Value.Should().Be("77");
        Serialize(request).Element("numeroComprobante").Should().BeNull();
    }

    [Fact]
    public void ItemsThatDoNotSumToTheHeader_AreAnInvariantFailure_UnlessToleranceIsAllowed()
    {
        var request = FacturaA();
        var prepared = WsmtxcaTranslation.Prepare(WsfeDerivation.Derive(request, _today), request.Items);
        var off = new[] { prepared.Lines[0] with { Amount = prepared.Lines[0].Amount + 1 } };

        var exact = () => WsmtxcaTranslation.ToRequest(prepared.Header, off);
        exact.Should().Throw<ArcaInvariantException>().Where(e => e.Code == ArcaInvariantException.ErrorCode)
            .WithMessage("The derived WSMTXCA items do not sum to the voucher header excluding tributes. This is an SDK invariant failure.");
        WsmtxcaTranslation.ToRequest(prepared.Header, off, allowItemTolerance: true).Items.Should().HaveCount(1);
    }

    [Fact]
    public void TributeAmountWithoutDetail_IsRefused_AndEmptyLinesToo()
    {
        var request = FacturaA();
        var prepared = WsmtxcaTranslation.Prepare(WsfeDerivation.Derive(request, _today), request.Items);

        var tribute = () => WsmtxcaTranslation.ToRequest(prepared.Header with { TaxAmount = 5, TotalAmount = prepared.Header.TotalAmount + 5 }, prepared.Lines);
        tribute.Should().Throw<ArcaValidationException>().Where(e => e.Field == "taxes").WithMessage("Tribute amount requires tribute details");

        var empty = () => WsmtxcaTranslation.ToRequest(prepared.Header, []);
        empty.Should().Throw<ArcaValidationException>().Where(e => e.Field == "items").WithMessage("WSMTXCA requires items with line detail");
    }

    [Fact]
    public void ServicesAndForeignCurrency_MapTheirHeaderFields()
    {
        var request = FacturaA() with
        {
            Service = new ServicePeriod(new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 30), new DateOnly(2026, 10, 10)),
            Currency = Currency.Usd,
            ExchangeRate = 1050.5m,
            PaidInForeignCurrency = true,
        };
        var prepared = WsmtxcaTranslation.Prepare(WsfeDerivation.Derive(request, _today), request.Items);

        var voucher = WsmtxcaTranslation.ToRequest(prepared.Header, prepared.Lines);

        voucher.Concept.Should().Be((int)Concept.Services);
        (voucher.ServiceStartDate, voucher.ServiceEndDate, voucher.PaymentDueDate).Should().Be((new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 30), new DateOnly(2026, 10, 10)));
        (voucher.CurrencyId, voucher.ExchangeRate, voucher.SameCurrencyForeignCancellation).Should().Be(("DOL", 1050.5m, true));
    }

    [Fact]
    public void GenericCodes_AreExported()
    {
        WsmtxcaGenericCodes.MiscellaneousSales.Should().Be("7790001001054");
        WsmtxcaGenericCodes.Descriptions.Should().HaveCount(13);
        WsmtxcaGenericCodes.Descriptions[WsmtxcaGenericCodes.MiscellaneousSales].Should().Be("Ventas varias");
    }
}
