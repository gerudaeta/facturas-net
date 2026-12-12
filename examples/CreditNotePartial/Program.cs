// Nota de crédito parcial por ítems sobre una factura B ya autorizada.
// Uso: dotnet run -- <número de la factura B original>
// Variables de entorno: ARCA_* de siempre y ARCA_SALES_POINT.
using System.Globalization;
using Facturas.Net;
using Microsoft.Extensions.DependencyInjection;

var salesPoint = int.Parse(Environment.GetEnvironmentVariable("ARCA_SALES_POINT") ?? throw new InvalidOperationException("Define ARCA_SALES_POINT."), CultureInfo.InvariantCulture);
var originalNumber = long.Parse(args.Length > 0 ? args[0] : throw new InvalidOperationException("Pasa el número de la factura original."), CultureInfo.InvariantCulture);

var http = new ServiceCollection().AddHttpClient().BuildServiceProvider().GetRequiredService<IHttpClientFactory>();
var client = new ArcaClient(http, ArcaOptions.FromEnvironment());

// El SDK lee la factura original, hereda su clase, receptor y moneda, y verifica que la nota no supere su total.
Print(await client.IssueCreditNoteAsync(new CreditNoteRequest
{
    For = [new VoucherCoordinates(salesPoint, VoucherType.InvoiceB, originalNumber)],
    Mode = NoteMode.FromItems([LineItem.GrossWithVat(60_500, VatRate.TwentyOne)]),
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
