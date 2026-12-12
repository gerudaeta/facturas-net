// Responsable inscripto: una factura B a un consumidor final y una factura A a un CUIT.
// Variables de entorno: ARCA_* de siempre, ARCA_SALES_POINT y EXAMPLE_RECEIVER_TAX_ID (CUIT de un cliente inscripto).
using System.Globalization;
using Facturas.Net;
using Microsoft.Extensions.DependencyInjection;

var salesPoint = int.Parse(Environment.GetEnvironmentVariable("ARCA_SALES_POINT") ?? throw new InvalidOperationException("Define ARCA_SALES_POINT."), CultureInfo.InvariantCulture);
var receiverTaxId = long.Parse(Environment.GetEnvironmentVariable("EXAMPLE_RECEIVER_TAX_ID") ?? throw new InvalidOperationException("Define EXAMPLE_RECEIVER_TAX_ID."), CultureInfo.InvariantCulture);

var http = new ServiceCollection().AddHttpClient().BuildServiceProvider().GetRequiredService<IHttpClientFactory>();
var client = new ArcaClient(http, ArcaOptions.FromEnvironment());

// Factura B: el consumidor final recibe el IVA incluido (GrossWithVat), en centavos.
Print(await client.IssueAsync(new IssueRequest
{
    Issuer = IssuerCondition.RegisteredTaxpayer,
    SalesPoint = salesPoint,
    To = Receiver.FinalConsumer(),
    Items = [LineItem.GrossWithVat(121_000, VatRate.TwentyOne)],
}));

// Factura A: al inscripto se le discrimina el IVA sobre el neto (NetWithVat).
Print(await client.IssueAsync(new IssueRequest
{
    Issuer = IssuerCondition.RegisteredTaxpayer,
    SalesPoint = salesPoint,
    To = Receiver.Registered(RegisteredCondition.RegisteredTaxpayer, receiverTaxId),
    Items = [LineItem.NetWithVat(100_000, VatRate.TwentyOne)],
}));

static void Print(IssueResult result)
{
    switch (result)
    {
        case IssueResult.Authorized authorized:
            Console.WriteLine($"Autorizado: {authorized.Voucher.Coordinates}");
            Console.WriteLine($"CAE {authorized.Voucher.Cae}, vence {authorized.Voucher.CaeExpiry}");
            Console.WriteLine($"QR: {authorized.Voucher.Qr}");
            break;
        case IssueResult.Rejected rejected:
            Console.WriteLine($"Rechazado ({rejected.Attempted}):");
            foreach (var issue in rejected.Issues)
            {
                Console.WriteLine($"  {issue.Code}: {issue.Message}");
            }

            break;
        case IssueResult.Indeterminate indeterminate:
            // ARCA pudo haber autorizado el comprobante: no reintentes a ciegas, usa una clave de idempotencia y RecoverAsync.
            Console.WriteLine($"Indeterminado ({indeterminate.Attempted}): {indeterminate.Attempt.Reason}, consulta: {indeterminate.Lookup}");
            break;
        case IssueResult.Conflict conflict:
            Console.WriteLine($"Conflicto ({conflict.Attempted}): {conflict.Reason}");
            break;
    }
}
