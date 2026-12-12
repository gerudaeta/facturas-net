// Factura de crédito electrónica MiPyME (FCE) A a un CUIT.
// Variables de entorno: ARCA_* de siempre, ARCA_SALES_POINT, EXAMPLE_RECEIVER_TAX_ID (CUIT del cliente)
// y EXAMPLE_FCE_CBU (CBU de 22 dígitos donde se cobra).
using System.Globalization;
using Facturas.Net;
using Microsoft.Extensions.DependencyInjection;

var salesPoint = int.Parse(Environment.GetEnvironmentVariable("ARCA_SALES_POINT") ?? throw new InvalidOperationException("Define ARCA_SALES_POINT."), CultureInfo.InvariantCulture);
var receiverTaxId = long.Parse(Environment.GetEnvironmentVariable("EXAMPLE_RECEIVER_TAX_ID") ?? throw new InvalidOperationException("Define EXAMPLE_RECEIVER_TAX_ID."), CultureInfo.InvariantCulture);
var cbu = Environment.GetEnvironmentVariable("EXAMPLE_FCE_CBU") ?? throw new InvalidOperationException("Define EXAMPLE_FCE_CBU.");

var http = new ServiceCollection().AddHttpClient().BuildServiceProvider().GetRequiredService<IHttpClientFactory>();
var client = new ArcaClient(http, ArcaOptions.FromEnvironment());

// La fecha fiscal es la de Buenos Aires: entre las 21:00 y las 24:00 locales, en UTC ya es el día siguiente.
var fiscalZone = TimeZoneInfo.FindSystemTimeZoneById("America/Argentina/Buenos_Aires");
var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(TimeProvider.System.GetUtcNow(), fiscalZone).Date);

Print(await client.IssueAsync(new IssueRequest
{
    Issuer = IssuerCondition.RegisteredTaxpayer,
    SalesPoint = salesPoint,
    To = Receiver.Registered(RegisteredCondition.RegisteredTaxpayer, receiverTaxId),
    Family = InvoiceFamily.Fce,
    Items = [LineItem.NetWithVat(500_000, VatRate.TwentyOne)],
    DueDate = today.AddDays(30), // la FCE exige fecha de vencimiento del pago
    Fce = new FceOptions { Cbu = cbu, Transfer = FceTransfer.Sca },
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
