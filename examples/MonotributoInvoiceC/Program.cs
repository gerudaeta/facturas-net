// Factura C de un monotributista a un consumidor final, en homologación.
// Variables de entorno: ARCA_TAX_ID, ARCA_ENVIRONMENT=test, ARCA_CERTIFICATE_PEM, ARCA_PRIVATE_KEY_PEM y ARCA_SALES_POINT.
using System.Globalization;
using Facturas.Net;
using Microsoft.Extensions.DependencyInjection;

var salesPoint = int.Parse(Environment.GetEnvironmentVariable("ARCA_SALES_POINT") ?? throw new InvalidOperationException("Define ARCA_SALES_POINT."), CultureInfo.InvariantCulture);

var http = new ServiceCollection().AddHttpClient().BuildServiceProvider().GetRequiredService<IHttpClientFactory>();
var client = new ArcaClient(http, ArcaOptions.FromEnvironment());

var result = await client.IssueAsync(new IssueRequest
{
    Issuer = IssuerCondition.Monotributo,
    SalesPoint = salesPoint,
    To = Receiver.FinalConsumer(),
    Items = [LineItem.Plain(150_000)], // en centavos: ARS 1.500,00
});

Print(result);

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
