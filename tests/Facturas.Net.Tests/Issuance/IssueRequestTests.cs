using AwesomeAssertions;

namespace Facturas.Net.Tests.Issuance;

public class IssueRequestTests
{
    [Fact]
    public void LineItemFactories_DescribeTheAmountBasis()
    {
        var net = LineItem.NetWithVat(10_000, VatRate.TwentyOne);
        var gross = LineItem.GrossWithVat(12_100, VatRate.TwentyOne);
        var plain = LineItem.Plain(500);

        (net.Kind, net.Amount, net.Vat).Should().Be((LineItemKind.Net, 10_000L, (VatRate?)VatRate.TwentyOne));
        (gross.Kind, gross.Amount, gross.Vat).Should().Be((LineItemKind.Gross, 12_100L, (VatRate?)VatRate.TwentyOne));
        (plain.Kind, plain.Amount, plain.Vat).Should().Be((LineItemKind.Plain, 500L, (VatRate?)null));
    }

    [Fact]
    public void LineItems_CompareByValue() =>
        LineItem.NetWithVat(1, VatRate.Five).Should().Be(LineItem.NetWithVat(1, VatRate.Five));

    [Fact]
    public void IssueRequest_DefaultsToAnOrdinaryPesoInvoiceWithNoOptionalParts()
    {
        var request = new IssueRequest
        {
            Issuer = IssuerCondition.RegisteredTaxpayer,
            SalesPoint = 1,
            To = new Receiver { Condition = ReceiverVatCondition.FinalConsumer },
            Items = [LineItem.GrossWithVat(12_100, VatRate.TwentyOne)],
        };

        request.Family.Should().Be(InvoiceFamily.Ordinary);
        request.Currency.Should().Be(Currency.Ars);
        request.Amounts.Should().BeNull();
        request.Total.Should().BeNull();
        request.Date.Should().BeNull();
        request.ExchangeRate.Should().BeNull();
        request.Service.Should().BeNull();
        request.Taxes.Should().BeNull();
        request.Concept.Should().BeNull();
        request.To.Cuit.Should().BeNull();
        request.To.Document.Should().BeNull();
    }

    [Fact]
    public void Receiver_CarriesAnExplicitDocument()
    {
        var receiver = new Receiver
        {
            Condition = ReceiverVatCondition.ForeignCustomer,
            Document = new ReceiverDocument(94, 12_345_678),
        };

        receiver.Document.Should().Be(new ReceiverDocument(94, 12_345_678));
    }
}
