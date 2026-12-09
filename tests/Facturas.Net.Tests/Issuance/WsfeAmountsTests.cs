using AwesomeAssertions;
using Facturas.Net.Internal;

namespace Facturas.Net.Tests.Issuance;

public class WsfeAmountsTests
{
    private static LineItem Net(long amount, VatRate vat) => LineItem.NetWithVat(amount, vat);

    private static LineItem Gross(long amount, VatRate vat) => LineItem.GrossWithVat(amount, vat);

    private static WsfeVoucher Voucher(
        HeaderAmounts amounts,
        VoucherType type = VoucherType.InvoiceB,
        IReadOnlyList<WsfeTax>? taxes = null)
    {
        return new WsfeVoucher
        {
            SalesPoint = 1,
            VoucherType = (int)type,
            Concept = (int)Facturas.Net.Concept.Products,
            DocumentType = (int)DocumentType.FinalConsumer,
            DocumentNumber = 0,
            VoucherNumber = 0,
            VoucherDate = new DateOnly(2026, 9, 4),
            TotalAmount = amounts.Total,
            NonTaxableAmount = amounts.Untaxed,
            NetAmount = amounts.Net,
            ExemptAmount = amounts.Exempt,
            TaxAmount = amounts.Tax,
            VatAmount = amounts.Vat,
            CurrencyId = Currency.PesoId,
            ReceiverVatConditionId = (int)ReceiverVatCondition.FinalConsumer,
            ExchangeRate = 1m,
            VatRates = amounts.VatRates,
            Taxes = taxes,
        };
    }

    private static void ShouldFail(Action act, string code, string? field = null, string? message = null)
    {
        var assertion = act.Should().Throw<ArcaValidationException>().Where(e => e.Code == code && (field == null || e.Field == field));
        if (message is not null)
        {
            assertion.WithMessage(message);
        }
    }

    // Reproducible generated sets (same LCG as the original test), including tiny values and every fiscal state.
    internal static List<List<LineItem>> GeneratedSets()
    {
        long seed = 2048;
        int Next(int max)
        {
            seed = seed * 48_271 % 2_147_483_647;
            return (int)(seed % max);
        }

        VatRate[] rates =
            [VatRate.Zero, VatRate.TwoAndHalf, VatRate.Five, VatRate.TenAndHalf, VatRate.TwentyOne, VatRate.TwentySeven, VatRate.Exempt, VatRate.Untaxed];
        var sets = new List<List<LineItem>>();
        for (var s = 0; s < 1000; s++)
        {
            var count = Next(30) + 1;
            var items = new List<LineItem>();
            for (var i = 0; i < count; i++)
            {
                var vat = rates[Next(rates.Length)];
                var amount = Next(2) == 0 ? Next(100) : Next(1_000_000);
                items.Add(Next(2) == 0 ? Net(amount, vat) : Gross(amount, vat));
            }

            sets.Add(items);
        }

        return sets;
    }

    [Fact]
    public void GeneratedItemSets_ReconcileWithTheExactValidator()
    {
        foreach (var items in GeneratedSets())
        {
            var result = WsfeAmounts.Calculate(VoucherClass.B, items, null);

            WsfeVoucherValidator.Validate(Voucher(result));
            result.VatRates.Select(r => r.Id).Distinct().Should().HaveCount(result.VatRates.Count);
            result.Total.Should().Be(result.Amounts.ComputedTotal);
            result.Total.Should().Be(result.Net + result.Vat + result.Exempt + result.Untaxed);

            long allowance = result.VatRates.Count;
            foreach (var adjustment in new[] { -allowance, allowance })
            {
                if (result.Vat + adjustment < 0)
                {
                    continue;
                }

                var adjusted = WsfeAmounts.Calculate(VoucherClass.B, items, result.Amounts.ComputedTotal + adjustment);
                adjusted.Amounts.Should().Be(new IssueAmounts(
                    result.Amounts.ComputedTotal, result.Amounts.ComputedTotal + adjustment, adjustment));
                adjusted.Vat.Should().Be(result.Vat + adjustment);
                adjusted.VatRates.Should().Equal(result.VatRates);
                WsfeVoucherValidator.Validate(Voucher(adjusted));
            }

            foreach (var total in new[] { result.Amounts.ComputedTotal + allowance + 1, result.Amounts.ComputedTotal - allowance - 1 }.Where(t => t >= 0))
            {
                var act = () => WsfeAmounts.Calculate(VoucherClass.B, items, total);

                act.Should().Throw<ArcaValidationException>()
                    .Where(e => e.Code == ArcaValidationCodes.AmountMismatch
                        && e.Field == "total"
                        && e.Expected!.Contains(result.Amounts.ComputedTotal.ToString()));
            }
        }
    }

    [Theory]
    [InlineData(VatRate.Zero)]
    [InlineData(VatRate.TwoAndHalf)]
    [InlineData(VatRate.Five)]
    [InlineData(VatRate.TenAndHalf)]
    [InlineData(VatRate.TwentyOne)]
    [InlineData(VatRate.TwentySeven)]
    public void GrossAndNetSumsPerRateArePreserved(VatRate vat)
    {
        for (long value = 1; value <= 300; value++)
        {
            var gross = WsfeAmounts.Calculate(VoucherClass.B, [Gross(value, vat), Gross(value + 1, vat)], null);
            (gross.Net + gross.Vat).Should().Be((value * 2) + 1);

            var net = WsfeAmounts.Calculate(VoucherClass.B, [Net(value, vat), Net(value + 1, vat)], null);
            net.Net.Should().Be((value * 2) + 1);
        }
    }

    [Fact]
    public void Rounding_IsHalfEvenAfterGroupingByRate()
    {
        WsfeAmounts.Calculate(VoucherClass.B, [Net(25, VatRate.TwentyOne), Net(25, VatRate.TwentyOne)], null).Amounts.ComputedTotal.Should().Be(60);
        WsfeAmounts.Calculate(VoucherClass.B, [Net(150, VatRate.TwentyOne)], null).Amounts.ComputedTotal.Should().Be(182);
    }

    [Fact]
    public void MixedNetAndGrossItems_GroupPerRateInFirstAppearanceOrder()
    {
        // 2.46 / 1.025 = 2.40; 0.21 / 1.05 = 0.20.
        var mixed = WsfeAmounts.Calculate(
            VoucherClass.B,
            [Net(50, VatRate.TwentyOne), Gross(121, VatRate.TwentyOne), Gross(246, VatRate.TwoAndHalf), Gross(21, VatRate.Five)],
            null);

        mixed.VatRates.Should().Equal(new WsfeVatRate(5, 150, 31), new WsfeVatRate(9, 240, 6), new WsfeVatRate(8, 20, 1));
    }

    [Fact]
    public void GrossTie_UsesTheEvenMinorUnit() =>
        WsfeAmounts.Calculate(VoucherClass.B, [Gross(2050, VatRate.TwoAndHalf)], null).Net.Should().Be(2000);

    [Fact]
    public void ZeroRatedExemptAndUntaxed_AreDistinctAndZeroBasesAreOmitted()
    {
        var result = WsfeAmounts.Calculate(
            VoucherClass.B,
            [Net(100, VatRate.Zero), Gross(200, VatRate.Exempt), Net(300, VatRate.Untaxed), Gross(0, VatRate.TwentyOne)],
            null);

        result.Total.Should().Be(600);
        result.Net.Should().Be(100);
        result.Vat.Should().Be(0);
        result.Tax.Should().Be(0);
        result.Exempt.Should().Be(200);
        result.Untaxed.Should().Be(300);
        result.VatRates.Should().Equal(new WsfeVatRate(3, 100, 0));
    }

    [Fact]
    public void AnAdjustmentThatLeavesNegativeVat_IsRejected() =>
        ShouldFail(() => WsfeAmounts.Calculate(VoucherClass.B, [Net(1, VatRate.Zero)], 0), ArcaValidationCodes.AmountMismatch);

    [Fact]
    public void ClassB_SingleGrossItem_MatchesTheDocumentedExample()
    {
        var result = WsfeAmounts.Calculate(VoucherClass.B, [Gross(12_100, VatRate.TwentyOne)], null);

        result.Net.Should().Be(10_000);
        result.Vat.Should().Be(2_100);
        result.Total.Should().Be(12_100);
        result.VatRates.Should().Equal(new WsfeVatRate(5, 10_000, 2_100));
        result.Amounts.Should().Be(new IssueAmounts(12_100, 12_100, 0));
    }

    [Fact]
    public void ClassC_RequiresExactTotalsAndHasNoVat()
    {
        for (long amount = 0; amount < 10_000; amount += 37)
        {
            var result = WsfeAmounts.Calculate(VoucherClass.C, [LineItem.Plain(amount), LineItem.Plain(amount)], amount * 2);

            result.Amounts.ComputedTotal.Should().Be(amount * 2);
            result.VatRates.Should().BeEmpty();
            WsfeVoucherValidator.Validate(Voucher(result, VoucherType.InvoiceC));
            ShouldFail(() => WsfeAmounts.Calculate(VoucherClass.C, [LineItem.Plain(amount)], amount + 1), ArcaValidationCodes.AmountMismatch);
        }
    }

    [Fact]
    public void ClassesAAndB_AreTreatedAlike_AndAnUnknownClassIsRejected()
    {
        LineItem[] items = [Net(100, VatRate.TwentyOne), Gross(242, VatRate.TenAndHalf)];

        WsfeAmounts.Calculate(VoucherClass.A, items, null).Should().BeEquivalentTo(WsfeAmounts.Calculate(VoucherClass.B, items, null));
        ShouldFail(() => WsfeAmounts.Calculate((VoucherClass)99, items, null), ArcaValidationCodes.InvalidValue, "voucherClass");
    }

    [Theory]
    [InlineData(-1L)]
    [InlineData(1_000_000_000_000_000L)]
    public void InvalidMinorUnits_AreRejectedWithTheItemPath(long gross) =>
        ShouldFail(
            () => WsfeAmounts.Calculate(VoucherClass.B, [Gross(gross, VatRate.TwentyOne)], null),
            ArcaValidationCodes.InvalidAmount,
            "items[0].gross");

    [Fact]
    public void ItemPaths_FollowTheItemKind()
    {
        ShouldFail(() => WsfeAmounts.Calculate(VoucherClass.A, [Net(-1, VatRate.Five)], null), ArcaValidationCodes.InvalidAmount, "items[0].net");
        ShouldFail(() => WsfeAmounts.Calculate(VoucherClass.C, [LineItem.Plain(-1)], null), ArcaValidationCodes.InvalidAmount, "items[0].amount");
    }

    [Fact]
    public void IncompatibleItemShapes_AreRejected()
    {
        ShouldFail(() => WsfeAmounts.Calculate(VoucherClass.B, [LineItem.Plain(100)], null), ArcaValidationCodes.InvalidValue, "items");
        ShouldFail(() => WsfeAmounts.Calculate(VoucherClass.B, [Net(100, (VatRate)22)], null), ArcaValidationCodes.InvalidValue, "items[0].vat");
        ShouldFail(() => WsfeAmounts.Calculate(VoucherClass.B, [null!], null), ArcaValidationCodes.InvalidValue, "items[0]");
        ShouldFail(() => WsfeAmounts.Calculate(VoucherClass.C, [Net(100, VatRate.TwentyOne)], null), ArcaValidationCodes.InvalidValue, "items");
        ShouldFail(() => WsfeAmounts.Calculate(VoucherClass.C, [Gross(100, VatRate.Exempt)], null), ArcaValidationCodes.InvalidValue, "items");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MissingOrEmptyItems_AreRejected(bool empty) =>
        ShouldFail(
            () => WsfeAmounts.Calculate(VoucherClass.B, empty ? [] : null, null),
            ArcaValidationCodes.InvalidValue,
            "items",
            "items must be a non-empty array of items.");

    [Fact]
    public void ClassC_Overflow_IsRejected() =>
        ShouldFail(
            () => WsfeAmounts.Calculate(VoucherClass.C, [LineItem.Plain(ArcaDecimal.MaxAmount), LineItem.Plain(1)], null),
            ArcaValidationCodes.InvalidAmount);

    [Fact]
    public void TotalAboveTheAllowance_ReportsTheComputedAmountAndAllowance()
    {
        var act = () => WsfeAmounts.Calculate(VoucherClass.B, [Net(3333, VatRate.TwentyOne), Net(3333, VatRate.TenAndHalf)], 7720);

        act.Should().Throw<ArcaValidationException>()
            .WithMessage("total does not match the computed amount within the VAT allowance.")
            .Where(e => e.Expected == "7716 minor units (at most 2 minor units of VAT adjustment, with non-negative VAT)");
    }

    [Fact]
    public void TotalWithinTheAllowance_AdjustsOnlyTheVatAmount()
    {
        LineItem[] items = [Net(3333, VatRate.TwentyOne), Net(3333, VatRate.TenAndHalf)];

        var result = WsfeAmounts.Calculate(VoucherClass.B, items, 7717);

        result.Amounts.Should().Be(new IssueAmounts(7716, 7717, 1));
        result.Total.Should().Be(7717);
        result.Vat.Should().Be(1051);
        result.VatRates.Select(r => r.Amount).Should().Equal(700L, 350L);
    }

    [Fact]
    public void Derive_AddsTributesToTheHeaderAfterTheItemArithmetic()
    {
        var items = new[] { Gross(6050, VatRate.TwentyOne), Net(1000, VatRate.TenAndHalf), Gross(500, VatRate.Exempt) };
        Tribute[] taxes = [new Tribute(2, 1000, 3m, 300)];

        var plain = WsfeAmounts.Derive(VoucherClass.B, items, null, null, null);
        var withTaxes = WsfeAmounts.Derive(VoucherClass.B, items, null, taxes, null);

        plain.Amounts.ComputedTotal.Should().Be(7655);
        plain.Exempt.Should().Be(500);
        withTaxes.Tax.Should().Be(300);
        withTaxes.Total.Should().Be(7955);
        withTaxes.Amounts.Should().Be(new IssueAmounts(7955, 7955, 0));
        withTaxes.VatRates.Should().Equal(plain.VatRates);
    }

    [Fact]
    public void Derive_SubtractsTributesFromTheAssertedTotalBeforeTheVatAllowance()
    {
        var items = new[] { Net(3333, VatRate.TwentyOne), Net(3333, VatRate.TenAndHalf) };
        Tribute[] taxes = [new Tribute(2, 1000, 3m, 300)];

        var result = WsfeAmounts.Derive(VoucherClass.B, items, null, taxes, 7717 + 300);

        result.Total.Should().Be(8017);
        result.Amounts.Should().Be(new IssueAmounts(8016, 8017, 1));
        ShouldFail(() => WsfeAmounts.Derive(VoucherClass.B, items, null, taxes, 7720 + 300), ArcaValidationCodes.AmountMismatch, "total");
        ShouldFail(() => WsfeAmounts.Derive(VoucherClass.B, items, null, taxes, 299), ArcaValidationCodes.InvalidAmount, "total");
    }

    [Fact]
    public void Reviewed_KeepsTheBreakdownVerbatimAndAddsTributes()
    {
        var amounts = new VoucherAmounts { Net = 10_000, Vat = 2_099, VatRates = [new VoucherVatRate(5, 10_000, 2_099)] };
        Tribute[] taxes = [new Tribute(2, 10_000, 3m, 300)];

        var result = WsfeAmounts.Derive(VoucherClass.B, null, amounts, taxes, 12_399);

        result.Net.Should().Be(10_000);
        result.Vat.Should().Be(2_099);
        result.Tax.Should().Be(300);
        result.Total.Should().Be(12_399);
        result.VatRates.Should().Equal(new WsfeVatRate(5, 10_000, 2_099));
        result.Amounts.Should().Be(new IssueAmounts(12_399, 12_399, 0));
        WsfeVoucherValidator.Validate(Voucher(result, taxes: [new WsfeTax(2, null, 10_000, 3m, 300)]));
    }

    [Fact]
    public void Reviewed_AnAssertedTotalIsNotRewritten()
    {
        var amounts = new VoucherAmounts { Net = 10_000, Vat = 2_100, VatRates = [new VoucherVatRate(5, 10_000, 2_100)] };

        var result = WsfeAmounts.Derive(VoucherClass.B, null, amounts, null, 12_101);

        result.Total.Should().Be(12_101);
        result.Vat.Should().Be(2_100);
        result.Amounts.Should().Be(new IssueAmounts(12_100, 12_101, 0));
    }

    [Fact]
    public void Reviewed_ExemptAndUntaxedCountTowardTheTotal()
    {
        var result = WsfeAmounts.Derive(VoucherClass.C, null, new VoucherAmounts { Net = 100, Vat = 0, Exempt = 20, Untaxed = 3 }, null, null);

        result.Total.Should().Be(123);
        result.Exempt.Should().Be(20);
        result.Untaxed.Should().Be(3);
        result.VatRates.Should().BeEmpty();
    }

    [Fact]
    public void ItemsAndAmounts_AreMutuallyExclusive() =>
        ShouldFail(
            () => WsfeAmounts.Derive(VoucherClass.B, [Net(1, VatRate.Zero)], new VoucherAmounts { Net = 1, Vat = 0 }, null, null),
            ArcaValidationCodes.InvalidValue,
            "amounts",
            "amounts must be used instead of items, never with items.");

    [Fact]
    public void ReviewedAmounts_AreValidated()
    {
        ShouldFail(() => WsfeAmounts.Derive(VoucherClass.B, null, new VoucherAmounts { Net = -1, Vat = 0 }, null, null), ArcaValidationCodes.InvalidAmount, "amounts.net");
        ShouldFail(
            () => WsfeAmounts.Derive(VoucherClass.B, null, new VoucherAmounts { Net = 1, Vat = 0, Exempt = -1 }, null, null),
            ArcaValidationCodes.InvalidAmount,
            "amounts.exempt");
        ShouldFail(
            () => WsfeAmounts.Derive(VoucherClass.B, null, new VoucherAmounts { Net = 1, Vat = 0, VatRates = [new VoucherVatRate(7, 1, 0)] }, null, null),
            ArcaValidationCodes.InvalidValue,
            "amounts.vatRates.id",
            "Invalid amounts.vatRates.id");
        ShouldFail(
            () => WsfeAmounts.Derive(
                VoucherClass.B,
                null,
                new VoucherAmounts { Net = 2, Vat = 0, VatRates = [new VoucherVatRate(3, 1, 0), new VoucherVatRate(3, 1, 0)] },
                null,
                null),
            ArcaValidationCodes.InvalidValue,
            "amounts.vatRates");
        ShouldFail(
            () => WsfeAmounts.Derive(VoucherClass.B, null, new VoucherAmounts { Net = 1, Vat = 0, VatRates = [new VoucherVatRate(3, -1, 0)] }, null, null),
            ArcaValidationCodes.InvalidAmount,
            "amounts.vatRates.base");
    }

    [Fact]
    public void Tributes_AreValidated()
    {
        LineItem[] items = [Net(100, VatRate.TwentyOne)];

        ShouldFail(() => WsfeAmounts.Derive(VoucherClass.B, items, null, [new Tribute(0, 1, 1m, 1)], null), ArcaValidationCodes.InvalidValue, "taxes.id", "Invalid taxes.id");
        ShouldFail(() => WsfeAmounts.Derive(VoucherClass.B, items, null, [new Tribute(2, 1, -1m, 1)], null), ArcaValidationCodes.InvalidValue, "taxes.rate");
        ShouldFail(() => WsfeAmounts.Derive(VoucherClass.B, items, null, [new Tribute(2, -1, 1m, 1)], null), ArcaValidationCodes.InvalidAmount, "taxes.base");
        ShouldFail(() => WsfeAmounts.Derive(VoucherClass.B, items, null, [new Tribute(2, 1, 1m, -1)], null), ArcaValidationCodes.InvalidAmount, "taxes.amount");
    }

    [Fact]
    public void Validator_AcceptsTheOneCentTolerance()
    {
        var result = WsfeAmounts.Calculate(VoucherClass.B, [Net(10_000, VatRate.TwentyOne)], null);

        WsfeVoucherValidator.Validate(Voucher(result) with { TotalAmount = result.Total + 1 });
        ShouldFail(
            () => WsfeVoucherValidator.Validate(Voucher(result) with { TotalAmount = result.Total + 2 }),
            ArcaValidationCodes.AmountMismatch,
            "totalAmount",
            "totalAmount does not reconcile within ARCA's documented tolerance.");
    }

    [Fact]
    public void Validator_RequiresVatDetailWhenThereIsVat()
    {
        var result = WsfeAmounts.Calculate(VoucherClass.B, [Net(10_000, VatRate.TwentyOne)], null);

        ShouldFail(
            () => WsfeVoucherValidator.Validate(Voucher(result) with { VatRates = null }),
            ArcaValidationCodes.MissingField,
            "vatRates",
            "vatRates is required when vatAmount is greater than zero.");
    }

    [Fact]
    public void Validator_ReconcilesVatAndNetAgainstTheDetail()
    {
        var result = WsfeAmounts.Calculate(VoucherClass.B, [Net(10_000, VatRate.TwentyOne)], null);
        var badVat = Voucher(result) with { VatRates = [new WsfeVatRate(5, 10_000, 2_000)] };
        var badBase = Voucher(result) with { VatRates = [new WsfeVatRate(5, 9_000, 2_100)] };

        ShouldFail(() => WsfeVoucherValidator.Validate(badVat), ArcaValidationCodes.AmountMismatch, "vatAmount");
        ShouldFail(() => WsfeVoucherValidator.Validate(badBase), ArcaValidationCodes.AmountMismatch, "netAmount");
    }

    [Theory]
    [InlineData(VoucherType.DebitNoteA)]
    [InlineData(VoucherType.CreditNoteB)]
    [InlineData(VoucherType.InvoiceC)]
    [InlineData(VoucherType.CreditNoteARetentionLegend)]
    [InlineData(VoucherType.FceDebitNoteB)]
    public void Validator_SkipsTheNetBaseCheckForNotesClassCAndLegendTypes(VoucherType type)
    {
        var result = WsfeAmounts.Calculate(VoucherClass.B, [Net(10_000, VatRate.TwentyOne)], null);
        var voucher = Voucher(result, type) with { VatRates = [new WsfeVatRate(5, 9_000, 2_100)] };

        WsfeVoucherValidator.Validate(voucher);
    }

    [Fact]
    public void Validator_ReconcilesTributes()
    {
        var result = WsfeAmounts.Derive(VoucherClass.B, [Net(10_000, VatRate.TwentyOne)], null, [new Tribute(2, 10_000, 3m, 300)], null);
        var tax = new WsfeTax(2, null, 10_000, 3m, 300);

        WsfeVoucherValidator.Validate(Voucher(result, taxes: [tax]));
        ShouldFail(
            () => WsfeVoucherValidator.Validate(Voucher(result)),
            ArcaValidationCodes.MissingField,
            "taxes",
            "taxes is required when taxAmount is greater than zero.");
        ShouldFail(
            () => WsfeVoucherValidator.Validate(Voucher(result, taxes: [tax with { Amount = 100 }])),
            ArcaValidationCodes.AmountMismatch,
            "taxAmount");
        ShouldFail(
            () => WsfeVoucherValidator.Validate(Voucher(result, taxes: [tax with { Rate = 3.456m }])),
            ArcaValidationCodes.AmountPrecision,
            "taxes[0].rate");
    }

    [Fact]
    public void Validator_AppliesTheExchangeRateRules()
    {
        var result = WsfeAmounts.Calculate(VoucherClass.C, [LineItem.Plain(100)], null);
        var peso = Voucher(result, VoucherType.InvoiceC);
        var dollars = peso with { CurrencyId = Currency.DollarId, ExchangeRate = 1095.5m };

        WsfeVoucherValidator.Validate(peso with { ExchangeRate = null });
        WsfeVoucherValidator.Validate(dollars);
        WsfeVoucherValidator.Validate(dollars with { ExchangeRate = null, SameCurrencyForeignCancellation = true });
        ShouldFail(
            () => WsfeVoucherValidator.Validate(peso with { ExchangeRate = 2m }),
            ArcaValidationCodes.InvalidExchangeRate,
            "exchangeRate",
            "exchangeRate must be 1 when currencyId is PES.");
        ShouldFail(
            () => WsfeVoucherValidator.Validate(dollars with { ExchangeRate = null }),
            ArcaValidationCodes.MissingField,
            "exchangeRate",
            "exchangeRate is required unless sameCurrencyForeignCancellation is S for a foreign-currency voucher.");
        ShouldFail(
            () => WsfeVoucherValidator.Validate(dollars with { ExchangeRate = 1.1234567m }),
            ArcaValidationCodes.InvalidExchangeRate,
            "exchangeRate");
    }

    [Fact]
    public void Validator_ChecksTheDecompositionBeforeTheDetail()
    {
        var result = WsfeAmounts.Calculate(VoucherClass.B, [Net(10_000, VatRate.TwentyOne)], null);
        var voucher = Voucher(result) with { TotalAmount = result.Total + 50, VatRates = null };

        ShouldFail(() => WsfeVoucherValidator.Validate(voucher), ArcaValidationCodes.AmountMismatch, "totalAmount");
    }
}
