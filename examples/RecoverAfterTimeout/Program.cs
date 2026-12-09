// Emisión con clave de idempotencia y recuperación tras un corte (timeout) de red, usando inyección de dependencias.
// Variables de entorno: ARCA_* de siempre y ARCA_SALES_POINT.
// El store en memoria sirve para este ejemplo; en producción implementá IIdempotencyStore sobre tu almacenamiento.
using System.Globalization;
using Facturas.Net;
using Facturas.Net.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

var salesPoint = int.Parse(Environment.GetEnvironmentVariable("ARCA_SALES_POINT") ?? throw new InvalidOperationException("Define ARCA_SALES_POINT."), CultureInfo.InvariantCulture);

var services = new ServiceCollection();
services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddEnvironmentVariables().Build());
services.AddSingleton<IIdempotencyStore, InMemoryIdempotencyStore>();
services.AddArcaClient();

await using var provider = services.BuildServiceProvider();
var client = provider.GetRequiredService<ArcaClient>();

var idempotencyKey = $"order-{Guid.NewGuid():N}";
var result = await client.IssueAsync(
    new IssueRequest
    {
        Issuer = IssuerCondition.Monotributo,
        SalesPoint = salesPoint,
        To = Receiver.FinalConsumer(),
        Items = [LineItem.Plain(150_000)],
    },
    new IssueOptions { IdempotencyKey = idempotencyKey });

// Si la respuesta se perdió, el número quedó reservado bajo la clave: RecoverAsync consulta a ARCA si ese número se autorizó.
if (result is IssueResult.Indeterminate)
{
    Print(await client.RecoverAsync(idempotencyKey));
}
else
{
    Print(result);
}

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
