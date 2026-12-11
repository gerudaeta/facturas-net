// Factura E de exportación de servicios (WSFEX): vista previa, emisión con clave de idempotencia y recuperación si queda indeterminada.
// Variables de entorno: ARCA_* de siempre y ARCA_SALES_POINT (un punto de venta de exportación habilitado para web services)
// y EXAMPLE_RECEIVER_TAX_ID (identificación tributaria del receptor en su país).
// El store en memoria sirve para este ejemplo; en producción implementá IIdempotencyStore sobre tu almacenamiento.
using System.Globalization;
using Facturas.Net;
using Microsoft.Extensions.DependencyInjection;

var salesPoint = int.Parse(Environment.GetEnvironmentVariable("ARCA_SALES_POINT") ?? throw new InvalidOperationException("Define ARCA_SALES_POINT."), CultureInfo.InvariantCulture);

// Identificación tributaria del receptor en su país.
var receiverTaxId = Environment.GetEnvironmentVariable("EXAMPLE_RECEIVER_TAX_ID") ?? throw new InvalidOperationException("Define EXAMPLE_RECEIVER_TAX_ID.");

var http = new ServiceCollection().AddHttpClient().BuildServiceProvider().GetRequiredService<IHttpClientFactory>();
var client = new ArcaClient(http, ArcaOptions.FromEnvironment(), store: new InMemoryIdempotencyStore());

// La fecha fiscal es la de America/Argentina/Buenos_Aires.
var fiscalZone = TimeZoneInfo.FindSystemTimeZoneById("America/Argentina/Buenos_Aires");
var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(TimeProvider.System.GetUtcNow(), fiscalZone).Date);

var request = new ExportIssueRequest
{
    SalesPoint = salesPoint,
    To = new ExportReceiver
    {
        Country = 203, // código de país de ARCA (ver client.Wsfex.GetCountriesAsync)
        Name = "Cliente del exterior",
        Address = "Dirección del cliente",
        TaxId = receiverTaxId,
    },
    Export = new ExportOfServices { PaymentDate = today.AddDays(30) },
    // Unit 7: código de unidad de ARCA (ver client.Wsfex.GetUnitsAsync). Importe en centavos: 1 x 1.000,00 = 100_000.
    Items = [new ExportItem { Description = "Servicios de consultoría", Unit = 7, Quantity = 1m, UnitPrice = 1_000m, Amount = 100_000 }],
    PaymentTerms = "Transferencia bancaria",
    Currency = Currency.Usd,
    ExchangeRate = 1_000m, // pesos por dólar; ARCA lo compara con su cotización (ver client.Wsfex.GetExchangeRateAsync)
};

// Vista previa: calcula lo que se enviaría sin ninguna llamada a ARCA.
var preview = client.Preview(request);
Console.WriteLine($"Vista previa: tipo {preview.VoucherType}, fecha {preview.Date}, total {preview.Amounts.SentTotal} centavos");

var idempotencyKey = $"export-{Guid.NewGuid():N}";
var result = await client.IssueAsync(request, new IssueOptions { IdempotencyKey = idempotencyKey });

// Si la respuesta se perdió, el número quedó reservado bajo la clave: RecoverExportAsync consulta a ARCA si ese número se autorizó.
if (result is ExportIssueResult.Indeterminate)
{
    Print(await client.RecoverExportAsync(idempotencyKey));
}
else
{
    Print(result);
}

static void Print(ExportIssueResult result)
{
    switch (result)
    {
        case ExportIssueResult.Authorized authorized:
            Console.WriteLine($"Autorizado: {authorized.Voucher.Coordinates}");
            Console.WriteLine($"CAE {authorized.Voucher.Cae}, vence {authorized.Voucher.CaeExpiry}");
            Console.WriteLine($"QR: {authorized.Voucher.Qr}");
            break;
        case ExportIssueResult.Rejected rejected:
            Console.WriteLine($"Rechazado ({rejected.Attempted}):");
            foreach (var issue in rejected.Issues)
            {
                Console.WriteLine($"  {issue.Code}: {issue.Message}");
            }

            break;
        case ExportIssueResult.Indeterminate indeterminate:
            // ARCA pudo haber autorizado el comprobante: no reintentes a ciegas, usa una clave de idempotencia y RecoverExportAsync.
            Console.WriteLine($"Indeterminado ({indeterminate.Attempted}): consulta: {indeterminate.Lookup}");
            break;
        case ExportIssueResult.Conflict conflict:
            Console.WriteLine($"Conflicto ({conflict.Attempted}): {conflict.Reason}");
            break;
    }
}
