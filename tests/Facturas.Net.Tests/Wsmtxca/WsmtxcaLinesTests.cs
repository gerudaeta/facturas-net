using AwesomeAssertions;
using Facturas.Net.Internal;
using Facturas.Net.Tests.Issuance;

namespace Facturas.Net.Tests.Wsmtxca;

/// <summary>Port del bloque "WSMTXCA lines derived from the same items" de <c>wsfe-amounts.test.ts</c> y de la validación del detalle de línea.</summary>
public class WsmtxcaLinesTests
{
    private static LineItem Detail(LineItem item) => item with
    {
        Description = "Product",
        Quantity = 2m,
        Unit = 7,
        UnitPrice = 50m,
        MatrixCode = "7790001001054",
        MatrixUnits = 2,
    };

    private static LineItem Net(long amount, VatRate vat) => Detail(LineItem.NetWithVat(amount, vat));

    private static LineItem Gross(long amount, VatRate vat) => Detail(LineItem.GrossWithVat(amount, vat));

    private static WsmtxcaSettlement Derive(VoucherClass voucherClass, IReadOnlyList<LineItem> items, long? total = null)
    {
        var header = WsfeAmounts.Calculate(voucherClass, items, total);
        return WsmtxcaLines.Derive(voucherClass, items, header.Amounts.VatAdjustment);
    }

    private static void ShouldFail(Action act, string code, string field) =>
        act.Should().Throw<ArcaValidationException>().Where(e => e.Code == code && e.Field == field);

    [Fact]
    public void GeneratedSets_ReconcileWithTheHeaderTheyDerive()
    {
        foreach (var items in WsfeAmountsTests.GeneratedSets().Select(set => set.Select(Detail).ToList()))
        {
            var header = WsfeAmounts.Calculate(VoucherClass.A, items, null);
            var lines = WsmtxcaLines.Derive(VoucherClass.A, items, header.Amounts.VatAdjustment).Lines;

            lines.Should().HaveCount(items.Count);
            // Las líneas son la cabecera partida en pedazos: nunca pueden discrepar de ella.
            lines.Sum(l => l.Amount).Should().Be(header.Total);
            lines.Sum(l => l.VatAmount ?? 0).Should().Be(header.Vat);
            foreach (var rate in header.VatRates)
            {
                lines.Where(l => l.VatConditionId == rate.Id).Sum(l => l.VatAmount ?? 0).Should().Be(rate.Amount);
            }

            lines.Should().OnlyContain(l => (l.VatAmount ?? 0) >= 0);
            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];
                if (item.Vat is not { } vat || !ArcaDecimal.TryGetBasisPoints(vat, out var basisPoints))
                {
                    continue;
                }

                var isNet = item.Kind == LineItemKind.Net;
                var expectedVat = isNet ? item.Amount * basisPoints / 10_000m : item.Amount * basisPoints / (10_000m + basisPoints);
                Math.Abs(lines[i].VatAmount!.Value - expectedVat).Should().BeLessThanOrEqualTo(basisPoints == 0 ? 0m : 1m);
                var expectedAmount = isNet ? item.Amount + expectedVat : item.Amount;
                Math.Abs(lines[i].Amount - expectedAmount).Should().BeLessThanOrEqualTo(1m);
            }
        }
    }

    [Fact]
    public void EachRate_MapsToItsWsmtxcaCondition()
    {
        var items = new[]
        {
            Net(10_000, VatRate.TwentyOne), Net(10_000, VatRate.TenAndHalf), Net(10_000, VatRate.Zero), Net(10_000, VatRate.TwoAndHalf),
            Net(10_000, VatRate.Five), Net(10_000, VatRate.TwentySeven), Net(10_000, VatRate.Exempt), Net(10_000, VatRate.Untaxed),
        };

        WsmtxcaLines.Derive(VoucherClass.A, items, 0).Lines.Select(l => l.VatConditionId).Should().Equal(5, 4, 3, 9, 8, 6, 2, 1);
    }

    [Fact]
    public void VatAmount_IsReportedOnClassALinesOnly()
    {
        LineItem[] items = [Gross(12_100, VatRate.TwentyOne)];

        var a = WsmtxcaLines.Derive(VoucherClass.A, items, 0).Lines[0];
        a.Amount.Should().Be(12_100);
        a.VatAmount.Should().Be(2100);
        WsmtxcaLines.Derive(VoucherClass.B, items, 0).Lines[0].VatAmount.Should().BeNull();
    }

    [Fact]
    public void AnAssertedTotalsVatAdjustment_ReachesTheLines()
    {
        LineItem[] items = [Gross(100, VatRate.TwentyOne), Gross(100, VatRate.TenAndHalf)];
        var header = WsfeAmounts.Calculate(VoucherClass.A, items, 201);
        header.Amounts.VatAdjustment.Should().NotBe(0);

        WsmtxcaLines.Derive(VoucherClass.A, items, header.Amounts.VatAdjustment).Lines.Sum(l => l.Amount).Should().Be(header.Total);

        var tooMuch = WsfeAmounts.Calculate(VoucherClass.A, items, 202);
        ShouldFail(
            () => WsmtxcaLines.Derive(VoucherClass.A, items, tooMuch.Amounts.VatAdjustment),
            ArcaValidationCodes.AmountMismatch,
            "total");
    }

    [Fact]
    public void GroupedVatResiduals_SpreadWithoutExceedingTheTolerancePerLine()
    {
        var items = Enumerable.Range(0, 100)
            .Select(_ => LineItem.NetWithVat(10_002, VatRate.TwentyOne) with
            {
                Description = "Product",
                Quantity = 1m,
                Unit = 7,
                UnitPrice = 100.02m,
                MatrixCode = "7790001001054",
                MatrixUnits = 1,
            })
            .ToList();
        var header = WsfeAmounts.Calculate(VoucherClass.A, items, null);

        var lines = WsmtxcaLines.Derive(VoucherClass.A, items, header.Amounts.VatAdjustment).Lines;

        lines.Count(l => l.VatAmount == 2101).Should().Be(42);
        lines.Count(l => l.VatAmount == 2100).Should().Be(58);
        lines.Sum(l => l.VatAmount ?? 0).Should().Be(header.Vat);
    }

    [Fact]
    public void TinyGrossLines_DistributeTheirVatWithoutPilingTheResidualOnOne()
    {
        var items = Enumerable.Range(0, 10)
            .Select(_ => LineItem.GrossWithVat(2, VatRate.TwentyOne) with
            {
                Description = "Product",
                Quantity = 1m,
                Unit = 7,
                UnitPrice = 0.016529m,
                MatrixCode = "7790001001054",
                MatrixUnits = 1,
            })
            .ToList();
        var header = WsfeAmounts.Calculate(VoucherClass.A, items, null);

        var lines = WsmtxcaLines.Derive(VoucherClass.A, items, header.Amounts.VatAdjustment).Lines;

        lines.Count(l => l.VatAmount == 1).Should().Be(3);
        lines.Count(l => l.VatAmount == 0).Should().Be(7);
        lines.Should().OnlyContain(l => (l.VatAmount ?? 0) <= l.Amount);
    }

    [Fact]
    public void ZeroRateVat_StaysZero_AndRateSubtotalsReconcile()
    {
        LineItem[] items = [Net(10_000, VatRate.Zero), Net(10_000, VatRate.TwentyOne)];
        var settlement = Derive(VoucherClass.A, items, 22_101);

        settlement.Lines[0].VatConditionId.Should().Be(3);
        settlement.Lines[0].VatAmount.Should().Be(0);
        settlement.Lines[1].VatConditionId.Should().Be(5);
        settlement.Lines[1].VatAmount.Should().Be(2101);
        settlement.VatByCondition[3].Should().Be(0);
        settlement.VatByCondition[5].Should().Be(2101);

        LineItem[] zeroOnly = [Net(10_000, VatRate.Zero)];
        ShouldFail(() => Derive(VoucherClass.A, zeroOnly, 10_001), ArcaValidationCodes.AmountMismatch, "total");
    }

    [Fact]
    public void ExemptAndUntaxedLines_AreNotInTheRateSubtotals()
    {
        var settlement = Derive(VoucherClass.A, [Net(500, VatRate.Exempt), Net(700, VatRate.Untaxed), Net(10_000, VatRate.TwentyOne)]);

        settlement.VatByCondition.Keys.Should().Equal(5);
        settlement.Lines.Select(l => (l.VatConditionId, l.VatAmount, l.Amount)).Should().Equal((2, 0L, 500L), (1, 0L, 700L), (5, 2100L, 12_100L));
    }

    [Fact]
    public void OptionalLineFields_AreCopied_AndTheDiscountDefaultsToZero()
    {
        var plain = WsmtxcaLines.Derive(VoucherClass.B, [Gross(100, VatRate.TwentyOne)], 0).Lines[0];
        plain.Discount.Should().Be(0);
        plain.Code.Should().BeNull();

        var line = WsmtxcaLines.Derive(
            VoucherClass.B,
            [Gross(100, VatRate.TwentyOne) with { Discount = 25, Code = "SKU-1", MatrixCode = "MTX-1", MatrixUnits = 3 }],
            0).Lines[0];

        line.Should().BeEquivalentTo(new WsmtxcaItem
        {
            Description = "Product",
            Quantity = 2m,
            Unit = 7,
            UnitPrice = 50m,
            Amount = 100,
            Discount = 25,
            Code = "SKU-1",
            MatrixCode = "MTX-1",
            MatrixUnits = 3,
            VatConditionId = 5,
        });
    }

    [Theory]
    [InlineData(97)]
    [InlineData(99)]
    public void Units97And99_MayOmitTheMatrixFields(int unit)
    {
        var item = LineItem.GrossWithVat(100, VatRate.TwentyOne) with { Description = "Product", Quantity = 2m, Unit = unit, UnitPrice = 50m };

        var act = () => WsmtxcaLines.Derive(VoucherClass.B, [item], 0);

        act.Should().NotThrow();
    }

    public static TheoryData<string, LineItem> WrongDetail() => new()
    {
        { "items[1].description", Gross(100, VatRate.TwentyOne) with { Description = "" } },
        { "items[1].description", Gross(100, VatRate.TwentyOne) with { Description = "  " } },
        { "items[1].description", Gross(100, VatRate.TwentyOne) with { Description = null } },
        { "items[1].quantity", Gross(100, VatRate.TwentyOne) with { Quantity = -1m } },
        { "items[1].quantity", Gross(100, VatRate.TwentyOne) with { Quantity = 0m } },
        { "items[1].quantity", Gross(100, VatRate.TwentyOne) with { Quantity = null } },
        { "items[1].unit", Gross(100, VatRate.TwentyOne) with { Unit = -1 } },
        { "items[1].unit", Gross(100, VatRate.TwentyOne) with { Unit = null } },
        { "items[1].unitPrice", Gross(100, VatRate.TwentyOne) with { UnitPrice = -1.5m } },
        { "items[1].unitPrice", Gross(100, VatRate.TwentyOne) with { UnitPrice = 1.0000001m } },
        { "items[1].unitPrice", Gross(100, VatRate.TwentyOne) with { UnitPrice = null } },
        { "items[1].code", Gross(100, VatRate.TwentyOne) with { Code = new string('x', 51) } },
        { "items[1].matrixCode", Gross(100, VatRate.TwentyOne) with { MatrixCode = " " } },
        { "items[1].matrixUnits", Gross(100, VatRate.TwentyOne) with { MatrixUnits = 0 } },
        { "items[1].matrixUnits", Gross(100, VatRate.TwentyOne) with { MatrixUnits = 1_000_000 } },
        { "items[1].matrixUnits", Gross(100, VatRate.TwentyOne) with { MatrixCode = "7790001001054", MatrixUnits = null } },
        { "items[1].matrixCode", Gross(100, VatRate.TwentyOne) with { MatrixCode = null } },
        { "items[1].discount", Gross(100, VatRate.TwentyOne) with { Discount = -1 } },
    };

    [Theory]
    [MemberData(nameof(WrongDetail))]
    public void WrongLineDetail_NamesTheOffendingField(string field, LineItem wrong)
    {
        var act = () => WsmtxcaLines.Derive(VoucherClass.B, [Gross(100, VatRate.TwentyOne), wrong], 0);

        act.Should().Throw<ArcaValidationException>().Where(e => e.Field == field);
    }

    [Fact]
    public void WrongLineDetail_UsesTheOriginalCodesAndMessages()
    {
        var bare = LineItem.GrossWithVat(100, VatRate.TwentyOne);

        var act = () => WsmtxcaLines.Derive(VoucherClass.B, [bare with { Description = "Product", Quantity = 1m, Unit = 7, UnitPrice = 1m }], 0);
        act.Should().Throw<ArcaValidationException>().Where(e => e.Code == ArcaValidationCodes.InvalidValue)
            .WithMessage("items[0].matrixCode must be a GTIN or ARCA generic code with matrixUnits, unless unit is 97 or 99.");

        var description = () => WsmtxcaLines.Derive(VoucherClass.B, [bare], 0);
        description.Should().Throw<ArcaValidationException>().WithMessage("items[0].description must be a non-empty description.");

        var discount = () => WsmtxcaLines.Derive(VoucherClass.B, [Gross(100, VatRate.TwentyOne) with { Discount = -1 }], 0);
        discount.Should().Throw<ArcaValidationException>().Where(e => e.Code == ArcaValidationCodes.InvalidAmount && e.Field == "items[0].discount");
    }

    [Fact]
    public void ItemsWithoutVatShape_AreRefused_AndEmptyItemsToo()
    {
        ShouldFail(
            () => WsmtxcaLines.Derive(VoucherClass.A, [Detail(LineItem.Plain(100))], 0), ArcaValidationCodes.InvalidValue, "items");
        ShouldFail(() => WsmtxcaLines.Derive(VoucherClass.A, [], 0), ArcaValidationCodes.InvalidValue, "items");
        ShouldFail(() => WsmtxcaLines.Derive(VoucherClass.A, null, 0), ArcaValidationCodes.InvalidValue, "items");
    }

    [Fact]
    public void WsfeIgnoresTheLineDetail()
    {
        LineItem[] bare = [LineItem.NetWithVat(10_000, VatRate.TwentyOne), LineItem.GrossWithVat(5_000, VatRate.TenAndHalf)];
        LineItem[] detailed = [Net(10_000, VatRate.TwentyOne), Gross(5_000, VatRate.TenAndHalf)];

        WsfeAmounts.Calculate(VoucherClass.A, detailed, null).Should().BeEquivalentTo(WsfeAmounts.Calculate(VoucherClass.A, bare, null));
    }
}
